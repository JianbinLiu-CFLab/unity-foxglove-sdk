// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    public sealed class NeutralProviderWiringTests
    {
        [Fact]
        public void StandardPublishersBuildAndForwardValuesInProviderDemandBranch()
        {
            foreach (var (publisher, builder) in new[]
            {
                ("FoxgloveTransformPublisher", "CreateProtobufTransform"),
                ("FoxgloveSceneCubePublisher", "CreateProtobufSceneUpdate"),
                ("FoxgloveCameraCalibrationPublisher", "CameraCalibrationMessageBuilder.CreateProtobuf"),
                ("FoxgloveLaserScanPublisher", "LaserScanMessageBuilder.CreateProtobuf")
            })
            {
                var nodes = ProviderSyntaxNodes(publisher);
                var call = NeutralProviderInvocation(nodes, "providerMessage, SchemaName, unixNs");
                var branch = call.Ancestors().OfType<IfStatementSyntax>().First();
                Assert.True(SyntaxFactory.AreEquivalent(branch.Condition, SyntaxFactory.ParseExpression("publishProvider"))
                    && branch.Statement.Span.Contains(call.Span), publisher);
                var init = branch.Statement.DescendantNodes().OfType<AssignmentExpressionSyntax>().Single(a =>
                    a.IsKind(SyntaxKind.CoalesceAssignmentExpression) && a.Left is IdentifierNameSyntax id
                    && id.Identifier.ValueText == "providerMessage");
                Assert.True(init.Span.End < call.SpanStart && init.Right is InvocationExpressionSyntax make &&
                    SyntaxFactory.AreEquivalent(make.Expression, SyntaxFactory.ParseExpression(builder)), publisher);
            }
        }

        [Fact]
        public void CameraPublishesJpegProviderFramesFromBothCompletionPaths()
        {
            var camera = ProviderSyntaxNodes("FoxgloveCameraPublisher");
            Assert.Contains(camera.OfType<MemberAccessExpressionSyntax>(), node =>
                SyntaxFactory.AreEquivalent(node, SyntaxFactory.ParseExpression("CameraOutputMode.Jpeg")));
            Assert.Contains(camera.OfType<ObjectCreationExpressionSyntax>(), node =>
                node.Type is IdentifierNameSyntax type && type.Identifier.ValueText == "SensorCompressedImageFrame");
            foreach (var (args, condition) in new[]
            {
                ("protobufMessage, Foxglove.CompressedImage.Descriptor.FullName, identity.TimestampNs", "publishProvider"),
                ("result.ProtobufMessage, Foxglove.CompressedImage.Descriptor.FullName, captureUnixNs", "result.Request.PublishProvider")
            })
            {
                var delivery = NeutralProviderInvocation(camera, args);
                Assert.Contains(delivery.Ancestors().OfType<IfStatementSyntax>(), branch =>
                    branch.Statement.Span.Contains(delivery.Span) &&
                    SyntaxFactory.AreEquivalent(branch.Condition, SyntaxFactory.ParseExpression(condition)));
            }
        }

        [Fact]
        public void PointCloudProviderKeepsPackingSeparateFromBridgeSerialization()
        {
            var cloud = ProviderSyntaxNodes("FoxglovePointCloudPublisher", "PointCloudOutputMode");
            NeutralProviderInvocation(cloud, "protobufMessage, Foxglove.PointCloud.Descriptor.FullName, unixNs");
            NeutralProviderInvocation(cloud, "nativeFrame, typeof(PackedPointCloudFrame).FullName, unixNs");
            NeutralProviderInvocation(cloud, "primary, typeof(PackedPointCloudFrame).FullName, primary.UnixNs");
            NeutralProviderInvocation(cloud, "result.ProtobufMessage, Foxglove.CompressedPointCloud.Descriptor.FullName, result.Request.UnixNs");
            foreach (var encoder in new[] { "PointCloudWorkerEncoders.EncodeDracoRequest", "PointCloudWorkerEncoders.EncodePackedPointCloudRequest" })
                Assert.Contains(cloud.OfType<ArgumentSyntax>(), arg =>
                    SyntaxFactory.AreEquivalent(arg.Expression, SyntaxFactory.ParseExpression(encoder)));

            var worker = ProviderSyntaxNodes("PointCloudWorkerEncoders");
            foreach (var target in new[] { "CompressedPointCloudMessageBuilder.CreateProtobuf", "DracoPointCloudNativeEncoder.TryEncode" })
                Assert.Contains(worker.OfType<InvocationExpressionSyntax>(), call =>
                    SyntaxFactory.AreEquivalent(call.Expression, SyntaxFactory.ParseExpression(target)));
            var sample = SyntaxFactory.ParseExpression("new byte[] { 1, 2, 3, 4 }");
            Assert.DoesNotContain(cloud.Concat(worker).OfType<ArrayCreationExpressionSyntax>(),
                array => SyntaxFactory.AreEquivalent(array, sample));
            var legacy = ProviderSyntaxNodes("FoxgloveCompressedPointCloudPublisher");
            Assert.DoesNotContain(legacy.OfType<SimpleNameSyntax>(), n => n.Identifier.ValueText == "PublishOrdinaryTransport");
        }

        [Theory]
        [InlineData("FoxgloveTransformPublisher")]
        [InlineData("FoxgloveSceneCubePublisher")]
        [InlineData("FoxgloveCameraPublisher")]
        [InlineData("FoxgloveCameraCalibrationPublisher")]
        [InlineData("FoxgloveLaserScanPublisher")]
        [InlineData("FoxglovePointCloudPublisher")]
        public void AllProductPublishersUseNeutralPrepareGateAndOrdinaryTransportFanout(string publisher)
        {
            var nodes = ProviderSyntaxNodes(publisher);
            var invocations = nodes.OfType<InvocationExpressionSyntax>()
                .Select(call => call.Expression switch
                {
                    IdentifierNameSyntax id => id.Identifier.ValueText,
                    MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
                    _ => string.Empty
                })
                .ToArray();
            Assert.Contains(invocations, name =>
                name is "ShouldPrepareAnyPublishPayload" or "ShouldPrepareOrdinaryTransportPayload");
            Assert.Contains(invocations, name => name == "PublishOrdinaryTransport");
        }

        private static InvocationExpressionSyntax NeutralProviderInvocation(SyntaxNode[] nodes, string arguments)
        {
            var expected = SyntaxFactory.ParseExpression("PublishOrdinaryTransport(" + arguments + ")");
            return Assert.Single(nodes.OfType<InvocationExpressionSyntax>(), call => SyntaxFactory.AreEquivalent(call, expected));
        }

        private static SyntaxNode[] ProviderSyntaxNodes(params string[] names)
        {
            var dir = Path.Combine(TestSources.RepoRoot, "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers");
            var nodes = names.SelectMany(name =>
            {
                var members = Directory.GetFiles(dir, name + "*.cs")
                    .SelectMany(file => SyntaxFactory.ParseCompilationUnit(File.ReadAllText(file)).DescendantNodes())
                    .OfType<BaseTypeDeclarationSyntax>().Where(type => type.Identifier.ValueText == name).ToArray();
                Assert.NotEmpty(members);
                return members.SelectMany(member => member.DescendantNodes());
            }).ToArray();
            Assert.DoesNotContain(nodes.OfType<SimpleNameSyntax>(), n =>
                n.Identifier.ValueText.StartsWith("Ros2Cdr", StringComparison.Ordinal) || n.Identifier.ValueText == "PublishRos2");
            return nodes;
        }
    }
}
