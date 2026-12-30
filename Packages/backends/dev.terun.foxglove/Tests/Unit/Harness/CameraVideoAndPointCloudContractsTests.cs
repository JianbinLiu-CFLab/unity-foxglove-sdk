// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class CameraVideoAndPointCloudContractsTests
    {
        private static readonly string P42CvRepoRoot = P42CvFindRepoRoot();

        [Fact]
        public void MediaFoundationAndH265CameraVideoContractsHold()
        {
            var session = P42CvParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/CameraVideoSidecarSession.cs");
            var factory = P42CvParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/CameraVideoSidecarOptionsFactory.cs");
            var pipeline = P42CvParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraVideoPublishPipeline.cs");
            var outputMode = P42CvParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraOutputMode.cs");
            var editorMain = P42CvParse(
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            var editorSections = P42CvParse(
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.Sections.cs");

            var sessionClass = session.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "CameraVideoSidecarSession");
            Assert.Contains(
                sessionClass.Members.OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Type.ToString() == "ICameraVideoEncoderSidecar"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_sidecar"));

            var ensureStarted = P42CvSingleMethod(sessionClass, "EnsureStarted");
            var mfSection = ensureStarted.DescendantNodes().OfType<SwitchSectionSyntax>()
                .Single(s => s.Labels.Any(l => l.ToString().Contains("CameraOutputMode.H264MediaFoundationExperimental", StringComparison.Ordinal)));
            Assert.Contains(
                mfSection.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "MediaFoundationH264EncoderSidecar");
            Assert.Contains(
                mfSection.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "CameraVideoSidecarOptionsFactory.CreateMediaFoundationH264Options");

            var h265Section = ensureStarted.DescendantNodes().OfType<SwitchSectionSyntax>()
                .Single(s => s.Labels.Any(l => l.ToString().Contains("CameraVideoCodec.H265", StringComparison.Ordinal)));
            Assert.Contains(
                h265Section.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "FfmpegH265EncoderSidecar");
            Assert.Contains(
                h265Section.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "CameraVideoSidecarOptionsFactory.CreateH265Options");

            var resolveFormat = P42CvSingleMethod(sessionClass, "ResolveVideoFormat");
            Assert.Contains(
                resolveFormat.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "CameraCompressedVideoBuilder.H265Format");
            Assert.Contains(
                resolveFormat.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "profile.VideoFormat");

            var factoryClass = factory.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "CameraVideoSidecarOptionsFactory");
            Assert.Equal("MediaFoundationH264EncoderOptions",
                P42CvSingleMethod(factoryClass, "CreateMediaFoundationH264Options").ReturnType.ToString());
            Assert.Equal("FfmpegH265EncoderOptions",
                P42CvSingleMethod(factoryClass, "CreateH265Options").ReturnType.ToString());

            var submitVideoFrame = P42CvSingleMethod(pipeline, "SubmitVideoFrame");
            Assert.Contains(
                submitVideoFrame.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_videoSidecarSession.TrySubmitFrame"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "ownedFrameBytes"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "identity.TimestampNs");

            var forMode = P42CvSingleMethod(outputMode, "ForMode");
            var mfProfileSection = forMode.DescendantNodes().OfType<SwitchSectionSyntax>()
                .Single(s => s.Labels.Any(l => l.ToString().Contains("CameraOutputMode.H264MediaFoundationExperimental", StringComparison.Ordinal)));
            Assert.Contains(
                mfProfileSection.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText == "H.264 (Windows Native, Experimental)");
            var h265ProfileSection = forMode.DescendantNodes().OfType<SwitchSectionSyntax>()
                .Single(s => s.Labels.Any(l => l.ToString().Contains("CameraOutputMode.H265Ffmpeg", StringComparison.Ordinal)));
            Assert.Contains(
                h265ProfileSection.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText == "H.265 / HEVC (FFmpeg)");

            Assert.Contains(
                editorMain.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "BuildCameraOutputModeLabels");
            Assert.Contains(
                editorMain.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "DrawNativeH264Section");

            var drawNative = P42CvSingleMethod(editorSections, "DrawNativeH264Section");
            var nativeLiterals = drawNative.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToList();
            Assert.Contains(nativeLiterals, s => s.Contains("Media Foundation", StringComparison.Ordinal));
            Assert.Contains(nativeLiterals, s => s.Contains("does not use FFmpeg", StringComparison.Ordinal)
                || s.Contains("no external FFmpeg", StringComparison.Ordinal));

            var drawVideo = P42CvSingleMethod(editorSections, "DrawVideoSection");
            Assert.Contains(
                drawVideo.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression)
                    && b.ToString().Contains("CameraOutputMode.H265Ffmpeg", StringComparison.Ordinal));
            var videoLiterals = drawVideo.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToList();
            Assert.Contains(videoLiterals, s => s.Contains("H.265/HEVC playback depends on platform decoder support", StringComparison.Ordinal));
            Assert.Contains(videoLiterals, s => s == "Check FFmpeg");
            Assert.Contains(videoLiterals, s => s == "Reveal Folder");

            var mfLifecycle = P42CvParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.NativeLifecycle.cs");
            var configureEncoder = P42CvSingleMethod(mfLifecycle, "ConfigureEncoder");
            var configureLowLatency = P42CvFirstCall(configureEncoder, "ConfigureLowLatencyEncoderOptions");
            Assert.Single(configureLowLatency.ArgumentList.Arguments);
            Assert.Equal("options", configureLowLatency.ArgumentList.Arguments[0].Expression.ToString());
            var setOutputType = P42CvFirstCall(configureEncoder, "_transform.SetOutputType");
            var setInputType = P42CvFirstCall(configureEncoder, "_transform.SetInputType");
            Assert.True(configureLowLatency.SpanStart < setOutputType.SpanStart);
            Assert.True(setOutputType.SpanStart < setInputType.SpanStart);
        }

        [Fact]
        public void CompressedVideoAndPointCloudPublisherContractsHold()
        {
            var compressed = P42CvParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCompressedVideoCameraPublisher.cs");
            var compressedClass = compressed.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "FoxgloveCompressedVideoCameraPublisher");

            Assert.Equal("\"foxglove.CompressedVideo\"", P42CvSingleProperty(compressedClass, "SchemaName").ExpressionBody?.Expression.ToString());
            Assert.Equal("false", P42CvSingleProperty(compressedClass, "SupportsJsonEncoding").ExpressionBody?.Expression.ToString());
            Assert.Equal("true", P42CvSingleProperty(compressedClass, "SupportsProtobufEncoding").ExpressionBody?.Expression.ToString());

            var maxPendingField = compressedClass.Members.OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .Single(v => v.Identifier.ValueText == "_maxPendingReadbacks");
            Assert.Equal("1", maxPendingField.Initializer?.Value.ToString());

            var awake = P42CvSingleMethod(compressedClass, "Awake");
            Assert.Contains(
                awake.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_topic" && a.Right.ToString() == "\"/unity/camera/video\"");

            var compressedLateUpdate = P42CvSingleMethod(compressedClass, "LateUpdate");
            var drainCall = P42CvFirstCall(compressedLateUpdate, "DrainEncodedAccessUnits");
            var shouldPublishCall = P42CvFirstCall(compressedLateUpdate, "ShouldPublishNow");
            var shouldPrepareCall = P42CvFirstCall(compressedLateUpdate, "ShouldPreparePublishPayload");
            var renderCall = P42CvFirstCall(compressedLateUpdate, "_captureCam.Render");
            var readbackCall = P42CvFirstCall(compressedLateUpdate, "AsyncGPUReadback.Request");
            Assert.True(drainCall.SpanStart < shouldPublishCall.SpanStart);
            Assert.True(shouldPublishCall.SpanStart < shouldPrepareCall.SpanStart);
            Assert.True(shouldPrepareCall.SpanStart < renderCall.SpanStart);
            Assert.True(shouldPrepareCall.SpanStart < readbackCall.SpanStart);

            var drainMethod = P42CvSingleMethod(compressedClass, "DrainEncodedAccessUnits");
            Assert.Contains(
                drainMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "CameraCompressedVideoBuilder.Serialize");
            Assert.Contains(
                drainMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "PublishProto"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "payload"
                    && (i.ArgumentList.Arguments[1].Expression.ToString() == "unixNs"
                        || i.ArgumentList.Arguments[1].Expression.ToString() == "timestampNs"));

            var pc = P42CvParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            var pcClass = pc.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "FoxglovePointCloudPublisher");

            var samplingField = pcClass.Members.OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_samplingMode"));
            Assert.Equal("PointCloudSamplingMode", samplingField.Declaration.Type.ToString());
            Assert.Contains(
                pcClass.Members.OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Type.ToString() == "bool"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_logQosDrops"));

            var pcUpdate = P42CvSingleMethod(pcClass, "Update");
            var pcUpdatePrepare = P42CvFirstCall(pcUpdate, "ShouldPreparePublishPayload");
            var pcUpdateQos = P42CvFirstCall(pcUpdate, "PrepareFrameForQoS");
            var pcUpdateTransform = P42CvFirstCall(pcUpdate, "_transformPointCloudSource.CreateFrameFromTransforms");
            var pcUpdateTake = P42CvFirstCall(pcUpdate, "_pendingFrameSlot.Take");
            Assert.True(pcUpdatePrepare.SpanStart < pcUpdateQos.SpanStart);
            Assert.True(pcUpdatePrepare.SpanStart < pcUpdateTransform.SpanStart);
            Assert.True(pcUpdatePrepare.SpanStart < pcUpdateTake.SpanStart);

            var publishFrame = P42CvSingleMethod(pcClass, "PublishFrame");
            Assert.Contains(
                publishFrame.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression) && b.ToString() == "frame == null");
            Assert.Contains(
                publishFrame.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression) && b.ToString() == "_manager == null");
            var pfPrepare = P42CvFirstCall(publishFrame, "ShouldPreparePublishPayload");
            var pfQos = P42CvFirstCall(publishFrame, "PrepareFrameForQoS");
            var pfPublish = P42CvFirstCall(publishFrame, "PublishPreparedFrame");
            Assert.True(pfPrepare.SpanStart < pfQos.SpanStart);
            Assert.True(pfPrepare.SpanStart < pfPublish.SpanStart);

            var setFrame = P42CvSingleMethod(pcClass, "SetFrame");
            Assert.Contains(
                setFrame.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_pendingFrameSlot.SetFrame"
                    && i.ArgumentList.Arguments.Count >= 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "frame");

            var slot = P42CvParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudPendingFrameSlot.cs");
            var slotSetFrame = P42CvSingleMethod(slot, "SetFrame");
            Assert.Contains(
                slotSetFrame.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression) && b.ToString() == "_frame != null");
            Assert.Contains(
                slotSetFrame.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_frame"
                    && a.Right.ToString() == "frame");
        }

        private static MethodDeclarationSyntax P42CvSingleMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static PropertyDeclarationSyntax P42CvSingleProperty(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Single(p => p.Identifier.ValueText == name);

        private static InvocationExpressionSyntax P42CvFirstCall(SyntaxNode root, string target)
            => root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(i => i.Expression.ToString() == target)
                .OrderBy(i => i.SpanStart)
                .First();

        private static SyntaxNode P42CvParse(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(P42CvRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)))).GetRoot();

        private static string P42CvFindRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }

            throw new DirectoryNotFoundException("Repository root not found.");
        }
    }
}
