// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-28 validation for R2FU native bridge lifecycle hardening.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_28Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-28: R2FU Native Bridge Lifecycle ===");
            _passed = 0;

            NativeRuntimeFailuresAreMutedDuringShutdown();
            CameraMessageBuilderToleratesNullCollections();
            R2fuProviderRejectsUntypedPayloads();
            NativeCallbackThreadAssumptionsRemainAuditable();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 163-28: {_passed} checks passed.");
        }

        private static void NativeRuntimeFailuresAreMutedDuringShutdown()
        {
            foreach (var bridge in new[] { "Imu", "Camera" })
            {
                var source = ReadRepoText(
                    "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnity" + bridge + "NativeBridge.cs");
                var ensure = PhaseValidationSourceHelpers.SourceMethodWithPreprocessorSymbols(
                    source, "private bool EnsureRos2UnityReady", "UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR_WIN", "UNITY_EDITOR");
                var method = (MethodDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration(ensure);
                var reports = method.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Where(call => call.Expression is IdentifierNameSyntax name && name.Identifier.ValueText == "RecordRos2Failure")
                    .ToArray();
                Check(reports.Length == 2 && reports.All(call =>
                        call.Parent is ExpressionStatementSyntax statement && statement.Parent is IfStatementSyntax guard
                        && guard.Statement == statement
                        && SyntaxFactory.AreEquivalent(guard.Condition, SyntaxFactory.ParseExpression("!IsShuttingDown"))),
                    "163-28C-" + (bridge == "Imu" ? "1" : "2") + ": " + bridge + " reports runtime failures only outside shutdown");
            }
        }

        private static void CameraMessageBuilderToleratesNullCollections()
        {
            // 163-28E-1..2 migrated to SensorImuPointCloudAndDemoContractsTests.
        }

        private static void R2fuProviderRejectsUntypedPayloads()
        {
            var binding = ReadRepoText(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/FoxRunRos2CustomPublisherBinding.cs");
            // Positive checks in 163-28F migrated to SensorImuPointCloudAndDemoContractsTests.
            Check(!binding.Contains("payload ?? Array.Empty<byte>()", StringComparison.Ordinal),
                "163-28F: typed bindings do not coerce null payloads to empty byte arrays");
        }

        private static void NativeCallbackThreadAssumptionsRemainAuditable()
        {
            var imu = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Imu/VirtualImu.cs");
            var update = (MethodDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration(
                PhaseValidationSourceHelpers.SourceMethod(imu, "private void Update()"));
            Check(update.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(call =>
                    SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression(
                        "_nativeFrameDispatch.Invoke(nativeFrameHandler, nativeFrame, ReportNativeFrameSubscriberFailure)"))),
                "163-28G-1: VirtualImu native frame handoff remains on the Update drain path");
            // 163-28G-2 migrated to SensorImuPointCloudAndDemoContractsTests.
        }

        private static void PhaseWiringIsPresent()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            // 163-28H-1 migrated to SensorImuPointCloudAndDemoContractsTests.
            Check(registry.Contains("--phase163-28", StringComparison.Ordinal)
                  && registry.Contains("Phase163_28Validation.Validate", StringComparison.Ordinal),
                "163-28H-2: validation registry exposes --phase163-28");
        }

        private static string ReadRepoText(string relativePath)
        {
            var path = Path.Combine(Phase16Validation.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            return File.ReadAllText(path);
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
