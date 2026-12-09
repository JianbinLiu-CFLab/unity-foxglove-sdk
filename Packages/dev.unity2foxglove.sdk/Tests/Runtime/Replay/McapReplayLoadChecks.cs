// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests
// Purpose: MCAP replay loading of unfinalized files and release of the previously loaded stream.

using System;
using System.IO;
using System.Reflection;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// MCAP replay loading of unfinalized files and release of the previously loaded stream.
    /// Called in order by <see cref="Phase31Validation.Validate"/>.
    /// </summary>
    internal static class McapReplayLoadChecks
    {
        /// <summary>Replay rejects an unfinalized file and logs its name and reason.</summary>
        internal static void VerifyReplayLoadReportsUnfinalizedFile()
        {
            var path = Path.Combine(Path.GetTempPath(), "unity2foxglove_unfinalized_replay.mcap");
            try
            {
                var bytes = new byte[64];
                var magic = McapWriter.Magic;
                Buffer.BlockCopy(magic, 0, bytes, 0, magic.Length);
                File.WriteAllBytes(path, bytes);

                var logger = new Phase31CaptureLogger();
                var controller = new ReplayController(logger);
                controller.Enable(path, playbackClock: null, recordingEnabled: false);

                Check(!controller.IsEnabled, "replay load rejects unfinalized file");
                Check(logger.LastError != null && logger.LastError.Contains(Path.GetFileName(path)),
                    "replay load error includes file name");
                Check(logger.LastError != null && logger.LastError.Contains("not finalized"),
                    "replay load error identifies unfinalized MCAP file");
            }
            finally
            {
                try { if (File.Exists(path)) File.Delete(path); } catch { }
            }
        }

        /// <summary>Loading a second file disposes the stream of the first file.</summary>
        internal static void VerifyReplayLoadDisposesPreviousStream()
        {
            var first = Path.Combine(Path.GetTempPath(), "phase31-replay-first-" + Guid.NewGuid().ToString("N") + ".mcap");
            var second = Path.Combine(Path.GetTempPath(), "phase31-replay-second-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                File.WriteAllBytes(first, RecordingAndIntegrityChecks.BuildMinimalSummaryOnlyMcap());
                File.WriteAllBytes(second, RecordingAndIntegrityChecks.BuildMinimalSummaryOnlyMcap());

                using (var engine = new McapReplayEngine())
                {
                    var streamField = typeof(McapReplayEngine).GetField(
                        "_stream",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    Check(streamField != null, "replay load: stream field remains observable by the disposal regression");

                    engine.Load(first);
                    var previousStream = streamField.GetValue(engine) as Stream;
                    Check(previousStream != null, "replay load: first file stream captured before replacement");

                    engine.Load(second);
                    var previousStreamDisposed = false;
                    try
                    {
                        _ = previousStream.Position;
                    }
                    catch (ObjectDisposedException)
                    {
                        previousStreamDisposed = true;
                    }
                    Check(previousStreamDisposed, "replay load: previous file stream disposed");
                }
            }
            finally
            {
                if (File.Exists(first)) File.Delete(first);
                if (File.Exists(second)) File.Delete(second);
            }
        }

        private sealed class Phase31CaptureLogger : IFoxgloveLogger
        {
            public string LastError { get; private set; }

            public void LogWarning(string message) { }

            public void LogError(string message)
            {
                LastError = message ?? string.Empty;
            }
        }

        static void Check(bool condition, string description)
        {
            if (!condition)
                throw new Exception($"[Phase31] Check failed: {description}");
        }
    }
}
