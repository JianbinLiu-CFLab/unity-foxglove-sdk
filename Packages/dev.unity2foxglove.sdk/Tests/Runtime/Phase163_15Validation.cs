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
            CameraInfoProfileAndFallbacksAreStable();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 163-15: {_passed} checks passed.");
        }

        private static void LegacyCompressedVideoLifecycleIsThreadVisible()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCompressedVideoCameraPublisher.cs");
            var onDestroy = PhaseValidationSourceHelpers.SourceMethod(source, "private void OnDestroy");

            var methods = SyntaxFactory.ParseCompilationUnit(source).DescendantNodes().OfType<MethodDeclarationSyntax>();
            var increment = SyntaxFactory.ParseStatement("Interlocked.Increment(ref _captureGeneration);");
            Check(new[] { "OnEnable", "OnDisable", "OnDestroy" }.All(name => methods
                      .Single(method => method.Identifier.ValueText == name).Body.Statements
                      .Any(statement => SyntaxFactory.AreEquivalent(statement, increment))),
                "163-15A-1: legacy compressed-video generation increments use Interlocked");
            Check(methods.Single(method => method.Identifier.ValueText == "OnReadbackComplete").DescendantNodes()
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
            Check(CameraStatementPrecedes(lateUpdate, "var publishRawFrame = HasSensorRawImageDemand();", "if (publishJpegOutput && !AllowJpegCaptureByBackpressure()) return;"),
                "163-15B-2: raw-only camera output is not suppressed by JPEG backpressure");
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
        }

        private static void PhaseWiringIsPresent()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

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
