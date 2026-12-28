// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2BridgeRuntimeValidation
// Purpose: Tests that /clock gets a connection of its own, and uses the main one if that is not possible.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2Bridge.Protocol;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.Tests
{
    public sealed partial class Ros2BridgeClockConnectionTests : IDisposable
    {
        private const string Main = "Publish,Subscribe";
        private const string Own = "Publish,Clock";

        private readonly Sidecar _sidecar = new Sidecar();
        private readonly TerunTransportRetirementOwner _owner = TerunTransportRetirementOwner.CreateForTests(6);
        private readonly List<string> _warnings = new List<string>();
        private readonly Ros2BridgeRuntime _main;
        private readonly Ros2BridgeClockConnection _clock;
        private Ros2BridgeClockClaim _claim;
        private ulong _sequence;

        public Ros2BridgeClockConnectionTests()
        {
            _main = Runtime("test.main", sinkFactory: null, requiresSubscription: true);
            _clock = new Ros2BridgeClockConnection(
                _main,
                transport => Runtime("test.clock", () => transport, requiresSubscription: false),
                message => _warnings.Add(message))
            {
                MaximumWaitMs = int.MaxValue,
            };
        }

        public void Dispose()
        {
            _sidecar.CloudResult.Set();
            _sidecar.HelloAnswer.Set();
            _clock.Dispose();
            _main.Dispose();
            _sidecar.Dispose();
        }

        [Fact]
        public void ClockIsSentWhileAMessageOnTheMainConnectionWaitsForItsResult()
        {
            StartMain();
            _sidecar.CloudResult.Reset();
            EnqueueCloud();
            WaitFor(() => _sidecar.Received("/cloud").Length == 1, "The large message was not sent.");

            PublishClockUntil(() => _sidecar.Received("/clock").Length >= 3);

            Assert.All(_sidecar.Received("/clock"), item => Assert.Equal(Own, item.Capabilities));
            Assert.Equal(0, _main.GetStatsSnapshot().SentFrames);
            Assert.Empty(_warnings);
        }

        [Fact]
        public void AnOldSidecarGetsClockOnTheMainConnectionUntilANewerOneConnects()
        {
            _sidecar.KnowsClock = false;
            StartMain();
            PublishClockUntil(() => _sidecar.Received("/clock").Length >= 3);
            Assert.Equal(1, _sidecar.RefusedHellos);

            ReplaceSidecar(knowsClock: true);
            PublishClockUntil(() => HasClockOn(Own));

            AssertClockConnections(Main, Own);
            Assert.Contains("Build the sidecar again", Assert.Single(_warnings), StringComparison.Ordinal);
        }

        [Fact]
        public void ClockReturnsToTheMainConnectionIfAnOlderSidecarReplacesANewerOne()
        {
            StartMain();
            PublishClockUntil(() => HasClockOn(Own));

            ReplaceSidecar(knowsClock: false);
            PublishClockUntil(() => HasClockOn(Main));

            AssertClockConnections(Own, Main);
        }

        [Fact]
        public void ClockThatStillWaitsOnTheMainConnectionIsDroppedIfTheConnectionChanges()
        {
            _sidecar.KnowsClock = false;
            StartMain();
            PublishClockUntil(() => HasClockOn(Main));
            _sidecar.CloudResult.Reset();
            EnqueueCloud();
            EnqueueCloud();
            WaitFor(() => _sidecar.Received("/cloud").Length == 1, "The large message was not sent.");
            var lastWaiting = _sequence + 6;
            PublishClockUntil(() => _sequence >= lastWaiting);

            ReplaceSidecar(knowsClock: true);
            PublishClockUntil(() => HasClockOn(Own));
            _sidecar.CloudResult.Set();
            WaitFor(() => _main.GetStatsSnapshot().QueuedFrames == 0, "The main connection did not send its messages.");
            EnqueueCloud();
            WaitFor(() => _sidecar.Received("/cloud").Last().Sequence == _sequence, "The last message was not sent.");

            AssertClockConnections(Main, Own);
        }

        [Fact]
        public void ClockContinuesWhileTheMainConnectionIsDown()
        {
            StartMain();
            PublishClockUntil(() => HasClockOn(Own));

            LoseMain();
            var before = _sidecar.Received("/clock").Length;
            PublishClockUntil(() => _sidecar.Received("/clock").Length >= before + 3);

            Assert.False(_main.IsConnected);
            Assert.True(_clock.IsConnected);
            AssertClockConnections(Own);
        }

        [Fact]
        public void ASidecarThatStopsIsNotReportedAsAnOldOne()
        {
            StartMain();
            PublishClockUntil(() => HasClockOn(Own));

            _sidecar.KnowsClock = false;
            LoseMain();
            PublishClockUntil(() => _sidecar.RefusedHellos != 0);
            var refusedUntil = _sequence + 20;
            PublishClockUntil(() => ++_sequence >= refusedUntil);
            Assert.False(_clock.IsConnected);

            _sidecar.KnowsClock = true;
            _sidecar.RefusesMain = false;
            var before = _sidecar.Received("/clock").Length;
            PublishClockUntil(() => _sidecar.Received("/clock").Length > before);

            AssertClockConnections(Own);
            Assert.Empty(_warnings);
        }

        [Fact]
        public void ABusyClockSessionIsTriedAgainAndNotReplacedByTheMainConnection()
        {
            _sidecar.BusyClockHellos = 2;
            StartMain();
            PublishClockUntil(() => HasClockOn(Own));

            Assert.Equal(0, _sidecar.BusyClockHellos);
            AssertClockConnections(Own);
            Assert.Empty(_warnings);
        }

        [Fact]
        public void ABusyClockSessionDoesNotFallBackToTheMainConnectionAfterMaximumWait()
        {
            _sidecar.BusyClockHellos = 1000;
            StartMain();
            PublishClockUntil(() => _clock.State == Ros2BridgeClockConnectionState.Busy);

            _clock.MaximumWaitMs = 50;
            var retriesBefore = _sidecar.BusyClockHellos;
            var deadline = DateTime.UtcNow.AddMilliseconds(250);
            while (DateTime.UtcNow < deadline)
            {
                Assert.False(_clock.TrySelect(ref _claim, out _));
                Assert.Equal(Ros2BridgeClockConnectionState.Busy, _clock.State);
                Thread.Sleep(5);
            }

            Assert.True(_sidecar.BusyClockHellos < retriesBefore, "The clock session did not retry while busy.");
            Assert.Empty(_sidecar.Received("/clock"));
            Assert.Empty(_warnings);

            _sidecar.BusyClockHellos = 0;
            PublishClockUntil(() => HasClockOn(Own));

            Assert.Equal(Ros2BridgeClockConnectionState.Ready, _clock.State);
            AssertClockConnections(Own);
            Assert.Empty(_warnings);
        }

        [Fact]
        public void ABusyClockSessionRemainsBusyAcrossATransientHandshakeDropUntilReady()
        {
            _sidecar.BusyClockHellos = 1000;
            StartMain();
            PublishClockUntil(() => _clock.State == Ros2BridgeClockConnectionState.Busy);

            _clock.MaximumWaitMs = 50;
            _sidecar.DropNextClockHellos = 2;
            WaitFor(
                () =>
                {
                    Assert.False(_clock.TrySelect(ref _claim, out _));
                    Assert.Equal(Ros2BridgeClockConnectionState.Busy, _clock.State);
                    Thread.Sleep(5);
                    return _sidecar.DroppedClockHellos == 2;
                },
                "The busy clock session did not encounter the transient handshake drops.");

            var busyBefore = _sidecar.BusyClockHellos;
            WaitFor(
                () =>
                {
                    Assert.False(_clock.TrySelect(ref _claim, out _));
                    Assert.Equal(Ros2BridgeClockConnectionState.Busy, _clock.State);
                    Thread.Sleep(5);
                    return _sidecar.BusyClockHellos < busyBefore;
                },
                "The clock session did not continue retrying in Busy after handshake drops.");

            var deadline = DateTime.UtcNow.AddMilliseconds(150);
            while (DateTime.UtcNow < deadline)
            {
                Assert.False(_clock.TrySelect(ref _claim, out _));
                Assert.Equal(Ros2BridgeClockConnectionState.Busy, _clock.State);
                Thread.Sleep(5);
            }

            Assert.Empty(_sidecar.Received("/clock"));
            Assert.Empty(_warnings);

            _sidecar.BusyClockHellos = 0;
            PublishClockUntil(() => HasClockOn(Own));

            Assert.Equal(Ros2BridgeClockConnectionState.Ready, _clock.State);
            AssertClockConnections(Own);
            Assert.Empty(_warnings);
        }

        [Fact]
        public void ATransientHandshakeDropAfterClockConnectedDoesNotDisableTheOwnConnection()
        {
            StartMain();
            PublishClockUntil(() => HasClockOn(Own));
            var mainSession = _main.GetStatsSnapshot().LastConnectedUnixMs;
            var before = _sidecar.Received("/clock").Length;

            _sidecar.DropNextClockHellos = 2;
            _sidecar.CloseClockConnection();
            PublishClockUntil(() =>
                _sidecar.DroppedClockHellos == 2 && _sidecar.Received("/clock").Length >= before + 3);

            Assert.Equal(mainSession, _main.GetStatsSnapshot().LastConnectedUnixMs);
            Assert.Equal(Ros2BridgeClockConnectionState.Ready, _clock.State);
            AssertClockConnections(Own);
            Assert.Empty(_warnings);
        }

        [Fact]
        public void ATransientHandshakeDropAfterTheMainConnectionReconnectedDoesNotDisableTheOwnConnection()
        {
            StartMain();
            PublishClockUntil(() => HasClockOn(Own));
            ReconnectMain();
            PublishMoreClock(3);

            _sidecar.DropNextClockHellos = 2;
            _sidecar.CloseClockConnection();
            PublishClockUntil(() => _sidecar.DroppedClockHellos == 2);
            PublishMoreClock(3);

            Assert.Equal(Ros2BridgeClockConnectionState.Ready, _clock.State);
            AssertClockConnections(Own);
            Assert.Empty(_warnings);
        }

        [Fact]
        public void ABusyClockSessionIsForgottenIfAnOlderSidecarReplacesTheSidecar()
        {
            _sidecar.BusyClockHellos = 1000;
            StartMain();
            PublishClockUntil(() => _clock.State == Ros2BridgeClockConnectionState.Busy);

            ReplaceSidecar(knowsClock: false);
            PublishClockUntil(() => HasClockOn(Main));

            Assert.Equal(Ros2BridgeClockConnectionState.Unsupported, _clock.State);
            AssertClockConnections(Main);
            Assert.Contains("Build the sidecar again", Assert.Single(_warnings), StringComparison.Ordinal);
        }

        [Fact]
        public void ClockUsesTheMainConnectionIfItsOwnBreaksAfterABusyStart()
        {
            _sidecar.BusyClockHellos = 2;
            StartMain();
            PublishClockUntil(() => HasClockOn(Own));

            _clock.MaximumWaitMs = 100;
            _sidecar.HelloAnswer.Reset();
            _sidecar.CloseClockConnection();
            PublishClockUntil(() => HasClockOn(Main));

            Assert.Equal(Ros2BridgeClockConnectionState.Retrying, _clock.State);
            AssertClockConnections(Own, Main);
        }

        [Fact]
        public void AConnectionIsNotConnectedWhileItIsEstablishedAgain()
        {
            StartMain();
            _sidecar.HelloAnswer.Reset();
            _sidecar.CloseConnections();

            var stats = _main.GetStatsSnapshot();
            WaitFor(() => (stats = _main.GetStatsSnapshot()).Connecting, "The main connection did not start again.");
            Assert.False(stats.Connected);
        }

        [Fact]
        public void ClockUsesTheMainConnectionUntilItsOwnComesBack()
        {
            StartMain();
            PublishClockUntil(() => HasClockOn(Own));

            _clock.MaximumWaitMs = 100;
            _sidecar.HelloAnswer.Reset();
            _sidecar.CloseClockConnection();
            PublishClockUntil(() => HasClockOn(Main));
            _sidecar.HelloAnswer.Set();
            PublishClockUntil(() => _sidecar.Received("/clock").Last().Capabilities == Own);

            AssertClockConnections(Own, Main);
            Assert.Contains("Unity keeps trying", Assert.Single(_warnings), StringComparison.Ordinal);
        }

        [Fact]
        public void ClockUsesTheMainConnectionIfTheSidecarRejectsTheProtocolVersion()
        {
            _clock.MaximumWaitMs = 100;
            _sidecar.RejectsClockProtocol = true;
            StartMain();
            PublishClockUntil(() => HasClockOn(Main));

            AssertClockConnections(Main);
            Assert.Single(_warnings);
        }

        [Fact]
        public void ClockUsesTheMainConnectionIfItsOwnCannotStart()
        {
            Assert.True(_owner.TryReserveExclusive(
                new TerunTransportId("test.other"), TerunTransportDirection.Publish, 1, workerCount: 1, out var other));
            using (other)
            {
                StartMain();
                PublishClockUntil(() => HasClockOn(Main));
            }

            AssertClockConnections(Main);
            Assert.Single(_warnings);
        }

        [Fact]
        public void ClockIsNotSentIfTheSidecarRefusesTheTopic()
        {
            _sidecar.RefusesPublishers = true;
            StartMain();
            Ros2BridgeRuntime runtime = null;
            WaitFor(() => _clock.TrySelect(ref _claim, out runtime), "The connection for /clock was not established.");

            runtime.TryEnqueue(Frame("/clock", 1, _claim), out var reason);
            WaitFor(() => !runtime.TryEnqueue(Frame("/clock", 2, _claim), out reason), "The topic was not refused.");
            WaitFor(() => runtime.GetStatsSnapshot().QueuedFrames == 0, "The message stayed in the queue.");

            Assert.Equal("The topic is not allowed.", reason);
            Assert.Empty(_sidecar.Received("/clock"));
        }

        [Theory]
        [InlineData("clock")]
        [InlineData("clock", "subscribe")]
        [InlineData("publish", "subscribe", "clock")]
        public void ClockCapabilityNeedsPublishAndExcludesSubscribe(params string[] capabilities)
        {
            var hello = U2R2ProtocolCodec.EncodeFrame(
                new JObject
                {
                    ["capabilities"] = new JArray(capabilities),
                    ["clientName"] = "test",
                    ["op"] = "hello",
                    ["protocolVersion"] = 2,
                    ["requestId"] = 1,
                },
                Array.Empty<byte>());

            var error = Assert.Throws<U2R2ProtocolException>(() => Ros2BridgeConnectionTests.Parse(hello));

            Assert.Equal("invalid_frame", error.ErrorCode);
            Assert.Contains("clock capability", error.Message, StringComparison.Ordinal);
        }

        private Ros2BridgeRuntime Runtime(string id, Func<IRos2BridgeSink> sinkFactory, bool requiresSubscription)
            => new Ros2BridgeRuntime(
                "127.0.0.1",
                _sidecar.Port,
                queueCapacity: 8,
                reconnectIntervalMs: 50,
                sendTimeoutMs: 5000,
                sinkFactory,
                _owner,
                new TerunTransportId(id),
                TerunTransportDirection.Publish,
                generation: 1,
                joinTimeoutMs: 5000,
                enableDuplexSession: true,
                requiresSubscription);

        private void StartMain()
        {
            _main.Start(enabled: true, autoConnect: true);
            WaitFor(() => _main.IsConnected, "The main connection was not established.");
        }

        private void ReplaceSidecar(bool knowsClock)
        {
            _sidecar.KnowsClock = knowsClock;
            ReconnectMain(_sidecar.CloseConnections);
        }

        private void ReconnectMain() => ReconnectMain(_sidecar.CloseMainConnection);

        private void ReconnectMain(Action close)
        {
            var lastConnected = _main.GetStatsSnapshot().LastConnectedUnixMs;
            close();
            WaitFor(() => _main.GetStatsSnapshot().LastConnectedUnixMs != lastConnected, "The main connection did not come back.");
        }

        private void LoseMain()
        {
            _sidecar.RefusesMain = true;
            _sidecar.CloseConnections();
            WaitFor(() => !_main.IsConnected, "The main connection did not end.");
        }

        private void EnqueueCloud()
            => Assert.True(_main.TryEnqueue(Frame("/cloud", ++_sequence), out var reason), reason);

        private void PublishClockUntil(Func<bool> condition)
            => WaitFor(
                () =>
                {
                    if (_clock.TrySelect(ref _claim, out var runtime))
                        runtime.TryEnqueue(Frame("/clock", ++_sequence, _claim), out _);
                    Thread.Sleep(2);
                    return condition();
                },
                "/clock did not arrive as expected.");

        private void PublishMoreClock(int count)
        {
            var before = _sidecar.Received("/clock").Length;
            PublishClockUntil(() => _sidecar.Received("/clock").Length >= before + count);
        }

        private bool HasClockOn(string capabilities)
            => _sidecar.Received("/clock").Any(item => item.Capabilities == capabilities);

        /// <summary>Checks the connections that had /clock, and that its time never went back.</summary>
        private void AssertClockConnections(params string[] expected)
        {
            var received = _sidecar.Received("/clock");
            Assert.Equal(expected, received.Select(item => item.Capabilities).Distinct());
            Assert.Equal(received.OrderBy(item => item.Sequence), received);
        }

        private static Ros2BridgeFrame Frame(string topic, ulong sequence, Ros2BridgeClockClaim claim = null)
            => Ros2BridgeFrame.CreateOwned(
                topic,
                "rosgraph_msgs/msg/Clock",
                Ros2BridgeFrame.CdrEncoding,
                logTimeNs: sequence,
                sequence,
                payload: new byte[] { 0x00, 0x01, 0x00, 0x00 },
                TerunResolvedQos.Default,
                claim);

        private static void WaitFor(Func<bool> condition, string message)
            => Assert.True(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(10)), message);
    }
}
