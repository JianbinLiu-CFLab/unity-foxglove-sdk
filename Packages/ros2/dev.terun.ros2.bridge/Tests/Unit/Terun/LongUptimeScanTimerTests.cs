// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2Bridge.Tests/Unit/Terun
// Purpose: Locks production discovery scans to double-precision monotonic deadlines.

using System;
using Unity2Foxglove.Ros2Bridge.UnitTests.Harness;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Terun
{
    [Trait("Phase", "187")]
    [Trait("Domain", "LongUptime")]
    public sealed class LongUptimeScanTimerTests
    {
        [Fact]
        public void GeneratedSourceGateRetainsHalfSecondCadenceAtFloatPrecisionBoundary()
        {
            const double start = 8_388_608D;
            var nextScanAt = 0D;

            Assert.True(Ros2BridgeGeneratedSourceScanGate.TryAdvance(start, ref nextScanAt));
            Assert.Equal(start + 0.5D, nextScanAt);
            Assert.False(Ros2BridgeGeneratedSourceScanGate.TryAdvance(start + 0.25D, ref nextScanAt));
            Assert.True(Ros2BridgeGeneratedSourceScanGate.TryAdvance(start + 0.5D, ref nextScanAt));
            Assert.Equal(start + 1D, nextScanAt);
            Assert.False(Ros2BridgeGeneratedSourceScanGate.TryAdvance(start + 0.75D, ref nextScanAt));
        }

        [Fact]
        public void PackedPointCloudBackpressureCooldownUsesDoublePrecisionUnscaledTime()
        {
            var source = TestSources.Text(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityPackedPointCloudBridge.cs");
            var options = Microsoft.CodeAnalysis.CSharp.CSharpParseOptions.Default
                .WithPreprocessorSymbols("UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var root = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(source, options).GetRoot();
            var fields = System.Linq.Enumerable.ToList(
                System.Linq.Enumerable.OfType<Microsoft.CodeAnalysis.CSharp.Syntax.FieldDeclarationSyntax>(
                    root.DescendantNodes()));

            Assert.True(System.Linq.Enumerable.Any(fields,
                f => System.Linq.Enumerable.Any(f.Modifiers, m => Microsoft.CodeAnalysis.CSharpExtensions.IsKind(m, Microsoft.CodeAnalysis.CSharp.SyntaxKind.PrivateKeyword))
                     && System.Linq.Enumerable.Any(f.Modifiers, m => Microsoft.CodeAnalysis.CSharpExtensions.IsKind(m, Microsoft.CodeAnalysis.CSharp.SyntaxKind.ConstKeyword))
                     && f.Declaration.Type.ToString() == "double"
                     && System.Linq.Enumerable.Any(f.Declaration.Variables, v => v.Identifier.ValueText == "ZenohBackpressureCooldownSeconds")));
            Assert.True(System.Linq.Enumerable.Any(fields,
                f => System.Linq.Enumerable.Any(f.Modifiers, m => Microsoft.CodeAnalysis.CSharpExtensions.IsKind(m, Microsoft.CodeAnalysis.CSharp.SyntaxKind.PrivateKeyword))
                     && f.Declaration.Type.ToString() == "double"
                     && System.Linq.Enumerable.Any(f.Declaration.Variables, v => v.Identifier.ValueText == "_zenohBackpressureSuppressUntil")));
            var comparisons = System.Linq.Enumerable.OfType<Microsoft.CodeAnalysis.CSharp.Syntax.BinaryExpressionSyntax>(
                root.DescendantNodes());
            Assert.True(System.Linq.Enumerable.Any(comparisons,
                b => Microsoft.CodeAnalysis.CSharpExtensions.IsKind(b, Microsoft.CodeAnalysis.CSharp.SyntaxKind.LessThanExpression)
                     && b.Left.ToString() == "Time.unscaledTimeAsDouble"
                     && b.Right.ToString() == "_zenohBackpressureSuppressUntil"));
        }
    }
}
