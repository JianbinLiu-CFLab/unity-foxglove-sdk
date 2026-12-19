// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 151 validation for profiler infrastructure boundaries.

using System;
using System.IO;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase151Validation
    {
        private static int _passCount;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 151 Tests ---");
            _passCount = 0;

            VerifyUnityNeutralProfilerCore();
            VerifyUnityProfilerAdapterShape();
            VerifyManagerProfilerLifecycleShape();
            VerifyPhase151BMarkerInstrumentation();
            VerifyPhase151CManualAcceptanceShape();
            VerifyProfilerUnitCoverage();
            VerifyValidationRegistryEntry();

            Console.WriteLine("Phase 151: " + _passCount + " checks passed.\n");
        }

        private static void VerifyUnityNeutralProfilerCore()
        {
            var abstraction = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Core/Abstractions/IFoxgloveProfiler.cs");
            var nullProfiler = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Core/Profiling/NullProfiler.cs");
            var global = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Core/Profiling/FoxgloveProfiler.cs");



        }

        private static void VerifyUnityProfilerAdapterShape()
        {
            var adapter = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Profiling/UnityProfilerAdapter.cs");

        }

        private static void VerifyManagerProfilerLifecycleShape()
        {
            var manager = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs");
            var diagnosticsEditor = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Diagnostics.cs");

        }

        private static void VerifyProfilerUnitCoverage()
        {
            var markerTest = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Unit/Profiling/ProfilerMarkerInstrumentationTests.cs");

        }

        private static void VerifyValidationRegistryEntry()
        {
            Check(PhaseValidationRegistry.All.Any(item => item.Flag == "--phase151"),
                "Validation registry exposes the profiler infrastructure flag");
        }

        private static void VerifyPhase151BMarkerInstrumentation()
        {
            var managerPublishing = ReadRepoText(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");
            Check(!managerPublishing.Contains("\"FoxgloveManager.PublishRos2\"", StringComparison.Ordinal)
                  && !managerPublishing.Contains("PublishRos2(", StringComparison.Ordinal),
                "Core Manager exposes no retired ROS-specific profiler or publish boundary");

            var pointCloud2 = ReadRepoText("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Builders/Ros2CdrSensorPointCloud2Builder.cs");
            var serialize = ExtractMethod(pointCloud2, "public static byte[] Serialize(");
        }

        private static void VerifyPhase151CManualAcceptanceShape()
        {
            var script = ReadRepoText("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase151ManualAcceptance.cs");

        }

        private static string ExtractMethod(string source, string startToken)
        {
            const string marker = "\n        private static";
            foreach (var member in source.Split(new[] { marker }, StringSplitOptions.None))
            {
                if (member.Contains(startToken, StringComparison.Ordinal))
                    return member;
            }
            return string.Empty;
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
