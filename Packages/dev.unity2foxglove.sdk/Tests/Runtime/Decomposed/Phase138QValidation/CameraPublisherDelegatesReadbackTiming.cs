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
            var timing = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraReadbackTiming.cs");

            Check(!timing.Contains("Dictionary<ulong, long>", StringComparison.Ordinal),
                "architecture guard: 138Q-16A: camera readback timing state lives in a focused helper");
        }

        private static void VirtualLidarDelegatesScanLayout()
        {
            var lidar = Read("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidar.cs");

            Check(!lidar.Contains("var columnCounts = new int[_scanColumnCount]", StringComparison.Ordinal)
                  && !lidar.Contains("Bucket ray indices by column once", StringComparison.Ordinal),
                "architecture guard: 138Q-8B: VirtualLidar delegates scan column bucketing");
        }

        private static void VirtualLidarDelegatesScanBuffers()
        {
            var lidar = Read("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidar.cs");

            Check(!lidar.Contains("private NativeArray<RaycastCommand> _commands", StringComparison.Ordinal)
                  && !lidar.Contains("private NativeArray<RaycastHit> _results", StringComparison.Ordinal)
                  && !lidar.Contains("private NativeArray<float> _rayTimeOffsets", StringComparison.Ordinal)
                  && !lidar.Contains("private NativeArray<ushort> _rayRings", StringComparison.Ordinal)
                  && !lidar.Contains("private NativeArray<VirtualLidarPointData> _pointData", StringComparison.Ordinal),
                "architecture guard: 138Q-19B: VirtualLidar delegates NativeArray ownership and budget/profile math");
        }

        private static void VirtualLidarDelegatesScanClock()
        {
            var lidar = Read("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidar.cs");

            Check(!lidar.Contains("_scanClockInitialized", StringComparison.Ordinal)
                  && !lidar.Contains("_scanEpochUnixNs", StringComparison.Ordinal)
                  && !lidar.Contains("_scanEpochPhysSeconds", StringComparison.Ordinal)
                  && !lidar.Contains("private ulong ComputeScanStartUnixNs", StringComparison.Ordinal),
                "architecture guard: 138Q-10B: VirtualLidar delegates scan clock epoch and timestamp math");
        }

        private static void VirtualLidarDelegatesUnityNumericsConversions()
        {
            var lidar = Read("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidar.cs");
            var sensorUnit = Read("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/SensorUnitProfile.cs");

            Check(!lidar.Contains("new System.Numerics.Vector3(value.x, value.y, value.z)", StringComparison.Ordinal)
                  && !sensorUnit.Contains("private static float CleanNearZero", StringComparison.Ordinal),
                "architecture guard: 138Q-17B: VirtualLidar and SensorUnitProfile delegate duplicated Unity/Numerics conversions");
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

        private static string SliceMethod(string source, string signature)
        {
            var index = source.IndexOf(signature, StringComparison.Ordinal);
            if (index < 0)
                return "";

            var brace = source.IndexOf('{', index);
            if (brace < 0)
                return "";

            var depth = 0;
            for (var i = brace; i < source.Length; i++)
            {
                if (source[i] == '{')
                {
                    depth++;
                }
                else if (source[i] == '}')
                {
                    depth--;
                    if (depth == 0)
                        return source.Substring(index, i - index + 1);
                }
            }

            return source.Substring(index);
        }

        private static int CountOccurrences(string source, string value)
        {
            var count = 0;
            var offset = 0;
            while ((offset = source.IndexOf(value, offset, StringComparison.Ordinal)) >= 0)
            {
                count++;
                offset += value.Length;
            }

            return count;
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);

            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
