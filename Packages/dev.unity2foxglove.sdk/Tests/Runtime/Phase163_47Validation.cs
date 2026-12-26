// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-47 review closure for MCAP/replay validation hardening.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_47Validation
    {
        private static int _passed;

        public static void Validate()
        {
            _passed = 0;

            var compression = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Common/McapCompression.cs");
            Check(!compression.Contains("InvalidOperationException($\"LZ4 decompressed size mismatch", StringComparison.Ordinal)
                  && !compression.Contains("InvalidOperationException($\"Zstd decompressed size mismatch", StringComparison.Ordinal),
                "163-47A-1: compressed MCAP size mismatches use malformed-data exceptions");

            var phase50 = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase50Validation.cs");
            // Positive checks in 163-47B-1, 163-47C-1, and 163-47D-1 migrated to McapReplayRemoteAndDecodeRegistryContractsTests.
            Check(!phase50.Contains("source.Contains(\"len > int.MaxValue\")", StringComparison.Ordinal),
                "163-47B-1: non-message oversized chunk length avoids string-matching len > int.MaxValue");

            Console.WriteLine($"Phase 163-47: {_passed} MCAP/replay review checks passed.");
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidDataException("[FAIL] " + label);
            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
