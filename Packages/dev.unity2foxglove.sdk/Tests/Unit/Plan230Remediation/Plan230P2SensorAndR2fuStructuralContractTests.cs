// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Plan230Remediation
// Purpose: Roslyn AST structural contracts restoring uncovered Phase87, Phase89, Phase138P, Phase138S, Phase163-17, Phase138I, and Phase138Q guards.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Plan230Remediation
{
    public sealed class Plan230P2SensorAndR2fuStructuralContractTests
    {
        [Fact]
        public void Phase87AndPhase89DracoNativeBindingAndInspectorContracts()
        {
            // Phase87: compressed point-cloud spike publisher isolation & native Draco encoding.
            var spikeRoot = Plan230P2SensorParse("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCompressedPointCloudPublisher.cs");
            var spikeStrings = Plan230P2SensorStrings(spikeRoot);
            Assert.Contains("/unity/point_cloud_draco", spikeStrings);
            Assert.Contains("foxglove.CompressedPointCloud", spikeStrings);
            Assert.Contains(spikeRoot.DescendantNodes().OfType<IdentifierNameSyntax>(), i => i.Identifier.ValueText == "DracoPointCloudNativeEncoder");
            Assert.Contains(spikeRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => Plan230P2SensorInvokedName(i) == "SerializeProtobuf");

            // Phase89: DracoPointCloudNativeEncoder P/Invoke library, entry points, and missing/incompatible DLL catches.
            var nativeRoot = Plan230P2SensorParse("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/PointCloud/DracoPointCloudNativeEncoder.cs");
            Assert.Contains("Unity2FoxgloveDracoNative", Plan230P2SensorStrings(nativeRoot));
            var dllImports = nativeRoot.DescendantNodes().OfType<AttributeSyntax>()
                .Where(a => a.Name.ToString() == "DllImport").ToArray();
            Assert.True(dllImports.Length >= 2, "DracoPointCloudNativeEncoder must keep both native DllImport entry points.");
            var nativeCatches = nativeRoot.DescendantNodes().OfType<CatchDeclarationSyntax>().Select(c => c.Type.ToString()).ToHashSet(StringComparer.Ordinal);
            Assert.Contains("DllNotFoundException", nativeCatches);
            Assert.Contains("EntryPointNotFoundException", nativeCatches);
            Assert.Contains("BadImageFormatException", nativeCatches);

            // Phase89: PointCloud Inspector mode labels & ApplyTopicForModeChange wiring.
            var pcEditorRoot = Plan230P2SensorParse("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs");
            Assert.Contains(pcEditorRoot.DescendantNodes().OfType<IdentifierNameSyntax>(), i => i.Identifier.ValueText == "PointCloudOutputModeLabels");
            Assert.Contains(pcEditorRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => Plan230P2SensorInvokedName(i) == "ApplyTopicForModeChange");
        }

        [Fact]
        public void Phase138PPointCloudTfRotationAndWorkerGenerationContracts()
        {
            // Packed PointCloud TF rotation propagation into R2FU bridge dynamic TF anchor.
            var pcRoot = Plan230P2SensorParse("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            Assert.Contains(pcRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>(), p => p.Identifier.ValueText == "PackedPointCloudTfRotationRos");

            var bridgeRoot = Plan230P2SensorParse("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityPackedPointCloudBridge.cs");
            var resolveAnchor = Assert.Single(bridgeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ResolveDynamicTfAnchor");
            Assert.Contains(resolveAnchor.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.Name.Identifier.ValueText == "PackedPointCloudTfRotationRos");

            // PointCloud worker generation wiring: PointCloudEncodePipeline wraps BackgroundEncodePipeline and publisher wires both Draco & packed pipelines.
            var encodePipelineRoot = Plan230P2SensorParse("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudEncodePipeline.cs");
            Assert.Contains(encodePipelineRoot.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Type.ToString().StartsWith("BackgroundEncodePipeline<", StringComparison.Ordinal));

            var pcFields = pcRoot.DescendantNodes().OfType<FieldDeclarationSyntax>().ToArray();
            Assert.Contains(pcFields, f => f.Declaration.Type.ToString() == "PointCloudEncodePipeline<DracoEncodeRequest, DracoEncodeResult>");
            Assert.Contains(pcFields, f => f.Declaration.Type.ToString() == "PointCloudEncodePipeline<PackedPointCloudRequest, PackedPointCloudResult>");
        }

        [Fact]
        public void Phase138SImuNativeBridgeDiscoveryAndBindingContracts()
        {
            var bridgeRoot = Plan230P2SensorParse("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityImuNativeBridge.cs");
            Assert.Contains(bridgeRoot.DescendantNodes().OfType<GenericNameSyntax>(),
                g => g.Identifier.ValueText == "FindObjectsByType" && g.TypeArgumentList.Arguments.Any(a => a.ToString() == "VirtualImu"));
            Assert.Contains(bridgeRoot.DescendantNodes().OfType<IdentifierNameSyntax>(), i => i.Identifier.ValueText == "ImuNativeFrameReady");
            Assert.Contains(bridgeRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == "Ros2NativeOutputPolicy.Enabled");
            Assert.Contains(bridgeRoot.DescendantNodes().OfType<GenericNameSyntax>(),
                g => g.Identifier.ValueText == "IPublisher" && g.TypeArgumentList.Arguments.Any(a => a.ToString() == "sensor_msgs.msg.Imu"));

            var asmdefJson = JObject.Parse(Plan230P2SensorReadFile("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Unity2Foxglove.Ros2ForUnity.Native.asmdef"));
            var references = Assert.IsType<JArray>(asmdefJson["references"]).Select(token => token.Value<string>()).ToArray();
            Assert.Single(references, item => string.Equals(item, "Unity.FoxgloveSDK.Sensors", StringComparison.Ordinal));
        }

        [Fact]
        public void Phase163_17CrossThreadStateLaserScanFrameIdAndPointCloudTeardownContracts()
        {
            // PointCloudPublishState._hasSourceDrivenFrames uses Interlocked.Exchange + Volatile.Read.
            var stateRoot = Plan230P2SensorParse("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudPublishState.cs");
            Assert.Contains(stateRoot.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Type.ToString() == "int" && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_hasSourceDrivenFrames"));
            var stateInvocations = stateRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
            Assert.Contains(stateInvocations, i => Plan230P2SensorInvokedName(i) == "Exchange" && i.ArgumentList.ToString().Contains("_hasSourceDrivenFrames", StringComparison.Ordinal));
            Assert.Contains(stateInvocations, i => Plan230P2SensorInvokedName(i) == "Read" && i.ArgumentList.ToString().Contains("_hasSourceDrivenFrames", StringComparison.Ordinal));

            // FoxgloveLaserScanPublisher calls SanitizeNonEmptyFrameId in BOTH event-driven and cadence-driven paths.
            var laserRoot = Plan230P2SensorParse("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveLaserScanPublisher.cs");
            var eventPath = Assert.Single(laserRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "PublishFrameOnMainThread");
            var cadencePath = Assert.Single(laserRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Update");
            Assert.Contains(eventPath.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => Plan230P2SensorInvokedName(i) == "SanitizeNonEmptyFrameId");
            Assert.Contains(cadencePath.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => Plan230P2SensorInvokedName(i) == "SanitizeNonEmptyFrameId");

            // FoxglovePointCloudPublisher.OnDisable clears pending frame BEFORE stopping Draco & packed pipelines.
            var pcRoot = Plan230P2SensorParse("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            var onDisable = Assert.Single(pcRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "OnDisable");
            var takePending = onDisable.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(i => i.Expression.ToString() == "_pendingFrameSlot.Take");
            var stopDraco = onDisable.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>()
                .FirstOrDefault(c => c.Expression.ToString() == "_dracoEncodePipeline" && c.WhenNotNull.ToString().Contains("Stop(", StringComparison.Ordinal));
            var stopPacked = onDisable.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>()
                .FirstOrDefault(c => c.Expression.ToString() == "_packedPointCloudPipeline" && c.WhenNotNull.ToString().Contains("Stop(", StringComparison.Ordinal));
            Assert.NotNull(takePending);
            Assert.NotNull(stopDraco);
            Assert.NotNull(stopPacked);
            Assert.True(takePending.SpanStart < stopDraco.SpanStart, "OnDisable must clear pending frame slot before stopping Draco pipeline.");
            Assert.True(takePending.SpanStart < stopPacked.SpanStart, "OnDisable must clear pending frame slot before stopping packed pipeline.");
        }

        [Fact]
        public void Phase138IMazeDemoGuardsAndVirtualLidarDracoSnapshotContracts()
        {
            // VirtualLidar._layerMask defaults to Physics.DefaultRaycastLayers and is forwarded to raycast commands.
            var lidarRoot = Plan230P2SensorParse("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidar.cs");
            Assert.Contains(lidarRoot.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_layerMask"));

            // Maze demo scene builder (package sample) guards Play Mode, sets 10 Hz publish rate, and sets _layerMask to DefaultRaycastLayers.
            var builderRoot = Plan230P2SensorParse("Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Editor/Phase138MazeDemoSceneBuilder.cs");
            var buildScene = Assert.Single(builderRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "BuildScene");
            Assert.Contains(buildScene.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.ToString() == "EditorApplication.isPlayingOrWillChangePlaymode");
            Assert.Contains(builderRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => Plan230P2SensorInvokedName(i) == "SetField"
                     && i.ArgumentList.Arguments.Any(a => a.ToString() == "\"_publishRateHz\"")
                     && i.ArgumentList.Arguments.Any(a => a.ToString() == "10f"));
            Assert.Contains(builderRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => Plan230P2SensorInvokedName(i) == "SetField"
                     && i.ArgumentList.Arguments.Any(a => a.ToString() == "\"_layerMask\"")
                     && i.ArgumentList.Arguments.Any(a => a.ToString().Contains("DefaultRaycastLayers", StringComparison.Ordinal)));

            var bootstrapRoot = Plan230P2SensorParse("Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Phase138MazeDemoBootstrap.cs");
            Assert.Contains(bootstrapRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => Plan230P2SensorInvokedName(i) == "SetPrivateField"
                     && i.ArgumentList.Arguments.Any(a => a.ToString() == "\"_publishRateHz\"")
                     && i.ArgumentList.Arguments.Any(a => a.ToString() == "10f"));
            Assert.Contains(bootstrapRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => Plan230P2SensorInvokedName(i) == "SetPrivateField"
                     && i.ArgumentList.Arguments.Any(a => a.ToString() == "\"_layerMask\"")
                     && i.ArgumentList.Arguments.Any(a => a.ToString().Contains("DefaultRaycastLayers", StringComparison.Ordinal)));

            // Maze demo vehicle controller assigns IgnoreRaycastLayer (2) recursively so LiDAR does not self-hit.
            var vehicleRoot = Plan230P2SensorParse("Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Phase138LidarVehicleController.cs");
            Assert.Contains(vehicleRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "IgnoreRaycastLayer" && v.Initializer?.Value.ToString() == "2");

            // VirtualLidarScanFramePublisher attempts pooled VirtualLidarPointData[] Draco snapshot bypass.
            var framePubRoot = Plan230P2SensorParse("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarScanFramePublisher.cs");
            Assert.Contains(framePubRoot.DescendantNodes().OfType<ArrayTypeSyntax>(), a => a.ElementType.ToString() == "VirtualLidarPointData");
            Assert.Contains(framePubRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => Plan230P2SensorInvokedName(i) == "TryQueueVirtualLidarDracoFrame");
        }

        [Fact]
        public void Phase138QTransformFallbackChecksChildNullBeforeActiveInHierarchy()
        {
            var fallbackRoot = Plan230P2SensorParse("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudTransformFrameBuilder.cs");
            var createMethod = Assert.Single(fallbackRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "CreateFrameFromTransforms");
            var nullGuard = createMethod.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .FirstOrDefault(b => b.IsKind(SyntaxKind.EqualsExpression) && b.Left.ToString() == "child" && b.Right.IsKind(SyntaxKind.NullLiteralExpression));
            var activeAccess = createMethod.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .FirstOrDefault(ma => ma.Name.Identifier.ValueText == "activeInHierarchy");
            Assert.NotNull(nullGuard);
            Assert.NotNull(activeAccess);
            Assert.True(nullGuard.SpanStart < activeAccess.SpanStart, "TransformPointCloudSource must check child == null before reading activeInHierarchy.");
        }

        private static CompilationUnitSyntax Plan230P2SensorParse(string relativePath)
        {
            var options = new CSharpParseOptions(preprocessorSymbols: new[]
            {
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                "UNITY_EDITOR",
                "UNITY_EDITOR_WIN"
            });
            return CSharpSyntaxTree.ParseText(Plan230P2SensorReadFile(relativePath), options).GetCompilationUnitRoot();
        }

        private static string Plan230P2SensorReadFile(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected file: " + relativePath);
            return File.ReadAllText(fullPath);
        }

        private static string[] Plan230P2SensorStrings(SyntaxNode root)
            => root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToArray();

        private static string Plan230P2SensorInvokedName(InvocationExpressionSyntax call)
        {
            return call.Expression switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText,
                _ => call.Expression.ToString()
            };
        }
    }
}
