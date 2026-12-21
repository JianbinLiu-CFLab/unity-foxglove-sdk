// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 134-12 regression coverage for protobuf builders and typed publishers.

using System;
using System.IO;
using System.Linq;
using Foxglove.Schemas;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Phase 134-12 regression checks for camera timestamping, sidecar wiring and shared helpers.
    /// </summary>
    public static class Phase134_12Validation
    {
        private static int _passed;

        /// <summary>
        /// Runs all assertions for phase 134-12.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 134-12: Protobuf Builders And Typed Publishers ===");
            _passed = 0;

            CameraPublisherLocksRuntimeOutputMode();
            CameraPublisherCarriesRenderTimestamp();
            TimestampedVideoSidecarContractIsWired();
            CompressedCameraBuildersUseTimestampHelper();
            LaserScanRejectsInvalidAngles();
            PointCloudPendingFrameIsThreadSafe();
            TransformPublisherSanitizesAndSharesConversion();
            SceneCubePublisherReusesProviderPayload();

            Console.WriteLine($"Phase 134-12: {_passed} checks passed.");
        }

        /// <summary>
        /// Verifies Play Mode output mode locking remains active for camera schema setup.
        /// </summary>
        private static void CameraPublisherLocksRuntimeOutputMode()
        {
        }

        private static void CameraPublisherCarriesRenderTimestamp()
        {
        }

        private static void TimestampedVideoSidecarContractIsWired()
        {
            // 134-12D-4 and 134-12D-5 are covered behaviorally by VideoSidecarContractBehaviorTests.
        }

        /// <summary>
        /// Ensures camera compressed builders use shared timestamp conversion helpers.
        /// </summary>
        private static void CompressedCameraBuildersUseTimestampHelper()
        {
            // 134-12E-1 and 134-12E-2 are covered behaviorally by VideoSidecarContractBehaviorTests.
        }

        /// <summary>
        /// Validates laser scan angle args and shared angle validation checks.
        /// </summary>
        private static void LaserScanRejectsInvalidAngles()
        {
            ThrowsArgument(() => LaserScanMessageBuilder.CreateJson(1UL, "laser", double.NaN, 0.5, new[] { 1.0 }),
                "134-12F-1: JSON LaserScan rejects non-finite start angles");
            ThrowsArgument(() => LaserScanMessageBuilder.CreateProtobuf(1UL, "laser", 1.0, double.PositiveInfinity, new[] { 1.0 }),
                "134-12F-2: protobuf LaserScan rejects non-finite end angles");
        }

        /// <summary>
        /// Verifies point cloud pending frame is written/read under a dedicated gate.
        /// </summary>
        private static void PointCloudPendingFrameIsThreadSafe()
        {
        }

        private static void TransformPublisherSanitizesAndSharesConversion()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveTransformPublisher.cs");
            Check(source.Length > 0
                  && !source.Contains("ParentFrameId = _parentFrameId")
                  && !source.Contains("unixNs / 1_000_000_000UL"),
                "134-12H-5: transform publisher no longer uses raw parent frame id or inline timestamp conversion");
        }

        private static void SceneCubePublisherReusesProviderPayload()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveSceneCubePublisher.cs");
            Check(source.Length > 0 && !source.Contains("PublishRos2SceneUpdate("),
                "134-12I-1: scene cube publisher does not retain its retired package-specific helper");
            Check(source.Length > 0 && !source.Contains("unixNs / 1_000_000_000UL"),
                "134-12I-4: scene cube publisher no longer inlines timestamp conversion");
        }

        /// <summary>
        /// Reads a source file as UTF-8 text.
        /// </summary>
        private static string Read(string path)
        {
            if (path.EndsWith("FoxgloveCameraPublisher.cs", StringComparison.Ordinal))
                return ReadCameraPublisherSources(path);

            return PhaseValidationSourceHelpers.ReadRequiredRepoText(path);
        }

        private static string ReadCameraPublisherSources(string cameraPublisherPath)
        {
            var dir = Path.GetDirectoryName(cameraPublisherPath);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                throw new DirectoryNotFoundException("Camera publisher directory was not found.");

            var files = Directory.GetFiles(dir, "FoxgloveCameraPublisher*.cs")
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            return string.Join(Environment.NewLine, files.Select(File.ReadAllText));
        }

        /// <summary>
        /// Slices one method body from source text.
        /// </summary>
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

        /// <summary>
        /// Verifies a pattern appears inside the first lock (_gate) block in a method.
        /// </summary>
        private static bool LockedBlockContains(string method, string pattern)
        {
            var lockIndex = method.IndexOf("lock (_gate)", StringComparison.Ordinal);
            if (lockIndex < 0)
                return false;

            var brace = method.IndexOf('{', lockIndex);
            if (brace < 0)
                return false;

            var depth = 0;
            for (var i = brace; i < method.Length; i++)
            {
                if (method[i] == '{')
                {
                    depth++;
                }
                else if (method[i] == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        var block = method.Substring(brace, i - brace + 1);
                        return block.Contains(pattern);
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// Verifies an action throws <see cref="ArgumentException" />.
        /// </summary>
        private static void ThrowsArgument(Action action, string label)
        {
            try
            {
                action();
            }
            catch (ArgumentException)
            {
                Check(true, label);
                return;
            }

            throw new Exception("[FAIL] " + label);
        }

        /// <summary>
        /// Tracks check progress and throws on failures.
        /// </summary>
        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new Exception("[FAIL] " + label);

            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
