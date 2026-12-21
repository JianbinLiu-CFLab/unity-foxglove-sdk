// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 134-29 regression coverage for core smoke script hardening.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase134_29Validation.
    /// </summary>
    public static class Phase134_29Validation
    {
        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 134-29: Core Smoke Scripts ===");
            _passed = 0;

            VerifyTfWebSocketSmokeDiscoversChannels();
            VerifyAttachmentMcapFixtureConstants();

            Console.WriteLine($"Phase 134-29: {_passed} checks passed.");
        }

        private static void VerifyTfWebSocketSmokeDiscoversChannels()
        {
            var source = ReadRepoText("Scripts/smoke/websocket/tf_websocket_smoke.py");
            Check(!source.Contains("TF_CHANNEL_ID", StringComparison.Ordinal),
                "134-29A-2: TF websocket smoke no longer hardcodes a channel id");
            Check(!source.Contains("DEFAULT_STARTUP_FRAMES_TO_DRAIN", StringComparison.Ordinal),
                "134-29A-3: TF websocket smoke drains startup frames for a bounded interval");
        }

        private static void VerifyAttachmentMcapFixtureConstants()
        {
            var source = PhaseValidationSourceHelpers.ReadSplitPythonSource("Scripts/smoke/mcap/phase34_attachment_mcap.py");
            Check(!source.Contains("MESSAGE_RECORD_OFFSET_IN_CHUNK", StringComparison.Ordinal)
                  && !source.Contains("NONZERO_CRC_SENTINEL", StringComparison.Ordinal)
                  && !source.Contains("SUMMARY_OFFSET_ENTRY_COUNT", StringComparison.Ordinal),
                "134-29D-1: attachment MCAP smoke uses semantic fixture constants");
        }

        private static string ReadRepoText(string relativePath)
        {
            var fullPath = Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
                throw new FileNotFoundException("Missing repository file: " + relativePath, fullPath);

            return File.ReadAllText(fullPath);
        }

        private static string RepoRoot
            => Phase16Validation.FindRepoRoot()
               ?? throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new Exception("[FAIL] " + label);

            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
