// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Replay
// Purpose: Replay conflict diagnostics and cursor state serialization tests.

using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    [Trait("Domain", "Replay")]
    public sealed class ReplayCursorStateTests
    {
        /// <summary>ReplayController rejects replay when recording is active and ReplayCursorState explains unavailable reasons and status flags.</summary>
                [Fact]
                public void ReplayConflictDiagnosticsAndCursorStateSerializationHold()
                {
                    var logger = new CaptureLogger();
                    using var controller = new ReplayController(logger, new FixedRecordingState(isEnabled: true), clock: null);
                    controller.Enable("ignored.mcap", SchemaIdentityMode.Off);

                    Assert.False(controller.IsEnabled);
                    Assert.Contains("Recording and Replay cannot both be enabled", controller.LastEnableFailureMessage, StringComparison.Ordinal);
                    Assert.Contains(logger.Warnings, w => w.Contains(controller.LastEnableFailureMessage, StringComparison.Ordinal));

                    var snapshot = new PlaybackClock.PlaybackStateSnapshot { Status = 1, CurrentTimeNs = 12, Speed = 1f, DidSeek = false, RequestId = "cursor" };
                    var replayOff = JObject.Parse(ReplayCursorState.FromPlayback(false, true, snapshot, 10, 20).ToJson());
                    Assert.False((bool)replayOff["available"]);
                    Assert.Contains("Replay is not loaded", (string)replayOff["message"], StringComparison.Ordinal);

                    var playbackOff = JObject.Parse(ReplayCursorState.FromPlayback(true, false, snapshot, 10, 20).ToJson());
                    Assert.False((bool)playbackOff["available"]);
                    Assert.Contains("Playback control is not enabled", (string)playbackOff["message"], StringComparison.Ordinal);

                    var invalidRange = JObject.Parse(ReplayCursorState.FromPlayback(true, true, snapshot, 20, 10).ToJson());
                    Assert.False((bool)invalidRange["available"]);
                    Assert.Contains("range is invalid", (string)invalidRange["message"], StringComparison.Ordinal);

                    var available = JObject.Parse(ReplayCursorState.FromPlayback(true, true, snapshot, 10, 20).ToJson());
                    Assert.True((bool)available["available"] && (bool)available["replayEnabled"] && (bool)available["playbackEnabled"]);
                    Assert.NotNull(available["time"]?["sec"]);
                    Assert.Equal("Replay cursor state available.", (string)available["message"]);

                    var playingSnap = snapshot; playingSnap.Status = 0;
                    var playing = ReplayCursorState.FromPlayback(true, true, playingSnap, 10, 20);
                    Assert.True(playing.Playing && !playing.Ended);

                    var endedSnap = snapshot; endedSnap.Status = 3;
                    var ended = ReplayCursorState.FromPlayback(true, true, endedSnap, 10, 20);
                    Assert.True(!ended.Playing && ended.Ended);
                }

        private sealed class FixedRecordingState : IRecordingStateReader
                {
                    public FixedRecordingState(bool isEnabled) => IsEnabled = isEnabled;
                    public bool IsEnabled { get; }
                    public string CoordinateMode => string.Empty;
                }

        private sealed class CaptureLogger : IFoxgloveLogger
                {
                    public readonly List<string> Warnings = new();
                    public readonly List<string> Errors = new();
                    public void LogWarning(string message) => Warnings.Add(message ?? string.Empty);
                    public void LogError(string message) => Errors.Add(message ?? string.Empty);
                }
    }
}
