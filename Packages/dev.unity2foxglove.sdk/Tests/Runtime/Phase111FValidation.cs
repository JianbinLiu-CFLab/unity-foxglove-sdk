// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 111F R2FU runtime lifecycle and review-fix validation.

using System;
using System.IO;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase111FValidation.
    /// </summary>
    public static class Phase111FValidation
    {
        private const string RuntimeScripts =
            "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts";
        private const string SamplePath =
            "Packages/dev.unity2foxglove.ros2forunity/Samples~/ROS2 For Unity External Adapter";
        private const string ImportedSamplePath =
            "Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/ROS2 For Unity External Adapter";
        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 111F: R2FU Runtime And Lifecycle Review Fixes ===");
            _passed = 0;

            VerifyVendoredRuntimeLifecycle();
            VerifyImportedSampleSync();
            VerifyValidationWiring();

            Console.WriteLine($"Phase 111F: {_passed} checks passed.");
        }

        private static void VerifyVendoredRuntimeLifecycle()
        {
            var runtime = ReadRepoText(RuntimeScripts + "/ROS2ForUnity.cs");
            var currentLifecycle = runtime.Contains("LifecycleState", StringComparison.Ordinal)
                                   && runtime.Contains("referenceCount", StringComparison.Ordinal)
                                   && runtime.Contains("AcquireContextOwner", StringComparison.Ordinal)
                                   && runtime.Contains("public void Dispose()", StringComparison.Ordinal)
                                   && runtime.Contains("GC.SuppressFinalize(this)", StringComparison.Ordinal);
            Check(!runtime.Contains("~ROS2ForUnity", StringComparison.Ordinal)
                  && currentLifecycle,
                "111F-E2: ROS2ForUnity uses deterministic ownership instead of finalizer shutdown");

            var node = ReadRepoText(RuntimeScripts + "/ROS2Node.cs");
            Check(!node.Contains("~ROS2Node", StringComparison.Ordinal),
                "111F-E3: ROS2Node has no native finalizer cleanup");

            var component = ReadRepoText(RuntimeScripts + "/ROS2UnityComponent.cs");
            Check(!component.Contains("OnDisable()", StringComparison.Ordinal),
                "111F-E4: ROS2UnityComponent does not define OnDisable");

            var core = ReadRepoText(RuntimeScripts + "/ROS2UnityCore.cs");
            Check(!core.Contains("private volatile bool cachedOk", StringComparison.Ordinal),
                "173-055-D1: ROS2UnityCore keeps cachedOk non-volatile");

            var timeUtils = ReadRepoText(RuntimeScripts + "/Time/TimeUtils.cs");
            Check(!timeUtils.Contains("(uint)(nanosec %", StringComparison.Ordinal),
                "111F-E7: TimeUtils avoids direct uint modulo conversion on nanosec");

            var sensor = ReadRepoText(RuntimeScripts + "/Sensor.cs");
            Check(!sensor.Contains("clockSubscriber", StringComparison.Ordinal),
                "111F-E8: Sensor omits clockSubscriber");

            foreach (var example in new[]
            {
                "ROS2TalkerExample.cs",
                "ROS2ListenerExample.cs",
                "ROS2ClientExample.cs",
                "ROS2ServiceExample.cs",
                "ROS2PerformanceTest.cs",
                "PostInstall.cs"
            })
            {
                Check(!RepoFileExists(RuntimeScripts + "/" + example),
                    "111F-E10: leaky upstream example is not shipped: " + example);
            }
        }

        private static void VerifyImportedSampleSync()
        {
            foreach (var fileName in new[]
            {
                "Phase110Ros2ForUnityContextFactory.cs",
                "Phase110Ros2ForUnityContext.cs",
                "Phase110Ros2ForUnityStringSmoke.cs"
            })
            {
                var packageSample = Normalize(ReadRepoText(SamplePath + "/" + fileName));
                var importedSample = Normalize(ReadRepoText(ImportedSamplePath + "/" + fileName));
                Check(packageSample == importedSample,
                    "111F-H1: imported Unity sample matches package sample: " + fileName);
            }
        }

        private static void VerifyValidationWiring()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("--phase111f", StringComparison.Ordinal)
                  && registry.Contains("Phase111FValidation.Validate", StringComparison.Ordinal),
                "111F-I1: registry wires --phase111f");
        }

        private static string Normalize(string text)
        {
            return text.Replace("\r\n", "\n").TrimEnd();
        }

        private static bool RepoFileExists(string relativePath)
        {
            return File.Exists(RepoPath(relativePath));
        }

        private static string ReadRepoText(string relativePath)
        {
            var path = RepoPath(relativePath);
            if (!File.Exists(path))
                throw new FileNotFoundException("Missing required Phase111F file: " + relativePath, path);
            return PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);
        }

        private static string RepoPath(string relativePath)
        {
            return Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static string RepoRoot()
        {
            var root = Phase16Validation.FindRepoRoot();
            if (string.IsNullOrEmpty(root))
                throw new DirectoryNotFoundException("Could not find repository root for Phase111F validation.");
            return root;
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
            _passed++;
            Console.WriteLine("[PASS] " + message);
        }
    }
}
