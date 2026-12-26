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
            VerifyPhase151BMarkerInstrumentation();
            VerifyPhase151CManualAcceptanceShape();
            VerifyValidationRegistryEntry();

            Console.WriteLine("Phase 151: " + _passCount + " checks passed.\n");
        }

        private static void VerifyUnityNeutralProfilerCore()
        {
            var abstraction = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Core/Abstractions/IFoxgloveProfiler.cs");
            var nullProfiler = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Core/Profiling/NullProfiler.cs");

            Check(!abstraction.Contains("UnityEngine", StringComparison.Ordinal)
                  && !abstraction.Contains("Unity.Profiling", StringComparison.Ordinal),
                "Profiler abstraction is Unity-neutral");

            Check(!nullProfiler.Contains("public IDisposable Sample(string name) => new", StringComparison.Ordinal),
                "NullProfiler avoids allocating a new scope per sample");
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
            var pointCloud2Root = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(pointCloud2).GetRoot();
            var serializeMethods = System.Linq.Enumerable.ToList(
                System.Linq.Enumerable.Where(
                    System.Linq.Enumerable.OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>(pointCloud2Root.DescendantNodes()),
                    m => m.Identifier.ValueText == "Serialize" || m.Identifier.ValueText == "SerializeOwned"));
            var serialize = string.Join("\n", System.Linq.Enumerable.Select(serializeMethods, m => m.ToFullString()));
            Check(serializeMethods.Count > 0 && !serialize.Contains("EnsureLittleEndianRuntime();", StringComparison.Ordinal),
                "PointCloud2 CDR Serialize does not repeat the static endian guard");
        }

        private static void VerifyPhase151CManualAcceptanceShape()
        {
            var script = ReadRepoText("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase151ManualAcceptance.cs");

            Check(!script.Contains("new ProfilerMarker($", StringComparison.Ordinal)
                  && !script.Contains("BeginSample($", StringComparison.Ordinal)
                  && !script.Contains("Sample($", StringComparison.Ordinal),
                "Phase151 manual acceptance script uses no dynamic marker names");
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
