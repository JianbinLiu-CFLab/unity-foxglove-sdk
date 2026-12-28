// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Core
// Purpose: Simulation clock conversion, thread rules, and its separation from the replay wall clock.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    /// <summary>Covers the clock that follows Unity game time and the runtime constructor that uses it.</summary>
    [Trait("Domain", "Core")]
    public sealed class SimulationClockTests
    {
        private const ulong EpochNs = 1_700_000_000_000_000_000UL;

        [Theory]
        [InlineData(10d, EpochNs)]
        [InlineData(10.02d, EpochNs + 20_000_000UL)]
        [InlineData(9.98d, EpochNs - 20_000_000UL)]
        [InlineData(86410d, EpochNs + 86_400_000_000_000UL)]
        public void ConvertsUnityTimeRelativeToTheAnchor(double unitySeconds, ulong expectedNs)
        {
            var clock = StartedClock(() => 10d, EpochNs);

            Assert.Equal(expectedNs, clock.ToUnixNs(unitySeconds));
        }

        [Fact]
        public void ConversionStaysInsideTheTimestampRange()
        {
            var clock = StartedClock(() => 0d, 5UL);

            Assert.Equal(0UL, clock.ToUnixNs(-1d));
            Assert.Equal(0UL, clock.ToUnixNs(double.NegativeInfinity));
            Assert.Equal(ulong.MaxValue, clock.ToUnixNs(1e12));
            Assert.Equal(ulong.MaxValue, clock.ToUnixNs(double.PositiveInfinity));
        }

        [Fact]
        public void TimeThatIsNotANumberGivesTheLastTime()
        {
            var unitySeconds = 0d;
            var clock = StartedClock(() => unitySeconds, EpochNs);
            unitySeconds = double.NaN;

            Assert.Equal(EpochNs, clock.ToUnixNs(double.NaN));
            Assert.Equal(EpochNs, clock.NowNs);

            unitySeconds = 1d;
            Assert.Equal(EpochNs + 1_000_000_000UL, clock.NowNs);
        }

        [Fact]
        public void NowFollowsUnityTimeAndNeverGoesBack()
        {
            var unitySeconds = 3d;
            var clock = StartedClock(() => unitySeconds, EpochNs);
            Assert.Equal(EpochNs, clock.NowNs);

            unitySeconds = 3.5d;
            Assert.Equal(EpochNs + 500_000_000UL, clock.NowNs);
            Assert.Equal(EpochNs + 500_000_000UL, clock.NowNs);

            unitySeconds = 3.25d;
            Assert.Equal(EpochNs + 500_000_000UL, clock.NowNs);
        }

        [Fact]
        public void SystemTimeIsUsedAndUnityTimeIsNotReadUntilTheClockStarts()
        {
            var system = new SteppedClock { NowNs = EpochNs };
            var clock = new SimulationClock(
                () => throw new InvalidOperationException("Unity time is not defined in Awake."), system);

            Assert.Equal(EpochNs, clock.NowNs);
            system.NowNs += 700UL;
            Assert.Equal(EpochNs + 700UL, clock.NowNs);
            Assert.Equal(EpochNs + 700UL, clock.ToUnixNs(4d));
        }

        [Fact]
        public void StartContinuesFromSystemTimeOnlyOnce()
        {
            var unitySeconds = 0d;
            var system = new SteppedClock { NowNs = EpochNs };
            var clock = new SimulationClock(() => unitySeconds, system);
            system.NowNs += 2_000_000_000UL;
            clock.Start();
            Assert.Equal(EpochNs + 2_000_000_000UL, clock.NowNs);

            unitySeconds = 1d;
            system.NowNs += 60_000_000_000UL;
            clock.Start();
            Assert.Equal(EpochNs + 3_000_000_000UL, clock.NowNs);
        }

        [Fact]
        public void StartDoesNotGoBackWhenSystemTimeWasCorrected()
        {
            var system = new SteppedClock { NowNs = EpochNs };
            var clock = new SimulationClock(() => 0d, system);
            Assert.Equal(EpochNs, clock.NowNs);

            system.NowNs -= 1_000_000_000UL;
            clock.Start();

            Assert.Equal(EpochNs, clock.NowNs);
        }

        [Fact]
        public void OtherThreadsReadTheLastValueWithoutCallingUnity()
        {
            var ownerThread = Environment.CurrentManagedThreadId;
            var foreignReads = 0;
            var unitySeconds = 0d;
            var clock = StartedClock(
                () =>
                {
                    if (Environment.CurrentManagedThreadId != ownerThread)
                        foreignReads++;
                    return unitySeconds;
                },
                EpochNs);
            unitySeconds = 1d;
            Assert.Equal(EpochNs + 1_000_000_000UL, clock.NowNs);

            unitySeconds = 2d;
            var foreignNow = ReadOnDedicatedThread(() => clock.NowNs);

            Assert.Equal(EpochNs + 1_000_000_000UL, foreignNow);
            Assert.Equal(0, foreignReads);
            Assert.Equal(EpochNs + 2_000_000_000UL, clock.NowNs);
        }

        [Fact]
        public void FrozenPublishClockDoesNotHoldBackTheReplaySnapshot()
        {
            var wall = new SteppedClock { NowNs = 1_000_000_000UL };
            Assert.True(ReplaySnapshotArrivesAfterDebounce(
                transport => new FoxgloveRuntime(
                    transport, new SteppedClock { NowNs = EpochNs }, wall, new DefaultSchemaRegistry(), null),
                wall));
        }

        [Fact]
        public void SingleClockRuntimeStillUsesItForTheReplayDebounce()
        {
            var shared = new SteppedClock { NowNs = 1_000_000_000UL };
            Assert.True(ReplaySnapshotArrivesAfterDebounce(
                transport => new FoxgloveRuntime(transport, shared, new DefaultSchemaRegistry()),
                shared));
        }

        [Fact]
        public void ReplayPositionWinsOverThePublishClock()
        {
            var path = WriteTimeSourceRecording();
            try
            {
                using var runtime = new FoxgloveRuntime(
                    new ReplayFrameTransport(),
                    new SteppedClock { NowNs = EpochNs },
                    new SystemClock(),
                    new DefaultSchemaRegistry(),
                    null);
                Assert.Equal(EpochNs, runtime.NowNs);

                runtime.EnableReplay(path, SchemaIdentityMode.Off);
                runtime.Start("time-source", port: 0);
                runtime.ReplayPause();
                Assert.True(runtime.ReplayEnabled, runtime.ReplayStartFailureMessage);
                Assert.InRange(runtime.NowNs, 1_000UL, 2_000UL);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void PublishScheduleRestartsWhenItChangesBetweenRealTimeAndGameTime()
        {
            var state = default(FixedRatePublishState);
            Assert.True(IsDue(false, gameSeconds: 3d, realSeconds: 5_000d, ref state));
            Assert.False(IsDue(false, 3.5d, 5_000.5d, ref state));

            Assert.True(IsDue(true, 3.6d, 5_000.6d, ref state));
            Assert.False(IsDue(true, 4d, 5_001.6d, ref state));
            Assert.True(IsDue(true, 4.6d, 5_002d, ref state));

            Assert.True(IsDue(false, 4.7d, 5_002.1d, ref state));
            Assert.False(IsDue(false, 9d, 5_003d, ref state));
        }

        [Fact]
        public void HeartbeatRestartsWhenAnotherTimeSourceIsFarBehind()
        {
            Assert.False(HeartbeatIsDue(5_000.5d, 5_000d));
            Assert.True(HeartbeatIsDue(5_001d, 5_000d));
            Assert.True(HeartbeatIsDue(3d, 5_000d));
        }

        private static SimulationClock StartedClock(Func<double> unitySeconds, ulong startNs)
        {
            var clock = new SimulationClock(unitySeconds, new SteppedClock { NowNs = startNs });
            clock.Start();
            return clock;
        }

        private static bool IsDue(
            bool followsGameTime, double gameSeconds, double realSeconds, ref FixedRatePublishState state)
            => FixedRatePublishScheduler.ShouldPublish(
                FixedRatePublishScheduler.SelectTime(followsGameTime, gameSeconds, realSeconds, ref state),
                1f, ref state, nonPositivePublishesEveryFrame: false);

        private static bool HeartbeatIsDue(double nowSeconds, double lastPublishSeconds)
            => TerunUpdatePolicy.ShouldPublish(
                TerunPolicy.Change, nowSeconds, hasPreviousValue: true, valueChanged: false, lastPublishSeconds, 1d);

        private static bool ReplaySnapshotArrivesAfterDebounce(
            Func<IFoxgloveTransport, FoxgloveRuntime> createRuntime,
            SteppedClock debounceClock)
        {
            var path = WriteTimeSourceRecording();
            try
            {
                var transport = new ReplayFrameTransport();
                using var runtime = createRuntime(transport);
                runtime.EnableReplay(path, SchemaIdentityMode.Off);
                runtime.Start("time-source", port: 0);
                runtime.ReplayPause();
                Assert.True(runtime.ReplayEnabled, runtime.ReplayStartFailureMessage);
                var channelId = (uint)McapReplayEngine.ReplayChannelIdBase | 1u;
                transport.Receive(1, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":7,\"channelId\":" + channelId + "}]}");
                runtime.ReplaySeek(2_000UL);
                transport.Frames.Clear();

                runtime.Tick();
                Assert.Empty(transport.Frames);

                debounceClock.NowNs += ReplayController.ScrubHistoryDebounceNs;
                for (var tick = 0; tick < 20 && transport.Frames.Count == 0; tick++)
                    runtime.Tick();
                return transport.Frames.Count > 0;
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static string WriteTimeSourceRecording()
        {
            var path = Path.Combine(Path.GetTempPath(), "time-source-" + Guid.NewGuid().ToString("N") + ".mcap");
            using var stream = File.Create(path);
            using var recorder = new McapRecorder(stream);
            recorder.AddChannel(1, "/time-source", "json", "", "", "");
            recorder.WriteMessage(1, 1_000UL, new byte[] { (byte)'{', (byte)'}' });
            recorder.WriteMessage(1, 2_000UL, new byte[] { (byte)'{', (byte)'}' });
            recorder.Close();
            return path;
        }

        private static ulong ReadOnDedicatedThread(Func<ulong> read)
            => Task.Factory.StartNew(read, TaskCreationOptions.LongRunning).GetAwaiter().GetResult();

        private sealed class SteppedClock : IFoxgloveClock
        {
            public ulong NowNs { get; set; }
        }

        private sealed class ReplayFrameTransport : IFoxgloveTransport
        {
            public List<byte[]> Frames { get; } = new();
            public bool IsRunning { get; private set; }
#pragma warning disable CS0067
            public event Action<uint> OnClientConnected;
            public event Action<uint> OnClientDisconnected;
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived;
#pragma warning restore CS0067
            public void Start(string host, int port) => IsRunning = true;
            public void Stop() => IsRunning = false;
            public void BroadcastText(string json) { }
            public void BroadcastBinary(byte[] data) { }
            public void SendText(uint clientId, string json) { }
            public void SendBinary(uint clientId, byte[] data) => Frames.Add(data);
            public void Dispose() => Stop();
            public void Receive(uint clientId, string text) => OnTextReceived?.Invoke(clientId, text);
        }
    }
}
