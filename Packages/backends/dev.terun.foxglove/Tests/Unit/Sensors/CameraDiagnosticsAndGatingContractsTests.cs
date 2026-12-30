// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Roslyn AST contracts for camera slow-stage diagnostics, frame-stall snapshots, health gates, and inspector controls.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    /// <summary>
    /// Verifies structural contracts for camera diagnostics gating, frame-stall snapshot wiring,
    /// source capture rate limiting, and pipeline/main-loop health gates.
    /// </summary>
    [Trait("Phase", "169B")]
    [Trait("Domain", "Sensors")]
    public sealed class CameraDiagnosticsAndGatingContractsTests
    {
        /// <summary>
        /// Verifies slow-stage and video diagnostics stay gated, threshold-bounded, and emit
        /// without stack traces.
        /// </summary>
        [Fact]
        public void SlowStageAndVideoDiagnosticsContractsHold()
        {
            var publisher = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs");
            VerifySerializedField(publisher, "_cameraSlowStageThresholdMs", "float", "Min(1f)", "50f");

            var publisherDiagnostics = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Diagnostics.cs");
            var emitSlow = FindMethod(publisherDiagnostics, "EmitCameraSlowStageIfNeeded");
            Assert.Contains(emitSlow.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "_cameraSlowStageThresholdMs");
            Assert.Contains(emitSlow.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "LogOption.NoStacktrace");

            var cameraDiagnostics = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraPublishDiagnostics.cs");
            var tryBuild = FindMethod(cameraDiagnostics, "TryBuildCameraSlowStageMessage");
            FindMethod(cameraDiagnostics, "RecordReadbackScheduled");
            FindMethod(cameraDiagnostics, "RecordCompletedJpegDrain");
            var guardIf = tryBuild.DescendantNodes().OfType<IfStatementSyntax>()
                .First(i => SyntaxFactory.AreEquivalent(i.Condition, SyntaxFactory.ParseExpression("!enabled")));
            var slowLog = tryBuild.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .First(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText.Contains("[Foxglove][CameraSlow]", StringComparison.Ordinal));
            Assert.True(guardIf.SpanStart < slowLog.SpanStart);

            var video = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Video.cs");
            var emitVideo = FindMethod(video, "EmitVideoDiagnosticsIfNeeded");
            Assert.Contains(emitVideo.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_diagnostics.LogVideoIfNeeded");
            Assert.Contains(emitVideo.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "LogOption.NoStacktrace");
        }

        /// <summary>
        /// Verifies frame-stall logs read CameraTimingDiagnostics snapshots and camera health
        /// skips stay tracked separately from hard-budget skips.
        /// </summary>
        [Fact]
        public void FrameStallAndHealthSkipDiagnosticsContractsHold()
        {
            var managerDiagnostics = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Diagnostics.cs");
            Assert.Contains(managerDiagnostics.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "CameraTimingDiagnostics.LastSnapshotOrDefault");
            var managerLiterals = GatherStringText(managerDiagnostics);
            foreach (var label in new[]
            {
                "cameraSnapshotAgeMs=",
                "cameraRenderMs=",
                "cameraPendingReadbacksBefore=",
                "cameraPendingReadbacksAfter=",
                "cameraEncodeQueue=",
                "cameraCompletedQueue=",
            })
            {
                Assert.Contains(managerLiterals, s => s.Contains(label, StringComparison.Ordinal));
            }

            var diagnostics = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraPublishDiagnostics.cs");
            Assert.Contains(diagnostics.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "CameraTimingDiagnostics.Publish");
            Assert.Contains(diagnostics.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "CameraTimingDiagnostics.Reset");
            VerifyInstanceField(diagnostics, "_readbackBudgetSkipCount", "int", SyntaxKind.PrivateKeyword);
            VerifyInstanceField(diagnostics, "_healthReadbackSkipCount", "int", SyntaxKind.PrivateKeyword);
            var diagLiterals = GatherStringText(diagnostics);
            foreach (var label in new[] { "healthSkips(readback=", "renderPressureSkip=", "videoOutputSkip=" })
            {
                Assert.Contains(diagLiterals, s => s.Contains(label, StringComparison.Ordinal));
            }
        }

        /// <summary>
        /// Verifies the camera source capture rate gate runs before Camera.Render and inspector
        /// controls expose slow-stage and max-rate thresholds in order.
        /// </summary>
        [Fact]
        public void CameraSourceRateAndEditorDiagnosticsContractsHold()
        {
            var publisher = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs");
            var defaultConst = VerifyConstField(publisher, "DefaultMaxCaptureRateHz", "float", "10f");
            Assert.NotNull(defaultConst);
            VerifySerializedField(publisher, "_maxCaptureRateHz", "float", "Min(0f)", "DefaultMaxCaptureRateHz");

            var lateUpdate = FindMethod(publisher, "LateUpdate");
            var rateGateCall = FindCall(lateUpdate, "AllowCameraCaptureBySourceRate", "renderUnixNs");
            var renderCall = FindCall(lateUpdate, "_captureResources.CaptureCamera.Render");
            Assert.True(rateGateCall.SpanStart < renderCall.SpanStart);

            var publisherDiagnostics = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Diagnostics.cs");
            var allowRate = FindMethod(publisherDiagnostics, "AllowCameraCaptureBySourceRate");
            Assert.Contains(allowRate.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "CameraCaptureRateGate.ShouldCapture");

            var cameraDiagnostics = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraPublishDiagnostics.cs");
            FindMethod(cameraDiagnostics, "RecordRateSkip");
            Assert.Contains(GatherStringText(cameraDiagnostics), s => s.Contains("rateSkip=", StringComparison.Ordinal));

            var editor = ParseTree("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            VerifyInstanceField(editor, "_cameraSlowStageThresholdMs", "SerializedProperty", SyntaxKind.PrivateKeyword);
            VerifyInstanceField(editor, "_maxCaptureRateHz", "SerializedProperty", SyntaxKind.PrivateKeyword);
            Assert.Contains(editor.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_cameraSlowStageThresholdMs"
                    && SyntaxFactory.AreEquivalent(a.Right, SyntaxFactory.ParseExpression("serializedObject.FindProperty(\"_cameraSlowStageThresholdMs\")")));
            Assert.Contains(GatherStringText(editor), s => s == "Max Capture Rate Hz");

            var sections = ParseTree("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.Sections.cs");
            var drawJpeg = FindMethod(sections, "DrawJpegSection");
            var logToggle = drawJpeg.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .First(l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == "Log Camera Diagnostics");
            var slowLabel = drawJpeg.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .First(l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == "Slow Stage Threshold Ms");
            Assert.True(logToggle.SpanStart < slowLabel.SpanStart);
        }

        /// <summary>
        /// Verifies pipeline and main-loop health gates run before Camera.Render, record skips,
        /// and expose their inspector controls.
        /// </summary>
        [Fact]
        public void CameraPipelineAndMainLoopHealthGateContractsHold()
        {
            var publisher = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs");
            VerifySerializedField(publisher, "_requireIdleJpegPipeline", "bool", null, "true");
            VerifySerializedField(publisher, "_pipelineCooldownThresholdMs", "float", "Min(0f)", "50f");
            VerifySerializedField(publisher, "_pipelineCooldownMs", "float", "Min(0f)", "1000f");
            VerifySerializedField(publisher, "_mainLoopCaptureCooldownThresholdMs", "float", "Min(0f)", "100f");
            VerifySerializedField(publisher, "_mainLoopStableFramesBeforeCapture", "int", "Min(0)", "2");

            var lateUpdate = FindMethod(publisher, "LateUpdate");
            var pipelineCall = FindCall(lateUpdate, "AllowJpegCaptureByPipelineHealth");
            var mainLoopCall = FindCall(lateUpdate, "AllowJpegCaptureByMainLoopHealth");
            var renderCall = FindCall(lateUpdate, "_captureResources.CaptureCamera.Render");
            Assert.True(pipelineCall.SpanStart < renderCall.SpanStart);
            Assert.True(mainLoopCall.SpanStart < renderCall.SpanStart);
            FindCall(lateUpdate, "RecordPipelineCooldownIfNeeded", "renderMs");

            var jpeg = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Jpeg.cs");
            var pipelineMethod = FindMethod(jpeg, "AllowJpegCaptureByPipelineHealth");
            Assert.Contains(pipelineMethod.DescendantNodes().OfType<ArgumentSyntax>(),
                a => a.NameColon?.Name.Identifier.ValueText == "requireIdlePipeline"
                    && a.Expression.ToString() == "_requireIdleJpegPipeline");
            Assert.Contains(pipelineMethod.DescendantNodes().OfType<ArgumentSyntax>(),
                a => a.NameColon?.Name.Identifier.ValueText == "pipelineCooldownActive"
                    && SyntaxFactory.AreEquivalent(a.Expression, SyntaxFactory.ParseExpression("PipelineCooldownActive()")));

            var mainLoopMethod = FindMethod(jpeg, "AllowJpegCaptureByMainLoopHealth");
            Assert.Contains(mainLoopMethod.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "Time.unscaledDeltaTime");
            Assert.Contains(mainLoopMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "CameraFrameHealthGatePolicy.ShouldCapture");

            var diagnostics = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraPublishDiagnostics.cs");
            FindMethod(diagnostics, "RecordPipelineCooldownSkip");
            FindMethod(diagnostics, "RecordMainLoopCooldownSkip");
            var diagLiterals = GatherStringText(diagnostics);
            Assert.Contains(diagLiterals, s => s.Contains("cooldownSkip=", StringComparison.Ordinal));
            Assert.Contains(diagLiterals, s => s.Contains("mainLoopSkip=", StringComparison.Ordinal));

            var sections = ParseTree("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.Sections.cs");
            var sectionLiterals = GatherStringText(sections);
            foreach (var label in new[]
            {
                "Require Idle JPEG Pipeline",
                "Pipeline Cooldown Threshold Ms",
                "Pipeline Cooldown Ms",
                "Main Loop Cooldown Threshold Ms",
                "Main Loop Stable Frames",
            })
            {
                Assert.Contains(sectionLiterals, s => s == label);
            }
        }

        private static VariableDeclaratorSyntax VerifyConstField(
            SyntaxNode root,
            string fieldName,
            string expectedType,
            string expectedInitializer)
        {
            var declarator = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == fieldName);
            var decl = Assert.IsType<FieldDeclarationSyntax>(declarator.Parent.Parent);
            Assert.Equal(expectedType, decl.Declaration.Type.ToString());
            Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.ConstKeyword));
            Assert.NotNull(declarator.Initializer);
            Assert.True(SyntaxFactory.AreEquivalent(
                declarator.Initializer.Value,
                SyntaxFactory.ParseExpression(expectedInitializer)));
            return declarator;
        }

        private static VariableDeclaratorSyntax VerifyInstanceField(
            SyntaxNode root,
            string fieldName,
            string expectedType,
            params SyntaxKind[] requiredModifiers)
        {
            var declarator = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == fieldName);
            var decl = Assert.IsType<FieldDeclarationSyntax>(declarator.Parent.Parent);
            Assert.Equal(expectedType, decl.Declaration.Type.ToString());
            Assert.DoesNotContain(decl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.DoesNotContain(decl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.DoesNotContain(decl.Modifiers, m => m.IsKind(SyntaxKind.ConstKeyword));
            foreach (var modifier in requiredModifiers)
                Assert.Contains(decl.Modifiers, m => m.IsKind(modifier));
            return declarator;
        }

        private static void VerifySerializedField(
            SyntaxNode root,
            string fieldName,
            string expectedType,
            string requiredExtraAttribute,
            string expectedInitializer)
        {
            var declarator = VerifyInstanceField(root, fieldName, expectedType, SyntaxKind.PrivateKeyword);
            var decl = Assert.IsType<FieldDeclarationSyntax>(declarator.Parent.Parent);
            var attrs = decl.AttributeLists.SelectMany(a => a.Attributes).ToList();
            Assert.Contains(attrs, a => a.Name.ToString() == "SerializeField");
            if (requiredExtraAttribute != null)
            {
                Assert.Contains(attrs, a => a.ToString().Replace(" ", string.Empty) == requiredExtraAttribute.Replace(" ", string.Empty));
            }
            Assert.NotNull(declarator.Initializer);
            Assert.True(SyntaxFactory.AreEquivalent(
                declarator.Initializer.Value,
                SyntaxFactory.ParseExpression(expectedInitializer)));
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string methodName)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == methodName);
        }

        private static InvocationExpressionSyntax FindCall(
            SyntaxNode root,
            string expressionText,
            params string[] expectedArgs)
        {
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == expressionText
                    && i.ArgumentList.Arguments.Count == expectedArgs.Length
                    && expectedArgs.Zip(i.ArgumentList.Arguments, (e, a) => a.Expression.ToString() == e).All(x => x));
        }

        private static string[] GatherStringText(SyntaxNode root)
        {
            var literals = root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText);
            var interpolated = root.DescendantNodes().OfType<InterpolatedStringTextSyntax>()
                .Select(t => t.TextToken.ValueText);
            return literals.Concat(interpolated).ToArray();
        }

        private static CompilationUnitSyntax ParseTree(string relativePath)
        {
            var text = File.ReadAllText(ResolveFile(relativePath));
            return CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        }

        private static string ResolveFile(string relativePath)
        {
            var explicitRoot = Environment.GetEnvironmentVariable("UNITY2FOXGLOVE_REPO_ROOT");
            var dir = !string.IsNullOrWhiteSpace(explicitRoot)
                ? new DirectoryInfo(Path.GetFullPath(explicitRoot))
                : new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git"))
                    || File.Exists(Path.Combine(dir.FullName, ".git")))
                {
                    return Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                }

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root for " + relativePath);
        }
    }
}
