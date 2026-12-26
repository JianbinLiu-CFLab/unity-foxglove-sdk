// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Validates Phase 140-5 replay object adapter review fixes.

using System;
using System.IO;
using System.Text.RegularExpressions;
using Unity.FoxgloveSDK.Core;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Review-driven validation for replay object adapter defects found in Phase 140-5.
    /// </summary>
    public static class Phase140_5Validation
    {
        private const string AdapterPath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs";

        private const string ReplayContextPath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/ReplayMessageContext.cs";

        private const string ProtobufParserPath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/ReplayProtobufParser.cs";

        private static int _passed;

        /// <summary>Runs all Phase 140-5 replay adapter review checks.</summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 140-5: Replay object adapter review fixes ===");
            _passed = 0;

            ReplayAdapterDoesNotReclassifyManagerNonPose();
            ReplayAdapterCachesLookupMissesAndEvictsStaleTransforms();
            ReplayAdapterReadsPartialJsonFieldsSafely();
            ReplayAdapterReflectionCacheAvoidsHotPathStringKeys();

            Console.WriteLine($"Phase 140-5: {_passed} checks passed.");
        }

        private static void ReplayAdapterDoesNotReclassifyManagerNonPose()
        {
            // 140-5B-1 migrated to McapReplayRemoteAndDecodeRegistryContractsTests.
        }

        private static void ReplayAdapterCachesLookupMissesAndEvictsStaleTransforms()
        {
            // 140-5C-3 migrated to SessionReplayMcapCompressionAndChannelApiContractsTests.
        }

        private static void ReplayAdapterReadsPartialJsonFieldsSafely()
        {
            // 140-5D-1 migrated to SessionReplayMcapCompressionAndChannelApiContractsTests.
        }

        private static void ReplayAdapterReflectionCacheAvoidsHotPathStringKeys()
        {
            // 140-5E-3 migrated to SessionReplayMcapCompressionAndChannelApiContractsTests.
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new InvalidOperationException("Could not find repository root.");

            return File.ReadAllText(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new Exception("[FAIL] " + message);

            _passed++;
            Console.WriteLine("[PASS] " + message);
        }
    }
}
