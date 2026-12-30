// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    public sealed class PublisherDelegationContractTests
    {
        [Fact]
        public void CameraDelegatesVideoAndJpegWorkToTheirOwnPipelines()
        {
            var camera = ReadPublisherMembers("FoxgloveCameraPublisher");
            RequirePublisherCall(camera, "EnsureVideoSidecarStarted", "CameraVideoSidecarConfigFactory.Create");
            RequirePublisherCall(camera, "EnsureCaptureResources", "CameraVideoSidecarConfigFactory.ResolveDimension");
            RequirePublisherCall(camera, "QueueJpegFrame", "_jpegPublishPipeline.TryQueueFrame");
            RequirePublisherCall(camera, "DrainCompletedJpegFrames", "_jpegPublishPipeline.DrainCompleted");
            RequirePublisherCall(camera, "EnsureJpegWorkerStarted", "_jpegPublishPipeline.EnsureWorkerStarted");
            RequirePublisherCall(camera, "StopJpegWorker", "_jpegPublishPipeline?.StopWorker");
            RequirePublisherCall(camera, "RememberReadbackStart", "EnsureJpegPublishPipeline");
            RequirePublisherCall(camera, "RememberReadbackStart", "_jpegPublishPipeline.RememberReadbackStart");
            RequirePublisherCall(camera, "TakeReadbackLatencyMs", "_jpegPublishPipeline.TakeReadbackLatencyMs");
            RequirePublisherCall(camera, "ClearReadbackTiming", "_jpegPublishPipeline?.ClearReadbackTiming");
            var nodes = camera.SelectMany(member => member.DescendantNodes()).ToArray();
            Assert.DoesNotContain(nodes.OfType<MemberAccessExpressionSyntax>(), member =>
                member.Expression is IdentifierNameSyntax type &&
                ((type.Identifier.ValueText == "CameraVideoSidecarOptionsFactory"
                    && member.Name.Identifier.ValueText.StartsWith("Create", System.StringComparison.Ordinal))
                || (type.Identifier.ValueText == "CameraVideoFrameGeometry"
                    && member.Name.Identifier.ValueText == "TryGetRgb24FrameByteCount")));
            Assert.DoesNotContain(nodes.OfType<LiteralExpressionSyntax>(), literal =>
                literal.Token.ValueText.StartsWith("dimensionMismatch=byteCount", System.StringComparison.Ordinal));
        }

        [Fact]
        public void CameraUsesCaptureResourcesAndSensorProfileResolver()
        {
            var camera = ReadPublisherMembers("FoxgloveCameraPublisher");
            RequirePublisherCall(camera, "EnsureCaptureResources", "_captureResources.Ensure");
            RequirePublisherCall(camera, "CleanupResources", "_captureResources.Cleanup");
            RequirePublisherCall(camera, "LateUpdate", "_captureResources.CaptureCamera.Render");
            RequirePublisherCall(camera, "PublishJpegFrame", "_captureResources.EncodeJpeg");
            var tick = camera.OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == "LateUpdate");
            Assert.Contains(tick.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), access =>
                SyntaxFactory.AreEquivalent(access, SyntaxFactory.ParseExpression("_captureResources.CaptureRenderTexture")));
            RequirePublisherCall(camera, "ResolveSensorProfile", "CameraSensorProfileResolver.ResolveProfile");
            RequirePublisherCall(camera, "ResolveFrameId", "CameraSensorProfileResolver.ResolveFrameId");
            RequirePublisherCall(camera, "ResolveSensorCameraImageTopic", "CameraSensorProfileResolver.ResolveImageTopic");
            RequirePublisherCall(camera, "ResolveSensorCameraRawImageTopic", "CameraSensorProfileResolver.ResolveRawImageTopic");
            RequirePublisherCall(camera, "ApplySensorProfileDefaults", "CameraSensorProfileResolver.ApplyDefaults");
            RequirePublisherCall(camera, "HasSensorCompressedImageDemand", "CameraSensorProfileResolver.HasCompressedImageDemand");
            RequirePublisherCall(camera, "HasSensorRawImageDemand", "CameraSensorProfileResolver.HasRawImageDemand");
            Assert.DoesNotContain(camera.SelectMany(member => member.DescendantNodes()).OfType<MemberAccessExpressionSyntax>(),
                access => access.Name.Identifier.ValueText == "Serialize"
                    && access.Expression is IdentifierNameSyntax type
                    && type.Identifier.ValueText is "Ros2CdrSensorCompressedImageBuilder" or "Ros2CdrCompressedImageBuilder");
        }

        [Fact]
        public void CameraRoutesOutputPolicyDiagnosticsAndBackpressure()
        {
            var camera = ReadPublisherMembers("FoxgloveCameraPublisher");
            RequirePublisherCall(camera, "LockRuntimeOutputMode", "_outputModeRuntimeLock.Lock");
            RequirePublisherCall(camera, "UnlockRuntimeOutputMode", "_outputModeRuntimeLock.Unlock");
            Assert.Contains(camera.OfType<PropertyDeclarationSyntax>().SelectMany(p => p.DescendantNodes())
                .OfType<InvocationExpressionSyntax>(), call => SyntaxFactory.AreEquivalent(call.Expression,
                    SyntaxFactory.ParseExpression("_outputModeRuntimeLock.Resolve")));
            RequirePublisherCall(camera, "PublishCompletedJpegFrame", "_diagnostics.RecordJpegEncodeResult");
            RequirePublisherCall(camera, "EmitCameraDiagnosticsIfNeeded", "_diagnostics.LogCameraIfNeeded");
            RequirePublisherCall(camera, "RecordVideoDimensionMismatchDrop", "_diagnostics.RecordVideoDimensionMismatchDrop");
            RequirePublisherCall(camera, "EmitVideoDiagnosticsIfNeeded", "_diagnostics.LogVideoIfNeeded");
            RequirePublisherCall(camera, "AllowJpegCaptureByBackpressure", "_backpressureGate.AllowCapture");
            RequirePublisherCall(camera, "PublishJpegFrame", "_backpressureGate.ResetSkipLogCount");
            RequirePublisherCall(camera, "ResetBackpressureState", "_backpressureGate.Reset");
        }

        [Fact]
        public void PointCloudQueuesTypedRequestsAndRecordsEncoderResults()
        {
            var cloud = ReadPublisherMembers("FoxglovePointCloudPublisher");
            var pipelines = cloud.OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == "EnsureEncodePipelines");
            foreach (var entry in new[] { (Prefix: "DracoEncode", Field: "_dracoEncodePipeline"),
                                          (Prefix: "PackedPointCloud", Field: "_packedPointCloudPipeline") })
            {
                var request = entry.Prefix + "Request";
                var queue = "QueueVirtualLidar" + entry.Prefix;
                var enqueue = "Enqueue" + request;
                var method = cloud.OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == queue);
                Assert.Contains(method.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                    node => node.Type is IdentifierNameSyntax type && type.Identifier.ValueText == request);
                var encoder = SyntaxFactory.ParseExpression(entry.Prefix == "DracoEncode"
                    ? "PointCloudWorkerEncoders.EncodeDracoRequest"
                    : "PointCloudWorkerEncoders.EncodePackedPointCloudRequest");
                Assert.Contains(pipelines.DescendantNodes().OfType<ArgumentSyntax>(), arg =>
                    SyntaxFactory.AreEquivalent(arg.Expression, encoder));
                RequirePublisherCall(cloud, enqueue, entry.Field + ".Queue");
                RequirePublisherCall(cloud, enqueue, "_diagnostics.RecordDrop");
                RequirePublisherCall(cloud, queue, "_diagnostics.RecordPrepared");
            }
            RequirePublisherCall(cloud, "PublishCompletedDracoPayload", "_diagnostics.RecordEncodeResult");
            RequirePublisherCall(cloud, "PublishCompletedPackedPointCloudPayload", "_diagnostics.RecordPackedPointCloudResult");
            RequirePublisherCall(cloud, "Update", "_diagnostics.LogIfReady");
        }

        [Fact]
        public void PointCloudUsesPreparedDemandFrameSlotAndTransformFallback()
        {
            var cloud = ReadPublisherMembers("FoxglovePointCloudPublisher");
            RequirePublisherCall(cloud, "Update", "_transformPointCloudSource.CreateFrameFromTransforms");
            RequirePublisherCall(cloud, "MarkSourceDrivenPointCloud", "_publishState.MarkSourceDriven");
            RequirePublisherCall(cloud, "ShouldSuppressTransformFallback", "_publishState.ShouldSuppressTransformFallback");
            RequirePublisherCall(cloud, "SetPreparedPublishDemand", "_publishState.SetPreparedDemand");
            RequirePublisherCall(cloud, "TryGetPreparedPublishDemand", "_publishState.TryGetPreparedDemand");
            RequirePublisherCall(cloud, "SetFrame", "_pendingFrameSlot.SetFrame");
            RequirePublisherCall(cloud, "Update", "_pendingFrameSlot.Take");
            RequirePublisherCall(cloud, "Update", "_pendingFrameSlot.ResetReplacementWarning");
            var rotation = cloud.OfType<PropertyDeclarationSyntax>().Single(p => p.Identifier.ValueText == "PackedPointCloudTfRotationRos");
            var q = rotation.DescendantNodes().OfType<VariableDeclaratorSyntax>().Single(v => v.Identifier.ValueText == "q");
            var call = Assert.IsType<InvocationExpressionSyntax>(q.Initializer.Value);
            Assert.True(SyntaxFactory.AreEquivalent(call.Expression,
                SyntaxFactory.ParseExpression("RosTransformMath.RollPitchYawDegreesToQuaternion")));
            Assert.True(SyntaxFactory.AreEquivalent(rotation.DescendantNodes().OfType<ReturnStatementSyntax>().Single(),
                SyntaxFactory.ParseStatement("return new Quaternion(q.X, q.Y, q.Z, q.W);")));
        }

        private static MemberDeclarationSyntax[] ReadPublisherMembers(string publisher)
        {
            var directory = Path.Combine(TestSources.RepoRoot, "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers");
            return Directory.GetFiles(directory, publisher + "*.cs")
                .SelectMany(file => SyntaxFactory.ParseCompilationUnit(File.ReadAllText(file))
                    .DescendantNodes().OfType<ClassDeclarationSyntax>())
                .Where(type => type.Identifier.ValueText == publisher)
                .SelectMany(type => type.Members).ToArray();
        }

        private static void RequirePublisherCall(IEnumerable<MemberDeclarationSyntax> members, string method, string target)
        {
            var expected = SyntaxFactory.ParseExpression(target + "()");
            var calls = members.OfType<MethodDeclarationSyntax>().Where(node => node.Identifier.ValueText == method)
                .SelectMany(node => node.DescendantNodes().OfType<InvocationExpressionSyntax>());
            Assert.Contains(calls, call =>
            {
                var empty = call.WithArgumentList(SyntaxFactory.ArgumentList());
                if (call.Parent is ConditionalAccessExpressionSyntax conditional && conditional.WhenNotNull == call)
                    return SyntaxFactory.AreEquivalent(conditional.WithWhenNotNull(empty), expected);
                return SyntaxFactory.AreEquivalent(empty, expected);
            });
        }
    }
}
