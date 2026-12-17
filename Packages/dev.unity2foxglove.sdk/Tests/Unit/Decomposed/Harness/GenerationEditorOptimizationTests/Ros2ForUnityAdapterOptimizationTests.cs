// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 140-68/69/70/71/72/73 generation and editor optimization checks.

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Editor;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{

    [Trait("Phase", "140-72")]
    [Trait("Domain", "Harness")]
    public sealed class Ros2ForUnityAdapterOptimizationTests
    {
        [Fact]
        public void NativeBridgesReuseScanCollections()
        {
            foreach (var file in new[]
            {
                "Ros2ForUnityCameraNativeBridge.cs",
                "Ros2ForUnityImuNativeBridge.cs",
                "Ros2ForUnityPackedPointCloudBridge.cs",
                "Ros2ForUnityTransformNativeBridge.cs"
            })
            {
                var root = CSharpSyntaxTree.ParseText(
                    TestSources.Text("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/" + file),
                    CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY2FOXGLOVE_ROS2_FOR_UNITY")).GetRoot();
                var fields = root.DescendantNodes().OfType<FieldDeclarationSyntax>().ToArray();
                var locals = root.DescendantNodes().OfType<VariableDeclaratorSyntax>().ToArray();
                Assert.True(fields.Any(f =>
                    f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                    && f.Declaration.Type.ToString() == "HashSet<int>"));
                Assert.True(fields.Any(f =>
                    f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                    && f.Declaration.Type.ToString() == "List<int>"));
                Assert.True(root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(c => c.Expression is MemberAccessExpressionSyntax m
                        && m.Name.Identifier.ValueText == "Clear"
                        && c.ArgumentList.Arguments.Count == 0));
                Assert.False(locals.Any(v => v.Identifier.ValueText == "seen"
                    && v.Initializer != null
                    && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("new HashSet<int>()"))));
                Assert.False(locals.Any(v => v.Identifier.ValueText == "stale"
                    && v.Initializer != null
                    && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("new List<int>()"))));
            }
        }

        [Fact]
        public void CameraBridgeDiscoversPublishersOnceAndKeepsOwnershipDeferred()
        {
            var cameraBridge = TestSources.Text("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityCameraNativeBridge.cs");
            var refreshBindings = TestSources.Slice(cameraBridge, "private void RefreshBindings()", "        private void RefreshRawImageBindings");
            var cameraInfo = TestSources.Text("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityCameraInfoBinding.cs");
            var pointCloudBridge = TestSources.Text("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityPackedPointCloudBridge.cs");
            var transformBridge = TestSources.Text("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityTransformNativeBridge.cs");
            var builder = TestSources.Text("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityPointCloud2MessageBuilder.cs");

            Assert.Contains("var cameraPublishers = FindObjectsByType<FoxgloveCameraPublisher>", refreshBindings, StringComparison.Ordinal);
            Assert.Contains("RefreshImageBindings(cameraPublishers)", refreshBindings, StringComparison.Ordinal);
            Assert.Contains("RefreshRawImageBindings(cameraPublishers)", refreshBindings, StringComparison.Ordinal);
            Assert.Equal(1, TestSources.Count(cameraBridge, "FindObjectsByType<FoxgloveCameraPublisher>"));
            Assert.Contains("Transforms = new[]", cameraInfo, StringComparison.Ordinal);
            Assert.Contains("Transforms = new[]", pointCloudBridge, StringComparison.Ordinal);
            Assert.Contains("Transforms = new[]", transformBridge, StringComparison.Ordinal);
            Assert.Contains("new sensor_msgs.msg.PointField[packedFields.Count]", builder, StringComparison.Ordinal);
        }

        [Fact]
        public void Phase14072MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_72Validation.cs", "--phase140-72", "Phase140_72Validation.Validate");
    }
}
