// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Roslyn AST contracts for camera publisher output mode, zero-closure video submit, JPEG queue cleanup, diagnostics, and editor reset ordering.

using System;
using Unity.FoxgloveSDK.UnitTests.Harness;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class CameraPublisherContractsTests
    {
        private const string CameraJpegPublisherPath = "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Jpeg.cs";
        private const string CameraPublisherPath = "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs";
        private const string CameraVideoPublisherPath = "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Video.cs";
        private const string CameraVideoPipelinePath = "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraVideoPublishPipeline.cs";

        [Fact]
        public void CameraPublisherAndVideoSubmitContractsHold()
        {
            var jpegRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(CameraJpegPublisherPath);
            foreach (var root in jpegRoots)
            {
                Assert.Empty(root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken)
                                && string.Equals(t.ValueText, "EnsureJpegQueues", StringComparison.Ordinal)));
            }

            var camRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(CameraPublisherPath);
            var resolvedProps = camRoots
                .SelectMany(r => r.DescendantNodes().OfType<PropertyDeclarationSyntax>())
                .Where(p => string.Equals(p.Identifier.ValueText, "ResolvedOutputMode", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(resolvedProps);
            RoslynNegativeContractAssert.AssertNoInvocation(resolvedProps, "LogWarning", IsDebugReceiver);

            var videoPipelineRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(CameraVideoPipelinePath);
            var submitPipelineMethods = videoPipelineRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "SubmitVideoFrame", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(submitPipelineMethods);
            foreach (var method in submitPipelineMethods)
            {
                Assert.Empty(method.DescendantNodes()
                    .OfType<GenericNameSyntax>()
                    .Where(g => string.Equals(g.Identifier.ValueText, "Func", StringComparison.Ordinal)
                                && g.TypeArgumentList.Arguments.Count == 1
                                && g.TypeArgumentList.Arguments[0] is ArrayTypeSyntax arr
                                && arr.ElementType is PredefinedTypeSyntax pt
                                && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)));
            }

            var camVideoRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(CameraVideoPublisherPath);
            var submitVideoMethods = camVideoRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "SubmitVideoFrame", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(submitVideoMethods);
            foreach (var method in submitVideoMethods)
            {
                Assert.Empty(method.DescendantNodes()
                    .OfType<LambdaExpressionSyntax>()
                    .Where(l => l.DescendantNodes().OfType<InvocationExpressionSyntax>()
                        .Any(c => c.Expression is MemberAccessExpressionSyntax ma
                                  && string.Equals(ma.Name.Identifier.ValueText, "ToArray", StringComparison.Ordinal))));
            }

            RoslynNegativeContractAssert.AssertNoInvocation(camVideoRoots, "CopyTo",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "_data", StringComparison.Ordinal)
                        && call.ArgumentList.Arguments.Count == 1
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "destination", StringComparison.Ordinal));
        }

        [Fact]
        public void CameraHealthDiagnosticsSidecarAndModeResetContractsHold()
        {
            var diagRoot = Parse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Diagnostics.cs");
            Assert.NotNull(SingleMethod(diagRoot, "AllowCameraCaptureBySourceRate"));
            Assert.True(diagRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Name.Identifier.ValueText == "RecordRateSkip"
                    && inv.ArgumentList.Arguments.Count == 0));

            var camRoot = Parse(CameraPublisherPath);
            var warnField = camRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_cameraHealthLimitWarningIssued"));
            Assert.True(warnField.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.DoesNotContain(warnField.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword) || m.IsKind(SyntaxKind.ReadOnlyKeyword) || m.IsKind(SyntaxKind.ConstKeyword));
            Assert.Equal("bool", warnField.Declaration.Type.ToString());

            var warnMethod = SingleMethod(diagRoot, "WarnIfCameraHealthLimitsInvalid");
            Assert.True(warnMethod.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "Debug.LogWarning"
                && inv.ArgumentList.Arguments.Any(arg =>
                    arg.Expression is LiteralExpressionSyntax lit
                    && lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && lit.Token.ValueText.Contains("Camera health queue limits must be positive", StringComparison.Ordinal))));

            var ifaceRoot = Parse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/ICameraVideoEncoderSidecar.cs");
            var props = ifaceRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Select(p => p.Identifier.ValueText)
                .ToArray();
            Assert.Contains("OutputQueueDepth", props);
            Assert.Contains("MaxOutputQueue", props);

            var editorRoot = Parse("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            var applyBlocks = editorRoot.DescendantNodes().OfType<BlockSyntax>()
                .Where(b => b.Statements.Count >= 3)
                .ToArray();
            Assert.True(applyBlocks.Any(b =>
            {
                for (var i = 0; i <= b.Statements.Count - 3; i++)
                {
                    if (b.Statements[i].ToString() == "ApplyTopicForModeChange(_topic, oldMode, newMode);"
                        && b.Statements[i + 1].ToString() == "ResetFfmpegCheck();"
                        && b.Statements[i + 2].ToString() == "ResetOpenH264Check();")
                        return true;
                }
                return false;
            }));
        }

        private static bool IsDebugReceiver(InvocationExpressionSyntax call)
        {
            if (call.Expression is not MemberAccessExpressionSyntax ma)
                return false;
            var receiver = ma.Expression.ToString();
            return string.Equals(receiver, "Debug", StringComparison.Ordinal)
                   || string.Equals(receiver, "UnityEngine.Debug", StringComparison.Ordinal);
        }

        private static MethodDeclarationSyntax SingleMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static SyntaxNode Parse(string relativePath)
        {
            var full = Path.Combine(TestRepoRootLocator.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            return CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetRoot();
        }

        private static readonly string PublishersDir =
            Path.Combine("Packages", "backends", "dev.terun.foxglove", "Runtime", "Schemas", "Proto", "Publishers");

        [Fact]
        public void CameraPublisherOutputModeAndVideoFieldContracts()
        {
            var roots = ParseCameraPublisherPartials();
            var fields = roots.SelectMany(root => root.DescendantNodes().OfType<FieldDeclarationSyntax>()).ToArray();
            var declarators = fields.SelectMany(field => field.Declaration.Variables).ToArray();
            var fieldNames = new HashSet<string>(declarators.Select(v => v.Identifier.ValueText), StringComparer.Ordinal);

            var outputModeField = Assert.Single(declarators, v => v.Identifier.ValueText == "_outputMode");
            Assert.NotNull(outputModeField.Initializer);
            Assert.True(SyntaxFactory.AreEquivalent(
                outputModeField.Initializer.Value,
                SyntaxFactory.ParseExpression("CameraOutputMode.Jpeg")));

            var ffmpegPathField = Assert.Single(declarators, v => v.Identifier.ValueText == "_ffmpegPath");
            Assert.NotNull(ffmpegPathField.Initializer);
            Assert.True(SyntaxFactory.AreEquivalent(
                ffmpegPathField.Initializer.Value,
                SyntaxFactory.ParseExpression("\"\"")));

            Assert.Contains("_videoBitrateKbps", fieldNames);
            Assert.Contains("_videoKeyframeInterval", fieldNames);
            Assert.Contains("_videoMaxOutputQueue", fieldNames);
            Assert.Contains("_openH264HelperPath", fieldNames);
            Assert.Contains("_openH264DllPath", fieldNames);
            Assert.Contains("_openH264MaxInputQueue", fieldNames);
            Assert.DoesNotContain("_h264BitrateKbps", fieldNames);
            Assert.DoesNotContain("_h264MaxOutputQueue", fieldNames);

            var properties = roots.SelectMany(root => root.DescendantNodes().OfType<PropertyDeclarationSyntax>())
                .Select(p => p.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("SchemaName", properties);
            Assert.Contains("SupportsJsonEncoding", properties);
            Assert.Contains("SupportsProtobufEncoding", properties);

            var invocations = roots.SelectMany(root => root.DescendantNodes().OfType<InvocationExpressionSyntax>()).ToArray();
            Assert.Contains(invocations, call =>
                SyntaxFactory.AreEquivalent(call.Expression, SyntaxFactory.ParseExpression("CameraVideoOutputProfile.ForMode")));
            Assert.Contains(invocations, call =>
                SyntaxFactory.AreEquivalent(call.Expression, SyntaxFactory.ParseExpression("CameraCompressedVideoBuilder.Serialize")));
            Assert.Contains(invocations, call =>
                call.Expression is SimpleNameSyntax name && (name.Identifier.ValueText is "StopVideoSidecar" or "StopSidecar")
                || call.Expression is MemberAccessExpressionSyntax ma && (ma.Name.Identifier.ValueText is "StopVideoSidecar" or "StopSidecar"));
            Assert.Contains(invocations, call =>
                SyntaxFactory.AreEquivalent(call.Expression, SyntaxFactory.ParseExpression("_videoPublishPipeline.SubmitVideoFrame")));

            Assert.Contains(fields, field =>
                field.Declaration.Type.ToString() == "CameraVideoPublishPipeline");

            var pipelineRoot = ParseCameraSourceFile(Path.Combine(PublishersDir, "CameraVideoPublishPipeline.cs"));
            Assert.Contains(pipelineRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), call =>
                SyntaxFactory.AreEquivalent(call.Expression, SyntaxFactory.ParseExpression("Rgb24ToI420Converter.TryConvertRgb24ToI420")));
        }

        [Fact]
        public void CameraPublisherDemandPreflightAndVideoFailureOrderContracts()
        {
            var mainRoot = ParseCameraSourceFile(Path.Combine(PublishersDir, "FoxgloveCameraPublisher.cs"));
            var lateUpdate = Assert.Single(mainRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "LateUpdate");

            var shouldPublish = FindFirstCameraInvocation(lateUpdate, "ShouldPublishNow");
            var shouldPrepare = FindFirstCameraInvocation(lateUpdate, "ShouldPreparePublishPayload");
            var ensureSidecar = FindFirstCameraInvocation(lateUpdate, "EnsureVideoSidecarStarted");
            var render = FindFirstCameraInvocation(lateUpdate, "Render");
            var readback = FindFirstCameraInvocation(lateUpdate, "Request");

            Assert.True(shouldPublish.SpanStart < shouldPrepare.SpanStart,
                "Demand preflight must happen after cadence check.");
            Assert.True(shouldPrepare.SpanStart < ensureSidecar.SpanStart,
                "Demand preflight must happen before sidecar startup.");
            Assert.True(shouldPrepare.SpanStart < render.SpanStart,
                "Demand preflight must happen before camera render.");
            Assert.True(shouldPrepare.SpanStart < readback.SpanStart,
                "Demand preflight must happen before AsyncGPUReadback.Request.");

            var videoRoot = ParseCameraSourceFile(Path.Combine(PublishersDir, "FoxgloveCameraPublisher.Video.cs"));
            var ensureMethod = Assert.Single(videoRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "EnsureVideoSidecarStarted");
            Assert.DoesNotContain(ensureMethod.DescendantTokens(),
                token => token.ValueText is "EncodeToJPG" or "CameraCompressedImageBuilder");

            var submitMethod = Assert.Single(videoRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "SubmitVideoFrame");
            var pipelineSubmit = Assert.Single(submitMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => SyntaxFactory.AreEquivalent(call.Expression, SyntaxFactory.ParseExpression("_videoPublishPipeline.SubmitVideoFrame")));
            var drainCall = FindFirstCameraInvocation(submitMethod, "DrainEncodedAccessUnits");
            Assert.True(pipelineSubmit.SpanStart < drainCall.SpanStart,
                "SubmitVideoFrame must drain encoded access units after submitting to the video pipeline.");

            var publishVideo = Assert.Single(videoRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "PublishVideoAccessUnit");
            Assert.Contains(publishVideo.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => call.Expression is SimpleNameSyntax name && name.Identifier.ValueText == "ResolveFrameId");
            Assert.DoesNotContain(publishVideo.DescendantNodes().OfType<ArgumentSyntax>(),
                arg => arg.Expression is IdentifierNameSyntax id && id.Identifier.ValueText == "_frameId");
        }

        [Fact]
        public void CameraPublisherNeutralSensorClockAndRawImageContracts()
        {
            var roots = ParseCameraPublisherPartials();
            var allFields = roots.SelectMany(r => r.DescendantNodes().OfType<FieldDeclarationSyntax>())
                .SelectMany(f => f.Declaration.Variables)
                .Select(v => v.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            var allEvents = roots.SelectMany(r => r.DescendantNodes().OfType<EventFieldDeclarationSyntax>())
                .SelectMany(e => e.Declaration.Variables)
                .ToArray();
            var allMethods = roots.SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>()).ToArray();
            var allProps = roots.SelectMany(r => r.DescendantNodes().OfType<PropertyDeclarationSyntax>()).ToArray();

            Assert.Contains("_sensorUnitProfile", allFields);
            Assert.Contains("_useSharedSensorClock", allFields);
            Assert.Contains("_sensorCameraRawImageTopic", allFields);
            Assert.DoesNotContain("_publishStandardRos2", allFields);
            Assert.DoesNotContain("_publishStandardRos2RawImage", allFields);

            Assert.Contains(allEvents, e => e.Identifier.ValueText == "SensorCompressedImageReady");
            var rawEvent = Assert.Single(allEvents, e => e.Identifier.ValueText == "SensorRawImageReady");
            var rawEventDecl = (EventFieldDeclarationSyntax)rawEvent.Parent.Parent;
            Assert.True(SyntaxFactory.AreEquivalent(
                rawEventDecl.Declaration.Type,
                SyntaxFactory.ParseTypeName("Action<SensorRawImageFrame>")));

            var rawTopicProp = Assert.Single(allProps, p => p.Identifier.ValueText == "SensorCameraRawImageTopic");
            Assert.NotNull(rawTopicProp.ExpressionBody);
            Assert.True(SyntaxFactory.AreEquivalent(
                rawTopicProp.ExpressionBody.Expression,
                SyntaxFactory.ParseExpression("ResolveSensorCameraRawImageTopic()")));

            var hasRawDemand = Assert.Single(allMethods, m => m.Identifier.ValueText == "HasSensorRawImageDemand");
            Assert.Contains(hasRawDemand.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                bin => SyntaxFactory.AreEquivalent(bin, SyntaxFactory.ParseExpression("SensorRawImageReady != null")));
            Assert.Contains(allMethods, m => m.Identifier.ValueText == "ResolveSensorCameraRawImageTopic");
            Assert.Contains(allMethods, m => m.Identifier.ValueText == "PublishRawFrame");
            Assert.Contains(allMethods, m => m.Identifier.ValueText == "ResolveCameraCaptureUnixNs");
            Assert.Contains(allMethods, m => m.Identifier.ValueText == "ResolveFrameId");

            var allInvocations = roots.SelectMany(r => r.DescendantNodes().OfType<InvocationExpressionSyntax>()).ToArray();
            Assert.Contains(allInvocations, call =>
                SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("_manager.GetSharedSensorClockUnixTime(Time.fixedTimeAsDouble)")));
            Assert.Contains(allInvocations, call =>
                call.Expression is SimpleNameSyntax name && name.Identifier.ValueText == "LogRawBandwidthWarningIfNeeded");
            Assert.Contains(roots.SelectMany(r => r.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()),
                ctor => ctor.Type.ToString() == "SensorCompressedImageFrame");

            var mainRoot = ParseCameraSourceFile(Path.Combine(PublishersDir, "FoxgloveCameraPublisher.cs"));
            var publishJpegFlag = Assert.Single(mainRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "publishJpegFrame");
            Assert.NotNull(publishJpegFlag.Initializer);
            Assert.True(SyntaxFactory.AreEquivalent(
                publishJpegFlag.Initializer.Value,
                SyntaxFactory.ParseExpression("publishWebSocket || publishProvider || publishNativeFrame")));
            var rawOnlyBranch = Assert.Single(mainRoot.DescendantNodes().OfType<IfStatementSyntax>(),
                branch => SyntaxFactory.AreEquivalent(branch.Condition, SyntaxFactory.ParseExpression("!publishJpegFrame")));
            Assert.Contains(rawOnlyBranch.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("PublishRawFrame(frameBytes, identity, takeOwnership: true)")));

            var forbiddenRosFragments = new[] { "Ros2Cdr", "sensor_msgs", "tf2_msgs" };
            var coreCameraRoots = roots
                .Concat(new[]
                {
                    ParseCameraSourceFile(Path.Combine(PublishersDir, "CameraSensorProfileResolver.cs")),
                    ParseCameraSourceFile(Path.Combine(PublishersDir, "FoxgloveCameraInfoPublisher.cs")),
                });
            foreach (var root in coreCameraRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantTokens().Where(token =>
                        token.IsKind(SyntaxKind.IdentifierToken)
                        || token.IsKind(SyntaxKind.StringLiteralToken)
                        || token.IsKind(SyntaxKind.InterpolatedStringTextToken)
                        || token.IsKind(SyntaxKind.SingleLineRawStringLiteralToken)
                        || token.IsKind(SyntaxKind.MultiLineRawStringLiteralToken)),
                    token => forbiddenRosFragments.Any(fragment =>
                        token.ValueText.IndexOf(fragment, StringComparison.Ordinal) >= 0));
            }
        }

        private static SyntaxNode[] ParseCameraPublisherPartials()
        {
            var dir = Path.Combine(TestSources.RepoRoot, PublishersDir);
            var files = Directory.GetFiles(dir, "FoxgloveCameraPublisher*.cs", SearchOption.TopDirectoryOnly)
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToArray();
            Assert.NotEmpty(files);
            return files.Select(path => ParseAbsoluteCameraFile(path)).ToArray();
        }

        private static SyntaxNode ParseCameraSourceFile(string relativePath)
            => ParseAbsoluteCameraFile(Path.Combine(TestSources.RepoRoot, relativePath));

        private static SyntaxNode ParseAbsoluteCameraFile(string absolutePath)
        {
            Assert.True(File.Exists(absolutePath), "Missing source file: " + absolutePath);
            var options = CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN");
            return CSharpSyntaxTree.ParseText(File.ReadAllText(absolutePath), options, absolutePath).GetRoot();
        }

        private static InvocationExpressionSyntax FindFirstCameraInvocation(MethodDeclarationSyntax method, string invocationName)
        {
            var matches = method.DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .Where(call =>
                    call.Expression is SimpleNameSyntax simple && simple.Identifier.ValueText == invocationName
                    || call.Expression is MemberAccessExpressionSyntax ma && ma.Name.Identifier.ValueText == invocationName)
                .OrderBy(call => call.SpanStart)
                .ToArray();
            Assert.NotEmpty(matches);
            return matches[0];
        }
}
}
