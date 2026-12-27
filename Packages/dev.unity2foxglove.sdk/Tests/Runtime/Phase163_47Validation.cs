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

            // 163-47A-1..D-1 migrated to McapReplayRemoteAndDecodeRegistryContractsTests and ProfilerFoxRunEmitterAndHarnessHygieneContractsTests.

            Console.WriteLine("[MIGRATED] Phase 163-47: all checks migrated to xUnit (McapReplayRemoteAndDecodeRegistryContractsTests, ProfilerFoxRunEmitterAndHarnessHygieneContractsTests).");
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
