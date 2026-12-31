// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.IO;
using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class SharedSensorClockContractsTests
    {
        [Fact]
        public void SharedSensorClockOverflowClampContractHolds()
        {
            var clockRoot = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(
                TestSources.RepoRoot,
                "Packages", "backends", "dev.terun.foxglove", "Runtime", "Components", "Manager", "FoxgloveSharedSensorClock.cs")))
                .GetRoot();
            Assert.True(clockRoot.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(b =>
                b.IsKind(SyntaxKind.GreaterThanExpression)
                && b.Left.ToString() == "deltaNs"
                && b.Right.ToString() == "ulong.MaxValue"));
        }

        [Fact]
        public void SensorClockGenerationLifecycleAndLidarConfigContractsHold()
        {
            var clockRoot = SrAuthParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveSharedSensorClock.cs");
            Assert.True(clockRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Any(p => p.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && p.Type.ToString() == "int"
                    && p.Identifier.ValueText == "Generation"));

            var imuRoot = SrAuthParse("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Imu/VirtualImu.cs");
            Assert.True(imuRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(ma => ma.Name.Identifier.ValueText == "SharedSensorClockGeneration"));
            Assert.True(imuRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "SensorGenerationTransition.Apply"));
            Assert.True(imuRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "RetireQueuedSamplesForLifecycleTransition"));
            Assert.True(imuRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Any(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_hasEpoch"
                    && a.Right.ToString() == "false"));

            var lidarRoot = SrAuthParse("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidar.cs");
            Assert.True(lidarRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(ma => ma.Name.Identifier.ValueText == "SharedSensorClockGeneration"));
            Assert.True(lidarRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "NormalizeSerializedNumericConfiguration"));
            var rebuildCalls = lidarRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(inv => inv.Expression.ToString() == "RebuildScanConfiguration")
                .ToArray();
            Assert.NotEmpty(rebuildCalls);
            Assert.True(lidarRoot.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Any(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText.Contains("Configuration changes during Play are deferred until the component is disabled and re-enabled.", StringComparison.Ordinal)));
            Assert.True(lidarRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => (inv.Expression is MemberAccessExpressionSyntax ma && ma.Name.Identifier.ValueText == "SetMotionCompensationTransform"
                        || inv.Expression is MemberBindingExpressionSyntax mb && mb.Name.Identifier.ValueText == "SetMotionCompensationTransform")
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "transform"));
            Assert.True(lidarRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "LidarScanTiming.NextScanStartPhysSeconds"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].ToString() == "_activeScanStartPhysSeconds"
                    && inv.ArgumentList.Arguments[1].ToString() == "_scanPeriod"));
            Assert.True(lidarRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "SensorGenerationTransition.Apply"));
            Assert.True(lidarRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "ScanScheduler.DrainPendingScan"));
            Assert.True(lidarRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_scanClock.Reset"));
            Assert.True(lidarRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_playModeConfigurationWarningGate.Reset"));
            Assert.True(lidarRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_playModeConfigurationWarningGate.TryIssue"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "Application.isPlaying && isActiveAndEnabled"));
            var warnCalls = lidarRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(inv => inv.Expression.ToString() == "WarnIfOwnLayerIncludedInRaycastMask")
                .ToArray();
            Assert.True(warnCalls.Any(w => w.SpanStart > rebuildCalls[0].SpanStart));

            Assert.True(lidarRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_configurationLifecycle.Activate"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression is ObjectCreationExpressionSyntax oc
                    && oc.Type.ToString() == "LidarRuntimeConfiguration"));
            foreach (var prop in new[] { "MaxRangeMeters", "LayerMaskValue", "PublishEmptyFrames" })
            {
                Assert.True(lidarRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                    .Any(ma => ma.ToString() == "_configurationLifecycle.Configuration." + prop));
            }
            Assert.True(lidarRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_configurationLifecycle.Deactivate"));
        }

        private static SyntaxNode SrAuthParse(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(
                TestSources.RepoRoot,
                relativePath.Replace('/', Path.DirectorySeparatorChar)))).GetRoot();
}
}
