// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Transport
// Purpose: Playback clock transitions, playback messages, and Unix timestamp sources.

using System;
using System.Collections.Generic;
using System.Text;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Transport
{
    /// <summary>Verifies clock behavior and playback control wire fields.</summary>
    public sealed class PlaybackClockContractTests
    {
        /// <summary>Playback advances while playing, freezes while paused, and seeks to the requested time.</summary>
        [Fact]
        public void PlaybackClockAdvancesPausesAndSeeks()
        {
            var clock = new PlaybackClock();
            clock.EnableRange(0, 10_000_000_000);
            Assert.Equal(0UL, clock.NowNs);

            clock.Apply(0, 1f, false, 0);
            var now = DateTime.UtcNow;
            clock.Tick(now);
            var initial = clock.NowNs;
            clock.Tick(now.AddMilliseconds(20));
            Assert.Equal(initial + 20_000_000UL, clock.NowNs);

            var beforePause = clock.NowNs;
            clock.Apply(1, 0f, false, 0);
            clock.Tick(now.AddMilliseconds(40));
            Assert.Equal(beforePause, clock.NowNs);
            clock.Apply(0, 1f, true, 5_000_000_000);
            Assert.Equal(5_000_000_000UL, clock.NowNs);
        }

        /// <summary>Zero pause speed preserves state, while an invalid speed resets to the default.</summary>
        [Theory]
        [InlineData(0f, 2f)]
        [InlineData(float.NaN, 1f)]
        public void PausingPreservesOrNormalizesPlaybackSpeed(float pauseSpeed, float expectedSpeed)
        {
            var clock = new PlaybackClock();
            clock.EnableRange(0, 10_000_000_000);
            clock.Apply(0, 2f, false, 0);
            clock.Apply(1, pauseSpeed, false, 0);

            var state = clock.ToState(false, "pause");
            Assert.Equal(1, state.Status);
            Assert.Equal(expectedSpeed, state.Speed);
            Assert.Equal(1f, PlaybackClock.NormalizeSpeed(pauseSpeed));
            Assert.Equal(2f, PlaybackClock.NormalizeSpeed(2f));
        }

        /// <summary>A range whose end lies before its start shrinks to the start, also for later seeks.</summary>
        [Fact]
        public void ReversedRangeShrinksToItsStart()
        {
            var clock = new PlaybackClock();
            clock.EnableRange(100, 50);
            clock.Apply(0, 1f, true, 75);

            Assert.Equal(100UL, clock.StartNs);
            Assert.Equal(100UL, clock.EndNs);
            Assert.Equal(100UL, clock.ToState(true, "range").CurrentTimeNs);
        }

        /// <summary>An unknown command with an invalid speed changes neither the speed nor the status.</summary>
        [Fact]
        public void UnknownCommandKeepsSpeedAndStatus()
        {
            var clock = new PlaybackClock();
            clock.EnableRange(0, 100);
            clock.Apply(0, 2f, false, 0);
            clock.Apply(2, float.NaN, false, 0);

            var state = clock.ToState(false, "unknown");
            Assert.Equal(2f, state.Speed);
            Assert.Equal(0, state.Status);
        }

        /// <summary>The runtime coordinator accepts a zero-speed pause without an invalid-speed warning.</summary>
        [Fact]
        public void CoordinatorAcceptsZeroSpeedPauseWithoutWarning()
        {
            var wall = new PlaybackTestWallClock();
            var clock = new PlaybackClock(wall);
            clock.EnableRange(0, 10_000_000_000);
            clock.Apply(0, 2f, false, 0);
            var logger = new PlaybackTestLogger();
            var coordinator = new TickCoordinator(new ReplaySnapshotStateMachine());
            using var replay = new ReplayController(logger, null, clock);

            var state = coordinator.ApplyPlaybackControl(1, 0f, false, 0, "pause-zero", replay, clock, wall, logger);
            Assert.Equal(1, state.Status);
            Assert.Equal(2f, state.Speed);
            Assert.Equal("pause-zero", state.RequestId);
            Assert.DoesNotContain(logger.Warnings, warning => warning.Contains("Invalid playback speed", StringComparison.Ordinal));

            foreach (var speed in new[] { -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                clock.Apply(0, 2f, false, 0);
                logger.Warnings.Clear();
                var invalid = coordinator.ApplyPlaybackControl(1, speed, false, 0, "invalid", replay, clock, wall, logger);
                Assert.Equal(1f, invalid.Speed);
                Assert.StartsWith("Invalid playback speed", Assert.Single(logger.Warnings));

                clock.Apply(0, 2f, false, 0);
                logger.Warnings.Clear();
                coordinator.ApplyPlaybackCommand(0, 0f, false, 0, clock, logger);
                Assert.Equal(2f, clock.ToState(false, null).Speed);
                Assert.Empty(logger.Warnings);
                coordinator.ApplyPlaybackCommand(0, speed, false, 0, clock, logger);
                Assert.Equal(1f, clock.ToState(false, null).Speed);
                Assert.StartsWith("Invalid playback speed", Assert.Single(logger.Warnings));
            }
        }

        /// <summary>Playback control decodes a seek and rejects truncated inputs.</summary>
        [Fact]
        public void PlaybackControlDecodesSeekAndRequestIdentity()
        {
            var frame = new byte[23];
            frame[0] = ClientOpcode.PlaybackControlRequest;
            frame[1] = 0;
            BinaryEncoding.WriteF32LE(frame, 2, 1.5f);
            frame[6] = 1;
            BinaryEncoding.WriteU64LE(frame, 7, 5_000_000_000);
            BinaryEncoding.WriteU32LE(frame, 15, 4);
            Encoding.UTF8.GetBytes("req1", frame.AsSpan(19));

            Assert.True(BinaryEncoding.TryDecodePlaybackControlRequest(frame,
                out var command, out var speed, out var hasSeek, out var seek, out var id));
            Assert.Equal(0, command);
            Assert.Equal(1.5f, speed);
            Assert.True(hasSeek);
            Assert.Equal(5_000_000_000UL, seek);
            Assert.Equal("req1", id);
            Assert.False(BinaryEncoding.TryDecodePlaybackControlRequest(null, out _, out _, out _, out _, out _));
            Assert.False(BinaryEncoding.TryDecodePlaybackControlRequest(new byte[] { 3, 0 }, out _, out _, out _, out _, out _));
        }

        /// <summary>Playback state bytes preserve the playing status and timestamp.</summary>
        [Fact]
        public void PlaybackStateEncodesPlayingTimeAndCorrelation()
        {
            var frame = BinaryEncoding.EncodePlaybackState(0, 1234567890, 1.5f, true, "abc");
            Assert.Equal(ServerOpcode.PlaybackState, frame[0]);
            Assert.Equal(0, frame[1]);
            Assert.Equal(1234567890UL, BinaryEncoding.ReadU64LE(frame, 2));
            Assert.Equal(1.5f, BinaryEncoding.ReadF32LE(frame, 10));
            Assert.Equal(1, frame[14]);
            Assert.Equal(3U, BinaryEncoding.ReadU32LE(frame, 15));
            Assert.Equal("abc", Encoding.UTF8.GetString(frame, 19, 3));
        }

        /// <summary>NowNs and ToState stay pure reads while Tick advances by elapsed wall time, clamps at range end, and caps large jumps.</summary>
        [Fact]
        public void PlaybackClockPureReadsClampingAndWallJumpCapHold()
        {
            var clock = new PlaybackClock();
            clock.EnableRange(0UL, 10_000_000_000UL);
            clock.Play();
            var lastTickField = typeof(PlaybackClock).GetField(
                "_lastTickWallTime",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var currentTimeField = typeof(PlaybackClock).GetField(
                "_currentTimeNs",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(lastTickField);
            Assert.NotNull(currentTimeField);

            lastTickField.SetValue(clock, DateTime.UtcNow - TimeSpan.FromSeconds(1));
            var beforeNow = (ulong)currentTimeField.GetValue(clock);
            Assert.Equal(beforeNow, clock.NowNs);
            Assert.Equal(beforeNow, (ulong)currentTimeField.GetValue(clock));

            var pureState = clock.ToState(false, "pure");
            Assert.Equal(beforeNow, pureState.CurrentTimeNs);
            Assert.Equal(beforeNow, (ulong)currentTimeField.GetValue(clock));

            var jumpClock = new PlaybackClock();
            jumpClock.EnableRange(0UL, 10_000_000_000UL);
            var t0 = new DateTime(2026, 5, 17, 12, 0, 0, DateTimeKind.Utc);
            jumpClock.Tick(t0);
            jumpClock.Play();
            jumpClock.Tick(t0.AddMinutes(10));
            Assert.InRange(jumpClock.NowNs, 1UL, 9_999_999_999UL);

            var clampClock = new PlaybackClock();
            clampClock.EnableRange(1_000UL, 1_000_001_000UL);
            clampClock.Tick(t0);
            clampClock.Apply(0, 2f, false, 0);
            clampClock.Tick(t0.AddMilliseconds(1));
            Assert.Equal(2_001_000UL, clampClock.NowNs);

            clampClock.Tick(t0.AddSeconds(5));
            var ended = clampClock.ToState(false, "end");
            Assert.Equal(1_000_001_000UL, clampClock.NowNs);
            Assert.Equal(3, ended.Status);
        }

        /// <summary>Oversized client service-call and playback-control lengths return false without throwing.</summary>
        [Fact]
        public void OversizedServiceAndPlaybackLengthsReturnFalseWithoutThrowing()
        {
            var serviceFrame = new byte[13];
            serviceFrame[0] = ClientOpcode.ServiceCallRequest;
            BinaryEncoding.WriteU32LE(serviceFrame, 9, 0xFFFFFFF8U);
            Assert.False(BinaryEncoding.TryDecodeClientServiceCallRequest(
                serviceFrame, out _, out _, out _, out _));

            var playbackFrame = new byte[19];
            playbackFrame[0] = ClientOpcode.PlaybackControlRequest;
            BinaryEncoding.WriteU32LE(playbackFrame, 15, 0xFFFFFFF8U);
            Assert.False(BinaryEncoding.TryDecodePlaybackControlRequest(
                playbackFrame, out _, out _, out _, out _, out _));
        }

        private sealed class PlaybackTestWallClock : IFoxgloveClock
        {
            public ulong NowNs => 123;
        }

        private sealed class PlaybackTestLogger : IFoxgloveLogger
        {
            public List<string> Warnings { get; } = new();

            void IFoxgloveLogger.LogWarning(string message) => Warnings.Add(message);
            void IFoxgloveLogger.LogError(string message) { }
        }
    }
}
