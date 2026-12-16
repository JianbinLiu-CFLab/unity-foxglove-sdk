// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-15 validation for camera publisher and editor review fixes.

using System;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_15Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-15: Camera Publisher and Camera Editor ===");
            _passed = 0;

            LegacyCompressedVideoLifecycleIsThreadVisible();
            PrimaryCameraDestroyOrdersCleanupBeforeWorkerStop();
            CameraInfoAndCalibrationIntrinsicsUseAspectRatio();
            CameraInfoProfileAndFallbacksAreStable();
            CameraBackpressureDoesNotSuppressRawOnlyCapture();
            CameraDiagnosticsAndEditorContractsAreExplicit();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 163-15: {_passed} checks passed.");
        }

        private static void LegacyCompressedVideoLifecycleIsThreadVisible()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCompressedVideoCameraPublisher.cs");
            var onReadback = PhaseValidationSourceHelpers.SourceMethod(source, "private void OnReadbackComplete");
            var onDestroy = PhaseValidationSourceHelpers.SourceMethod(source, "private void OnDestroy");

            var methods = SyntaxFactory.ParseCompilationUnit(source).DescendantNodes().OfType<MethodDeclarationSyntax>();
            var increment = SyntaxFactory.ParseStatement("Interlocked.Increment(ref _captureGeneration);");
            Check(source.Contains("using System.Threading;", StringComparison.Ordinal)
                  && new[] { "OnEnable", "OnDisable", "OnDestroy" }.All(name => methods
                      .Single(method => method.Identifier.ValueText == name).Body.Statements
                      .Any(statement => SyntaxFactory.AreEquivalent(statement, increment))),
                "163-15A-1: legacy compressed-video generation increments use Interlocked");
            Check(onReadback.Contains("Volatile.Read(ref _captureGeneration)", StringComparison.Ordinal),
                "163-15A-2: legacy compressed-video stale readback check uses Volatile.Read");
            Check(onReadback.Contains("try", StringComparison.Ordinal)
                  && onReadback.Contains("finally", StringComparison.Ordinal)
                  && SyntaxFactory.ParseMemberDeclaration(onReadback).DescendantNodes()
                      .OfType<FinallyClauseSyntax>().Any(clause => clause.Block.Statements.Any(statement =>
                          SyntaxFactory.AreEquivalent(statement, SyntaxFactory.ParseStatement("CompletePendingReadback();")))),
                "163-15A-3: legacy compressed-video decrements pending readbacks in finally");
            Check(CameraStatementPrecedes(onDestroy, "_cleanupWhenReadbacksDrain = _pendingRequests > 0;", "StopSidecar();"),
                "163-15A-4: legacy compressed-video destroy marks drain cleanup before sidecar stop");
        }

        private static void PrimaryCameraDestroyOrdersCleanupBeforeWorkerStop()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs");
            var lateUpdate = PhaseValidationSourceHelpers.SourceMethod(source, "private void LateUpdate");
            var onDestroy = PhaseValidationSourceHelpers.SourceMethod(source, "private void OnDestroy");

            Check(CameraStatementPrecedes(onDestroy, "_cleanupWhenReadbacksDrain = _pendingRequests > 0;", "StopVideoSidecar();")
                  && CameraStatementPrecedes(onDestroy, "_cleanupWhenReadbacksDrain = _pendingRequests > 0;", "StopJpegWorker(clearQueues: true);"),
                "163-15B-1: primary camera destroy marks drain cleanup before stopping workers");
            Check(lateUpdate.Contains("var publishJpegOutput = !profile.IsVideo && (publishWebSocket || publishProvider || publishNativeFrame);", StringComparison.Ordinal)
                  && CameraStatementPrecedes(lateUpdate, "var publishRawFrame = HasSensorRawImageDemand();", "if (publishJpegOutput && !AllowJpegCaptureByBackpressure()) return;"),
                "163-15B-2: raw-only camera output is not suppressed by JPEG backpressure");
            var r2fuBinding = ReadRepoText(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityCameraRawImageBinding.cs");
            Check(source.Contains("public event Action<SensorRawImageFrame> SensorRawImageReady;", StringComparison.Ordinal)
                  && r2fuBinding.Contains("_source.SensorRawImageReady += OnFrameReady;", StringComparison.Ordinal),
                "163-15B-3: core raw event and optional R2FU subscriber remain explicitly separated");
        }

        private static void CameraInfoAndCalibrationIntrinsicsUseAspectRatio()
        {
            var info = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraInfoPublisher.cs");
            var calibration = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraCalibrationPublisher.cs");

            Check(info.Contains("var fx = fy * ((double)width / Math.Max(1.0, height));", StringComparison.Ordinal),
                "163-15C-1: CameraInfo derives fx from vertical FOV and aspect ratio");
            Check(calibration.Contains("var fx = fy * ((double)width / Math.Max(1.0, height));", StringComparison.Ordinal),
                "163-15C-2: CameraCalibration derives fx from vertical FOV and aspect ratio");
        }

        private static void CameraInfoProfileAndFallbacksAreStable()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraInfoPublisher.cs");
            var resolveFrame = PhaseValidationSourceHelpers.SourceMethod(source, "private string ResolveFrameId");
            var resolveTopic = PhaseValidationSourceHelpers.SourceMethod(source, "private string ResolveSensorCameraInfoTopic");
            var resolveParent = PhaseValidationSourceHelpers.SourceMethod(source, "private string ResolveTfParentFrame");

            var resolve = SyntaxFactory.ParseExpression("ResolveSensorProfile()");
            Check(new[] { resolveFrame, resolveTopic, resolveParent }.All(method =>
                    SyntaxFactory.ParseMemberDeclaration(method).DescendantNodes().OfType<InvocationExpressionSyntax>()
                        .Count(node => SyntaxFactory.AreEquivalent(node, resolve)) == 1),
                "163-15D-1: CameraInfo profile-dependent helpers cache the profile per call");
            Check(source.Contains("_topic == \"/unity/sensor/camera/camera_info\"", StringComparison.Ordinal)
                  && source.Contains("_topic == \"/unity/camera/info\"", StringComparison.Ordinal),
                "163-15D-2: CameraInfo profile default sentinels include legacy and current topics");
            Check(source.Contains("WarnScreenDimensionFallback", StringComparison.Ordinal)
                  && source.Contains("falling back to Screen dimensions for calibration", StringComparison.Ordinal),
                "163-15D-3: CameraInfo warns when misconfiguration falls back to Screen dimensions");
        }

        private static void CameraBackpressureDoesNotSuppressRawOnlyCapture()
        {
            var gate = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraBackpressureGate.cs");
            var unsupportedStatsBlock = CSharpSyntaxTree.ParseText(gate).GetRoot().DescendantNodes()
                .OfType<IfStatementSyntax>().Single(branch => SyntaxFactory.AreEquivalent(
                    branch.Condition, SyntaxFactory.ParseExpression("!statsSupported"))).Statement.ToString();

            Check(gate.Contains("transport does not support drop stats; adaptation is inactive", StringComparison.Ordinal)
                  && gate.Contains("_warnedStatsUnsupported", StringComparison.Ordinal),
                "163-15E-1: camera backpressure warns once when transport stats are unavailable");
            Check(unsupportedStatsBlock.Contains("warning = StatsUnsupportedWarning;", StringComparison.Ordinal)
                  && unsupportedStatsBlock.Contains("return true;", StringComparison.Ordinal),
                "163-15E-2: unsupported stats leaves capture active instead of silently evaluating fake drop counters");
        }

        private static void CameraDiagnosticsAndEditorContractsAreExplicit()
        {
            var jpeg = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Jpeg.cs");
            var outputMode = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraOutputMode.cs");
            var infoEditor = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraInfoPublisherEditor.cs");

            Check(jpeg.Contains("var copyStart = Stopwatch.GetTimestamp();", StringComparison.Ordinal)
                  && jpeg.Contains("var copyMs = ElapsedMs(copyStart);", StringComparison.Ordinal)
                  && jpeg.Contains("_diagnostics.RecordReadbackCopy(", StringComparison.Ordinal)
                  && jpeg.Contains("copyMs,", StringComparison.Ordinal),
                "163-15F-1: JPEG readback copy diagnostics use elapsed copy timing despite pipeline placeholder argument");
            Check(outputMode.Contains("mode switches change schema/encoding without forcing topic churn", StringComparison.Ordinal),
                "163-15F-2: camera output mode defaults document intentional shared topic behavior");
            Check(infoEditor.Contains("could not resolve ObjectField type", StringComparison.Ordinal)
                  && infoEditor.Contains("UnityEngine.Object fallback", StringComparison.Ordinal),
                "163-15F-3: CameraInfo editor warns when an unknown object field type falls back");
        }

        private static void PhaseWiringIsPresent()
        {
            var project = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(project.Contains("Phase163_15Validation.cs", StringComparison.Ordinal),
                "163-15G-1: runtime test project compiles Phase163_15Validation");
            Check(registry.Contains("--phase163-15", StringComparison.Ordinal)
                  && registry.Contains("Phase163_15Validation.Validate", StringComparison.Ordinal),
                "163-15G-2: validation registry exposes --phase163-15");
        }

        private static bool CameraStatementPrecedes(string source, string first, string second)
        {
            var method = (MethodDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration(source);
            var start = SyntaxFactory.ParseStatement(first);
            var end = SyntaxFactory.ParseStatement(second);
            var before = method.Body.Statements.FirstOrDefault(node => SyntaxFactory.AreEquivalent(node, start));
            var after = method.Body.Statements.FirstOrDefault(node => SyntaxFactory.AreEquivalent(node, end));
            return before != null && after != null && before.Span.End < after.SpanStart;
        }

        private static string ReadRepoText(string relativePath)
        {
            var path = Path.Combine(Phase16Validation.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            return File.ReadAllText(path, Encoding.UTF8);
        }

        private static void Check(bool condition, string name)
        {
            if (!condition)
                throw new InvalidOperationException(name);

            _passed++;
            Console.WriteLine("[PASS] " + name);
        }
    }
}
