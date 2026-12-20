// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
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

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    public sealed class SensorAndRos2NativeStructuralContractTests
    {
        [Fact]
        public void Phase87AndPhase89DracoNativeBindingAndInspectorContracts()
        {
            // Phase87: compressed point-cloud spike publisher isolation & native Draco encoding.
            var spikeRoot = ParseSensorContractCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCompressedPointCloudPublisher.cs");
            var spikeStrings = SensorContractStringLiterals(spikeRoot);
            Assert.Contains("/unity/point_cloud_draco", spikeStrings);
            Assert.Contains("foxglove.CompressedPointCloud", spikeStrings);
            Assert.Contains(spikeRoot.DescendantNodes().OfType<IdentifierNameSyntax>(), i => i.Identifier.ValueText == "DracoPointCloudNativeEncoder");
            var spikePublish = Assert.Single(
                spikeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "PublishPreparedFrame" && m.ParameterList.Parameters.Count == 2);
            var payloadDecl = Assert.Single(
                spikePublish.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "payload"
                     && v.Initializer?.Value is InvocationExpressionSyntax inv
                     && inv.Expression.ToString() == "CompressedPointCloudMessageBuilder.SerializeProtobuf");
            var publishProtoCall = Assert.Single(
                spikePublish.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => SensorContractInvokedName(i) == "PublishProto"
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].ToString() == "payload"
                     && i.ArgumentList.Arguments[1].ToString() == "unixNs");
            Assert.True(payloadDecl.Span.End <= publishProtoCall.SpanStart,
                "FoxgloveCompressedPointCloudPublisher.PublishPreparedFrame must pass serialized payload to PublishProto.");

            // Structural guard moved out of behavior_tests: DracoPointCloudEncoderSidecar.TryEncode rejects invalid lengths before allocating payload buffer.
            var sidecarRoot = ParseSensorContractCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/PointCloud/DracoPointCloudEncoderSidecar.cs");
            var tryEncode = Assert.Single(sidecarRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryEncode");
            var boundsIf = Assert.Single(
                tryEncode.DescendantNodes().OfType<IfStatementSyntax>(),
                ifs => ifs.Condition is BinaryExpressionSyntax orExpr
                       && orExpr.IsKind(SyntaxKind.LogicalOrExpression)
                       && orExpr.Left is BinaryExpressionSyntax leExpr
                       && leExpr.IsKind(SyntaxKind.LessThanOrEqualExpression)
                       && leExpr.Left.ToString() == "payloadLength"
                       && leExpr.Right.ToString() == "0"
                       && orExpr.Right is BinaryExpressionSyntax gtExpr
                       && gtExpr.IsKind(SyntaxKind.GreaterThanExpression)
                       && gtExpr.Left.ToString() == "payloadLength"
                       && gtExpr.Right.ToString() == "MaxPayloadBytes");
            var returnFail = Assert.IsType<ReturnStatementSyntax>(boundsIf.Statement);
            var failCall = Assert.IsType<InvocationExpressionSyntax>(returnFail.Expression);
            Assert.Equal("FailAndStop", failCall.Expression.ToString());
            var payloadAlloc = Assert.Single(
                tryEncode.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(),
                a => a.Type.ElementType.ToString() == "byte" && a.Type.RankSpecifiers.ToString() == "[payloadLength]");
            Assert.True(boundsIf.Span.End <= payloadAlloc.SpanStart,
                "TryEncode must reject non-positive and > MaxPayloadBytes lengths before allocating payload buffer.");

            // Phase89: DracoPointCloudNativeEncoder P/Invoke exact library, entry point names, CallingConvention.Cdecl, ExactSpelling=true, and catch clauses.
            var nativeRoot = ParseSensorContractCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/PointCloud/DracoPointCloudNativeEncoder.cs");
            var nativeLibField = Assert.Single(
                nativeRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "NativeLibraryName");
            Assert.Equal("\"Unity2FoxgloveDracoNative\"", nativeLibField.Initializer?.Value.ToString());

            var nativeMethodsClass = Assert.Single(
                nativeRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.Identifier.ValueText == "NativeMethods");
            foreach (var expectedEntryPoint in new[] { "U2FDracoEncodePointCloud", "U2FDracoGetVersion" })
            {
                var method = Assert.Single(
                    nativeMethodsClass.Members.OfType<MethodDeclarationSyntax>(),
                    m => m.Identifier.ValueText == expectedEntryPoint
                         && m.Modifiers.Any(SyntaxKind.StaticKeyword)
                         && m.Modifiers.Any(SyntaxKind.ExternKeyword));
                var dllImport = Assert.Single(
                    method.AttributeLists.SelectMany(l => l.Attributes),
                    a => a.Name.ToString() == "DllImport");
                var args = dllImport.ArgumentList?.Arguments;
                Assert.NotNull(args);
                Assert.True(args.Value.Count >= 3, $"{expectedEntryPoint} DllImport must declare library, CallingConvention, and ExactSpelling.");
                Assert.Equal("NativeLibraryName", args.Value[0].Expression.ToString());
                var callingConv = Assert.Single(args.Value, a => a.NameEquals?.Name.Identifier.ValueText == "CallingConvention");
                Assert.Equal("CallingConvention.Cdecl", callingConv.Expression.ToString());
                var exactSpelling = Assert.Single(args.Value, a => a.NameEquals?.Name.Identifier.ValueText == "ExactSpelling");
                Assert.Equal("true", exactSpelling.Expression.ToString());
                var entryPointArg = args.Value.FirstOrDefault(a => a.NameEquals?.Name.Identifier.ValueText == "EntryPoint");
                if (entryPointArg != null)
                    Assert.Equal("\"" + expectedEntryPoint + "\"", entryPointArg.Expression.ToString());
            }

            foreach (var (callerName, nativeCallee) in new[]
            {
                ("TryGetAvailability", "U2FDracoGetVersion"),
                ("TryEncodeWithCapacity", "U2FDracoEncodePointCloud"),
            })
            {
                var caller = Assert.Single(
                    nativeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => m.Identifier.ValueText == callerName);
                Assert.Contains(caller.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    i => i.Expression.ToString() == "NativeMethods." + nativeCallee);
                var catches = caller.DescendantNodes().OfType<CatchDeclarationSyntax>().Select(c => c.Type.ToString()).ToHashSet(StringComparer.Ordinal);
                Assert.Contains("DllNotFoundException", catches);
                Assert.Contains("EntryPointNotFoundException", catches);
                Assert.Contains("BadImageFormatException", catches);
            }

            // Phase89: PointCloud Inspector mode labels & ApplyTopicForModeChange wiring.
            var pcEditorRoot = ParseSensorContractCSharp("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs");
            Assert.Contains(pcEditorRoot.DescendantNodes().OfType<IdentifierNameSyntax>(), i => i.Identifier.ValueText == "PointCloudOutputModeLabels");
            Assert.Contains(pcEditorRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => SensorContractInvokedName(i) == "ApplyTopicForModeChange");
        }

        [Fact]
        public void Phase138PPointCloudTfRotationAndWorkerGenerationContracts()
        {
            // Packed PointCloud TF rotation propagation into R2FU bridge dynamic TF anchor with argument-order binding.
            var pcRoot = ParseSensorContractCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            Assert.Contains(pcRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>(), p => p.Identifier.ValueText == "PackedPointCloudTfRotationRos");

            var bridgeRoot = ParseSensorContractCSharp("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityPackedPointCloudBridge.cs");
            var resolveAnchor = Assert.Single(bridgeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ResolveDynamicTfAnchor");
            var resolverCall = Assert.Single(
                resolveAnchor.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "PackedPointCloudTfAnchorResolver.Resolve");
            Assert.Equal(14, resolverCall.ArgumentList.Arguments.Count);
            Assert.Equal("_source.PackedPointCloudTfRotationRos.x", resolverCall.ArgumentList.Arguments[10].Expression.ToString());
            Assert.Equal("_source.PackedPointCloudTfRotationRos.y", resolverCall.ArgumentList.Arguments[11].Expression.ToString());
            Assert.Equal("_source.PackedPointCloudTfRotationRos.z", resolverCall.ArgumentList.Arguments[12].Expression.ToString());
            Assert.Equal("_source.PackedPointCloudTfRotationRos.w", resolverCall.ArgumentList.Arguments[13].Expression.ToString());
            Assert.Contains(resolveAnchor.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                     && a.Left.ToString() == "rotation"
                     && a.Right.ToString() == "new Quaternion(pose.RotationX, pose.RotationY, pose.RotationZ, pose.RotationW)");

            var buildTfMsg = Assert.Single(bridgeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "BuildTfAnchorMessage");
            Assert.Contains(buildTfMsg.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => SensorContractInvokedName(i) == "ResolveDynamicTfAnchor");
            var tfAssignments = buildTfMsg.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Where(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression))
                .ToArray();
            Assert.Contains(tfAssignments, a => a.Left.ToString() == "_tfAnchorTransform.Transform.Rotation.X" && a.Right.ToString() == "rotation.x");
            Assert.Contains(tfAssignments, a => a.Left.ToString() == "_tfAnchorTransform.Transform.Rotation.Y" && a.Right.ToString() == "rotation.y");
            Assert.Contains(tfAssignments, a => a.Left.ToString() == "_tfAnchorTransform.Transform.Rotation.Z" && a.Right.ToString() == "rotation.z");
            Assert.Contains(tfAssignments, a => a.Left.ToString() == "_tfAnchorTransform.Transform.Rotation.W" && a.Right.ToString() == "rotation.w");

            // PointCloud worker generation wiring: EnsureEncodePipelines initializes both pipelines and callers invoke it before Queue/Drain.
            var encodePipelineRoot = ParseSensorContractCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudEncodePipeline.cs");
            Assert.Contains(encodePipelineRoot.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Type.ToString().StartsWith("BackgroundEncodePipeline<", StringComparison.Ordinal));

            var pcFields = pcRoot.DescendantNodes().OfType<FieldDeclarationSyntax>().ToArray();
            Assert.Contains(pcFields, f => f.Declaration.Type.ToString() == "PointCloudEncodePipeline<DracoEncodeRequest, DracoEncodeResult>");
            Assert.Contains(pcFields, f => f.Declaration.Type.ToString() == "PointCloudEncodePipeline<PackedPointCloudRequest, PackedPointCloudResult>");

            var ensurePipelines = Assert.Single(pcRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "EnsureEncodePipelines");
            Assert.Contains(ensurePipelines.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "PointCloudEncodePipeline<DracoEncodeRequest, DracoEncodeResult>");
            Assert.Contains(ensurePipelines.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "PointCloudEncodePipeline<PackedPointCloudRequest, PackedPointCloudResult>");

            var pcAwake = Assert.Single(pcRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Awake");
            Assert.Contains(pcAwake.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => SensorContractInvokedName(i) == "EnsureEncodePipelines");

            var pcUpdate = Assert.Single(pcRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Update");
            var updateEnsure = Assert.Single(pcUpdate.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => SensorContractInvokedName(i) == "EnsureEncodePipelines");
            var dracoDrain = Assert.Single(pcUpdate.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "_dracoEncodePipeline.Drain");
            var packedDrain = Assert.Single(pcUpdate.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "_packedPointCloudPipeline.Drain");
            Assert.True(updateEnsure.Span.End <= dracoDrain.SpanStart && updateEnsure.Span.End <= packedDrain.SpanStart,
                "Update must invoke EnsureEncodePipelines before draining either pipeline.");

            var dracoRoot = ParseSensorContractCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Draco.cs");
            var enqueueDraco = Assert.Single(dracoRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "EnqueueDracoEncodeRequest");
            var dracoEnsure = Assert.Single(enqueueDraco.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => SensorContractInvokedName(i) == "EnsureEncodePipelines");
            var dracoQueue = Assert.Single(enqueueDraco.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "_dracoEncodePipeline.Queue");
            Assert.True(dracoEnsure.Span.End <= dracoQueue.SpanStart,
                "EnqueueDracoEncodeRequest must invoke EnsureEncodePipelines before queueing.");

            var packedRoot = ParseSensorContractCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.PackedPointCloud.cs");
            var enqueuePacked = Assert.Single(packedRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "EnqueuePackedPointCloudRequest");
            var packedEnsure = Assert.Single(enqueuePacked.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => SensorContractInvokedName(i) == "EnsureEncodePipelines");
            var packedQueue = Assert.Single(enqueuePacked.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "_packedPointCloudPipeline.Queue");
            Assert.True(packedEnsure.Span.End <= packedQueue.SpanStart,
                "EnqueuePackedPointCloudRequest must invoke EnsureEncodePipelines before queueing.");
        }

        [Fact]
        public void Phase138SImuNativeBridgeDiscoveryAndBindingContracts()
        {
            var bridgeRoot = ParseSensorContractCSharp("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityImuNativeBridge.cs");
            var refresh = Assert.Single(bridgeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "RefreshBindings");
            Assert.Contains(refresh.DescendantNodes().OfType<GenericNameSyntax>(),
                g => g.Identifier.ValueText == "FindObjectsByType" && g.TypeArgumentList.Arguments.Any(a => a.ToString() == "VirtualImu"));
            Assert.Contains(refresh.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "binding.Subscribe");

            // Subscribe attaches handler with +=; Dispose detaches with -=.
            var subscribe = Assert.Single(bridgeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Subscribe");
            Assert.Contains(subscribe.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                     && a.Left.ToString() == "_source.ImuNativeFrameReady"
                     && a.Right.ToString() == "OnFrameReady");
            var dispose = Assert.Single(bridgeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Dispose");
            Assert.Contains(dispose.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                     && a.Left.ToString() == "_source.ImuNativeFrameReady"
                     && a.Right.ToString() == "OnFrameReady");

            // TryEnsurePublisher creates IPublisher<sensor_msgs.msg.Imu> on Topic and assigns _publisher.
            var tryEnsure = Assert.Single(bridgeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryEnsurePublisher");
            Assert.Contains(tryEnsure.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                     && a.Left.ToString() == "_publisher"
                     && a.Right is InvocationExpressionSyntax inv
                     && inv.Expression is MemberAccessExpressionSyntax ma
                     && ma.Expression.ToString() == "_node"
                     && ma.Name is GenericNameSyntax gn
                     && gn.Identifier.ValueText == "CreatePublisher"
                     && gn.TypeArgumentList.Arguments.Count == 1
                     && gn.TypeArgumentList.Arguments[0].ToString() == "sensor_msgs.msg.Imu"
                     && inv.ArgumentList.Arguments.Count == 1
                     && inv.ArgumentList.Arguments[0].ToString() == "Topic");

            // Update and OnFrameReady both exit early when !Ros2NativeOutputPolicy.Enabled.
            var update = Assert.Single(bridgeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Update");
            var updatePolicyIf = update.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(ifs => HasNegatedRos2OutputPolicyCheck(ifs.Condition));
            Assert.NotNull(updatePolicyIf);
            Assert.Contains(updatePolicyIf.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => SensorContractInvokedName(i) == "ClearBindings");
            Assert.Contains(updatePolicyIf.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(), _ => true);

            var onFrameReady = Assert.Single(bridgeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "OnFrameReady");
            var framePolicyIf = onFrameReady.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(ifs => HasNegatedRos2OutputPolicyCheck(ifs.Condition));
            Assert.NotNull(framePolicyIf);
            Assert.Contains(framePolicyIf.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(), _ => true);
            var publishCall = Assert.Single(onFrameReady.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "_publisher.Publish");
            Assert.True(framePolicyIf.Span.End <= publishCall.SpanStart, "OnFrameReady must gate publishing on Ros2NativeOutputPolicy.Enabled.");

            var asmdefJson = JObject.Parse(ReadSensorContractRepoFile("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Unity2Foxglove.Ros2ForUnity.Native.asmdef"));
            var references = Assert.IsType<JArray>(asmdefJson["references"]).Select(token => token.Value<string>()).ToArray();
            Assert.Single(references, item => string.Equals(item, "Unity.FoxgloveSDK.Sensors", StringComparison.Ordinal));
        }

        [Fact]
        public void Phase163_17CrossThreadStateLaserScanFrameIdAndPointCloudTeardownContracts()
        {
            // PointCloudPublishState._hasSourceDrivenFrames uses exact Interlocked.Exchange transitions and Volatile.Read.
            var stateRoot = ParseSensorContractCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudPublishState.cs");
            Assert.Contains(stateRoot.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Type.ToString() == "int" && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_hasSourceDrivenFrames"));
            var markDriven = Assert.Single(stateRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "MarkSourceDriven");
            Assert.Contains(markDriven.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Interlocked.Exchange"
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].ToString() == "ref _hasSourceDrivenFrames"
                     && i.ArgumentList.Arguments[1].ToString() == "1");
            var resetDriven = Assert.Single(stateRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ResetSourceDriven");
            Assert.Contains(resetDriven.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Interlocked.Exchange"
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].ToString() == "ref _hasSourceDrivenFrames"
                     && i.ArgumentList.Arguments[1].ToString() == "0");
            var shouldSuppress = Assert.Single(stateRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ShouldSuppressTransformFallback");
            Assert.Contains(shouldSuppress.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression)
                     && b.Left is InvocationExpressionSyntax inv
                     && inv.Expression.ToString() == "Volatile.Read"
                     && inv.ArgumentList.Arguments.Count == 1
                     && inv.ArgumentList.Arguments[0].ToString() == "ref _hasSourceDrivenFrames"
                     && b.Right.ToString() == "0");

            // FoxgloveLaserScanPublisher passes SanitizeNonEmptyFrameId(...) directly as the frameId argument to TryPublishScan.
            var laserRoot = ParseSensorContractCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveLaserScanPublisher.cs");
            var eventPath = Assert.Single(laserRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "PublishFrameOnMainThread");
            var eventPublish = Assert.Single(eventPath.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => SensorContractInvokedName(i) == "TryPublishScan");
            Assert.Equal("SanitizeNonEmptyFrameId(frameId, \"laser\")", eventPublish.ArgumentList.Arguments[1].ToString());
            var cadencePath = Assert.Single(laserRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Update");
            var cadencePublish = Assert.Single(cadencePath.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => SensorContractInvokedName(i) == "TryPublishScan");
            Assert.Equal("SanitizeNonEmptyFrameId(_frameId, \"laser\")", cadencePublish.ArgumentList.Arguments[1].ToString());

            // FoxglovePointCloudPublisher.OnDisable clears pending frame BEFORE stopping Draco & packed pipelines.
            var pcRoot = ParseSensorContractCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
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
            // VirtualLidar._layerMask defaults to Physics.DefaultRaycastLayers and flows through LidarRuntimeConfiguration to RaycastCommand QueryParameters.
            var lidarRoot = ParseSensorContractCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidar.cs");
            var layerMaskDecl = Assert.Single(
                lidarRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "_layerMask");
            Assert.Equal("Physics.DefaultRaycastLayers", layerMaskDecl.Initializer?.Value.ToString());
            var rebuildCfg = Assert.Single(lidarRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "RebuildScanConfiguration");
            var cfgCtor = Assert.Single(rebuildCfg.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(), o => o.Type.ToString() == "LidarRuntimeConfiguration");
            Assert.Equal("_layerMask.value", cfgCtor.ArgumentList.Arguments[2].Expression.ToString());

            // Maze demo scene builder (package sample) exits early during Play Mode before destroying/creating scene objects, and sets 10 Hz + DefaultRaycastLayers.
            var builderRoot = ParseSensorContractCSharp("Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Editor/Phase138MazeDemoSceneBuilder.cs");
            var buildScene = Assert.Single(builderRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "BuildScene");
            var playGuard = Assert.Single(
                buildScene.DescendantNodes().OfType<IfStatementSyntax>(),
                ifs => ifs.Condition.ToString() == "EditorApplication.isPlayingOrWillChangePlaymode");
            Assert.Contains(playGuard.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(), _ => true);
            var firstDestroy = buildScene.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => SensorContractInvokedName(i) == "DestroyImmediate");
            Assert.True(playGuard.Span.End <= firstDestroy.SpanStart, "BuildScene must return on Play Mode before destroying existing roots.");
            Assert.Contains(builderRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => SensorContractInvokedName(i) == "SetField"
                     && i.ArgumentList.Arguments.Any(a => a.ToString() == "\"_publishRateHz\"")
                     && i.ArgumentList.Arguments.Any(a => a.ToString() == "10f"));
            Assert.Contains(builderRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => SensorContractInvokedName(i) == "SetField"
                     && i.ArgumentList.Arguments.Any(a => a.ToString() == "\"_layerMask\"")
                     && i.ArgumentList.Arguments.Any(a => a.ToString().Contains("DefaultRaycastLayers", StringComparison.Ordinal)));

            var bootstrapRoot = ParseSensorContractCSharp("Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Phase138MazeDemoBootstrap.cs");
            Assert.Contains(bootstrapRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => SensorContractInvokedName(i) == "SetPrivateField"
                     && i.ArgumentList.Arguments.Any(a => a.ToString() == "\"_publishRateHz\"")
                     && i.ArgumentList.Arguments.Any(a => a.ToString() == "10f"));
            Assert.Contains(bootstrapRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => SensorContractInvokedName(i) == "SetPrivateField"
                     && i.ArgumentList.Arguments.Any(a => a.ToString() == "\"_layerMask\"")
                     && i.ArgumentList.Arguments.Any(a => a.ToString().Contains("DefaultRaycastLayers", StringComparison.Ordinal)));

            // Maze demo vehicle controller assigns IgnoreRaycastLayer (2) recursively on root and every child.
            var vehicleRoot = ParseSensorContractCSharp("Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Phase138LidarVehicleController.cs");
            Assert.Contains(vehicleRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "IgnoreRaycastLayer" && v.Initializer?.Value.ToString() == "2");
            var buildVehicle = Assert.Single(
                vehicleRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "BuildVehicle" && m.ParameterList.Parameters.Count == 3);
            Assert.Contains(buildVehicle.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "SetLayerRecursively"
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].ToString() == "root"
                     && i.ArgumentList.Arguments[1].ToString() == "IgnoreRaycastLayer");
            var setLayer = Assert.Single(vehicleRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "SetLayerRecursively");
            Assert.Contains(setLayer.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression) && a.Left.ToString() == "go.layer" && a.Right.ToString() == "layer");
            Assert.Contains(setLayer.DescendantNodes().OfType<ForEachStatementSyntax>(),
                fe => fe.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(i => i.Expression.ToString() == "SetLayerRecursively"));

            // End-to-end LiDAR Draco snapshot bypass: VirtualLidarScanScheduler -> VirtualLidar -> VirtualLidarScanFramePublisher.
            var schedulerRoot = ParseSensorContractCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs");
            var schedulePending = Assert.Single(schedulerRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "SchedulePendingScan");
            Assert.Contains(schedulePending.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "QueryParameters" && o.ArgumentList.Arguments[0].ToString() == "layerMask.value");
            var consumePending = Assert.Single(schedulerRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ConsumePendingScan");
            Assert.Contains(consumePending.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => SensorContractInvokedName(i) == "AppendOrCopyPendingPointDataSegment"
                     && i.ArgumentList.Arguments.Count >= 6
                     && i.ArgumentList.Arguments[3].ToString() == "useNativeSnapshot"
                     && i.ArgumentList.Arguments[5].ToString().Contains("activeScanPointSnapshot", StringComparison.Ordinal));
            var appendOrCopy = Assert.Single(schedulerRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "AppendOrCopyPendingPointDataSegment");
            var nativeIf = Assert.Single(appendOrCopy.DescendantNodes().OfType<IfStatementSyntax>(), ifs => ifs.Condition.ToString() == "useNativeSnapshot");
            Assert.Contains(nativeIf.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => SensorContractInvokedName(i) == "CopyPendingPointDataSegment");
            Assert.Contains(nativeIf.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(), _ => true);
            var fallbackAppend = Assert.Single(appendOrCopy.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => SensorContractInvokedName(i) == "AppendPendingPointDataSegment");
            Assert.True(nativeIf.Span.End <= fallbackAppend.SpanStart, "AppendOrCopyPendingPointDataSegment must return after native snapshot copy and skip managed append.");
            var copySegment = Assert.Single(schedulerRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "CopyPendingPointDataSegment");
            Assert.Contains(copySegment.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "NativeArray<VirtualLidarPointData>.Copy");

            var useNativePath = Assert.Single(lidarRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "UseNativePointCloudSnapshotPath");
            Assert.Contains(useNativePath.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.Name.Identifier.ValueText == "CanQueueVirtualLidarNativeFrame");
            var publishActive = Assert.Single(lidarRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "PublishActiveScan");
            Assert.Contains(publishActive.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_scanFramePublisher.TryPublishActiveScan"
                     && i.ArgumentList.Arguments.Any(a => a.ToString() == "_activeScanRepresentation")
                     && i.ArgumentList.Arguments.Any(a => a.ToString() == "ref _activeScanPointSnapshot"));

            var framePubRoot = ParseSensorContractCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarScanFramePublisher.cs");
            var tryPublishActive = Assert.Single(framePubRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryPublishActiveScan");
            Assert.Contains(tryPublishActive.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => SensorContractInvokedName(i) == "TryPublishNativeDracoScan");
            var notNativeIf = Assert.Single(tryPublishActive.DescendantNodes().OfType<IfStatementSyntax>(), ifs => ifs.Condition.ToString() == "!publishedNative");
            var managedAppendCall = Assert.Single(tryPublishActive.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => SensorContractInvokedName(i) == "AppendValidSnapshotPoints");
            Assert.True(managedAppendCall.SpanStart >= notNativeIf.SpanStart && managedAppendCall.Span.End <= notNativeIf.Span.End,
                "AppendValidSnapshotPoints must only execute inside if (!publishedNative).");
            var tryNativeDraco = Assert.Single(framePubRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryPublishNativeDracoScan");
            var queueIf = Assert.Single(
                tryNativeDraco.DescendantNodes().OfType<IfStatementSyntax>(),
                ifs => ifs.Condition is PrefixUnaryExpressionSyntax notExpr
                       && notExpr.IsKind(SyntaxKind.LogicalNotExpression)
                       && notExpr.Operand is InvocationExpressionSyntax queueCall
                       && SensorContractInvokedName(queueCall) == "TryQueueVirtualLidarDracoFrame");
            Assert.Contains(queueIf.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(), r => r.Expression?.ToString() == "false");
            var clearSnapshot = Assert.Single(tryNativeDraco.DescendantNodes().OfType<AssignmentExpressionSyntax>(), a => a.Left.ToString() == "snapshot" && a.Right.IsKind(SyntaxKind.NullLiteralExpression));
            Assert.True(queueIf.Span.End <= clearSnapshot.SpanStart, "TryPublishNativeDracoScan must transfer snapshot ownership only after successful queueing.");
        }

        [Fact]
        public void Phase138QTransformFallbackChecksChildNullBeforeActiveInHierarchy()
        {
            var fallbackRoot = ParseSensorContractCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudTransformFrameBuilder.cs");
            var createMethod = Assert.Single(fallbackRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "CreateFrameFromTransforms");
            var nullGuardIf = Assert.Single(
                createMethod.DescendantNodes().OfType<IfStatementSyntax>(),
                ifs => ifs.Condition is BinaryExpressionSyntax b
                       && b.IsKind(SyntaxKind.EqualsExpression)
                       && b.Left.ToString() == "child"
                       && b.Right.IsKind(SyntaxKind.NullLiteralExpression));
            Assert.Contains(nullGuardIf.Statement.DescendantNodesAndSelf().OfType<ContinueStatementSyntax>(), _ => true);
            var activeIf = Assert.Single(
                createMethod.DescendantNodes().OfType<IfStatementSyntax>(),
                ifs => ifs.Condition.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma => ma.Name.Identifier.ValueText == "activeInHierarchy"));
            Assert.True(nullGuardIf.Span.End <= activeIf.SpanStart,
                "TransformPointCloudSource must short-circuit with continue on child == null before reading activeInHierarchy.");
        }

        private static CompilationUnitSyntax ParseSensorContractCSharp(string relativePath)
        {
            var options = new CSharpParseOptions(preprocessorSymbols: new[]
            {
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                "UNITY_EDITOR",
                "UNITY_EDITOR_WIN"
            });
            return CSharpSyntaxTree.ParseText(ReadSensorContractRepoFile(relativePath), options).GetCompilationUnitRoot();
        }

        private static string ReadSensorContractRepoFile(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected file: " + relativePath);
            return File.ReadAllText(fullPath);
        }

        private static string[] SensorContractStringLiterals(SyntaxNode root)
            => root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToArray();

        private static string SensorContractInvokedName(InvocationExpressionSyntax call)
        {
            return call.Expression switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText,
                _ => call.Expression.ToString()
            };
        }

        private static bool HasNegatedRos2OutputPolicyCheck(ExpressionSyntax condition)
            => condition.DescendantNodesAndSelf().OfType<PrefixUnaryExpressionSyntax>()
                .Any(u => u.IsKind(SyntaxKind.LogicalNotExpression)
                          && u.Operand.ToString() == "Ros2NativeOutputPolicy.Enabled");
    }
}
