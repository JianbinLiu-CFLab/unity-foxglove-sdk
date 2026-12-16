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
            var builder = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityCameraMessageBuilder.cs");
            Check(builder.Contains("if (values == null)", StringComparison.Ordinal)
                  && builder.Contains("return Array.Empty<double>();", StringComparison.Ordinal),
                "163-28E-1: CameraInfo distortion collection copy handles null as an empty ROS2 array");
            Check(builder.Contains("if (source == null || destination == null)", StringComparison.Ordinal),
                "163-28E-2: CameraInfo matrix copy skips null source or destination arrays without throwing");
        }

        private static void R2fuProviderRejectsUntypedPayloads()
        {
            var provider = ReadRepoText(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/FoxRunRos2TransportProvider.cs");
            var binding = ReadRepoText(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/FoxRunRos2CustomPublisherBinding.cs");
            Check(provider.Contains(
                      "R2FU routes are emitted as generated typed ROS2 bindings, not untyped byte payloads.",
                      StringComparison.Ordinal)
                  && provider.Contains("FoxRunTransportPublishResult.Rejected", StringComparison.Ordinal)
                  && binding.Contains("if (ReferenceEquals(mapped, null))", StringComparison.Ordinal)
                  && binding.Contains("return false;", StringComparison.Ordinal)
                  && !binding.Contains("payload ?? Array.Empty<byte>()", StringComparison.Ordinal),
                "163-28F: the R2FU Provider rejects untyped payloads and typed bindings skip null mapped messages");
        }

        private static void NativeCallbackThreadAssumptionsRemainAuditable()
        {
            var imu = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Imu/VirtualImu.cs");
            var pointCloud = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.PackedPointCloud.cs");

            var update = (MethodDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration(
                PhaseValidationSourceHelpers.SourceMethod(imu, "private void Update()"));
            Check(update.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(call =>
                    SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression(
                        "_nativeFrameDispatch.Invoke(nativeFrameHandler, nativeFrame, ReportNativeFrameSubscriberFailure)"))),
                "163-28G-1: VirtualImu native frame handoff remains on the Update drain path");
            Check(PhaseValidationSourceHelpers.SourceMethod(pointCloud, "PublishCompletedPackedPointCloudPayload").Contains("PublishPackedPointCloudFrameReady", StringComparison.Ordinal),
                "163-28G-2: PointCloud2 native frame handoff remains explicit after worker payload completion");
        }

        private static void PhaseWiringIsPresent()
        {
            var project = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(project.Contains("Phase163_28Validation.cs", StringComparison.Ordinal),
                "163-28H-1: runtime test project compiles Phase163_28Validation");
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
