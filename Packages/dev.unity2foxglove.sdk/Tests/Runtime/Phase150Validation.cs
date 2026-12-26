// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 150 validation for SDK-style channel facade API boundaries.

using System;
using System.IO;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase150Validation
    {
        private static int _passCount;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 150 Tests ---");
            _passCount = 0;

            VerifyChannelFacadePublicApiShape();
            VerifyRawChannelPublishesExactBytes();
            VerifyProtoChannelUsesGenerationGuard();
            VerifyTestSurfaceCompilesProtoWrapperForBehaviorTests();
            VerifyValidationRegistryEntry();

            Console.WriteLine("Phase 150: " + _passCount + " checks passed.\n");
        }

        private static void VerifyChannelFacadePublicApiShape()
        {
            // 150-2 migrated to SessionReplayMcapCompressionAndChannelApiContractsTests.
        }

        private static void VerifyRawChannelPublishesExactBytes()
        {
            // 150-7 migrated to SessionReplayMcapCompressionAndChannelApiContractsTests.
        }

        private static void VerifyProtoChannelUsesGenerationGuard()
        {
            // 150-8 migrated to SessionReplayMcapCompressionAndChannelApiContractsTests.
        }

        private static void VerifyValidationRegistryEntry()
        {
            Check(PhaseValidationRegistry.All.Any(item => item.Flag == "--phase150"),
                "150-12: validation registry exposes the SDK-style channel API flag");
        }

        private static void VerifyTestSurfaceCompilesProtoWrapperForBehaviorTests()
        {
            // 150-11 migrated to SessionReplayMcapCompressionAndChannelApiContractsTests.
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new DirectoryNotFoundException("Could not find repository root.");

            return File.ReadAllText(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);

            Console.WriteLine("[PASS] " + label);
            _passCount++;
        }
    }
}
