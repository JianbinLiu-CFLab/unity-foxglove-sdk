// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 138Q architecture decomposition regression coverage.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Source-boundary checks for the Phase 138Q god-object decomposition pass.
    /// </summary>
    public static partial class Phase138QValidation
    {
        private static void CameraPublisherDelegatesReadbackTiming()
        {
            // 138Q-16A migrated to CoreSensorHotPathAndMcapRegistryContractsTests.
        }

        private static void VirtualLidarDelegatesScanLayout()
        {
            // 138Q-8B migrated to CoreSensorHotPathAndMcapRegistryContractsTests.
        }

        private static void VirtualLidarDelegatesScanBuffers()
        {
            // 138Q-19B migrated to CoreSensorHotPathAndMcapRegistryContractsTests.
        }

        private static void VirtualLidarDelegatesScanClock()
        {
            // 138Q-10B migrated to CoreSensorHotPathAndMcapRegistryContractsTests.
        }

        private static void VirtualLidarDelegatesUnityNumericsConversions()
        {
            // 138Q-17B migrated to CoreSensorHotPathAndMcapRegistryContractsTests.
        }

        private static string Read(string relativePath)
        {
            if (SourceCache.TryGetValue(relativePath, out var cached))
                return cached;

            var path = RepoPath(relativePath);
            if (!File.Exists(path))
                throw new InvalidOperationException("Phase 138Q cannot find expected file: " + path);
            var text = File.ReadAllText(path);
            SourceCache[relativePath] = text;
            return text;
        }

        private static string ReadPointCloudPublisherSources()
        {
            var dir = RepoPath("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers");
            const string cacheKey = "FoxglovePointCloudPublisher*.cs";
            if (SourceCache.TryGetValue(cacheKey, out var cached))
                return cached;

            var output = new StringBuilder();
            foreach (var file in Directory.GetFiles(dir, "FoxglovePointCloudPublisher*.cs"))
                output.AppendLine(File.ReadAllText(file));
            var text = output.ToString();
            SourceCache[cacheKey] = text;
            return text;
        }

        private static string RepoPath(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot()
                ?? throw new DirectoryNotFoundException("Could not find repository root for Phase138Q validation.");
            return Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static int IndexOf(string text, string pattern)
            => text.IndexOf(pattern, StringComparison.Ordinal);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);

            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
