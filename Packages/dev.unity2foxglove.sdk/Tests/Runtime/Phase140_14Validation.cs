// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Validates Phase 140-14 camera publisher and async pipeline review fixes.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Review-driven validation for camera image publisher lifecycle, ordering,
    /// and async pipeline hardening found in Phase 140-14.
    /// </summary>
    public static class Phase140_14Validation
    {
        private static int _passed;

        /// <summary>Runs all Phase 140-14 camera publisher review checks.</summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 140-14: camera image publishers and async pipelines review fixes ===");
            _passed = 0;

            SyncJpegFallbackUpdatesPublishTimeForEverySuccessfulPath();
            CaptureGenerationUsesMemoryBarriers();
            JpegWorkerQueuesUseVolatileReferences();
            JpegWorkerStopTimeoutTracksOrphanedThread();
            CaptureCameraIsHiddenAndNotSaved();
            OutputModeWarningIsNotLoggedFromPropertyGetter();
            VideoFrameFactoryNullCheckRunsBeforeOtherValidation();
            VideoFrameSubmitAvoidsPerFrameClosure();
            CameraDemandChecksReuseResolvedProfile();
            RawImageBuilderDocumentsPackedRgb24Assumption();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 140-14: {_passed} checks passed.");
        }

        private static void SyncJpegFallbackUpdatesPublishTimeForEverySuccessfulPath()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Jpeg.cs");
            var method = PhaseValidationSourceHelpers.SourceMethod(source, "private void PublishJpegFrame(AsyncGPUReadbackRequest req, CameraCaptureIdentity identity");

            var body = (MethodDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration(method);
            var publishTime = SyntaxFactory.ParseStatement("_lastPublishedCaptureUnixNs = identity.TimestampNs;");
            var calls = body.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
            var messagePack = calls.Single(call => call.Expression is IdentifierNameSyntax name
                && name.Identifier.ValueText == "TryPublishComponentMessagePackImage");
            var outputs = new[] { "PublishProto", "Publish", "PublishOrdinaryTransport", "InvokeCompressedSubscribers" };
            Check(messagePack.Parent is IfStatementSyntax { Statement: BlockSyntax success }
                  && SyntaxFactory.AreEquivalent(success.Statements.FirstOrDefault(), publishTime)
                  && outputs.All(output =>
                  {
                      var call = calls.Single(node => node.Expression is IdentifierNameSyntax name
                          && name.Identifier.ValueText == output);
                      if (call.Parent is not ExpressionStatementSyntax statement || statement.Parent is not BlockSyntax block)
                          return false;
                      var next = block.Statements.IndexOf(statement) + 1;
                      return next < block.Statements.Count && SyntaxFactory.AreEquivalent(block.Statements[next], publishTime);
                  }),
                "architecture guard: 140-14A-1: synchronous JPEG fallback updates publish order after every successful output path");
            Check(method.Contains("if (!CameraJpegPublishOrderPolicy.ShouldPublish(identity.TimestampNs, _lastPublishedCaptureUnixNs))", StringComparison.Ordinal),
                "architecture guard: 140-14A-2: synchronous JPEG fallback rejects late or duplicate timestamps before publishing");
        }

        private static void CaptureGenerationUsesMemoryBarriers()
        {
            var publisher = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs");
            var jpeg = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Jpeg.cs");

            Check(publisher.Contains("using System.Threading;", StringComparison.Ordinal)
                  && publisher.Contains("Volatile.Read(ref _captureGeneration)", StringComparison.Ordinal)
                  && publisher.Contains("Interlocked.Increment(ref _captureGeneration)", StringComparison.Ordinal)
                  && jpeg.Contains("() => Volatile.Read(ref _captureGeneration)", StringComparison.Ordinal),
                "architecture guard: 140-14B-1: capture generation cross-thread reads and writes use memory barriers");
        }

        private static void JpegWorkerQueuesUseVolatileReferences()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraJpegPipeline.cs");

            var accesses = SyntaxFactory.ParseCompilationUnit(source).DescendantNodes()
                .OfType<IdentifierNameSyntax>()
                .Where(node => node.Identifier.ValueText is "_encodeQueue" or "_completedQueue").ToArray();
            Check(source.Contains("private readonly object _queueGate", StringComparison.Ordinal)
                  && accesses.Any(node => node.Identifier.ValueText == "_encodeQueue")
                  && accesses.Any(node => node.Identifier.ValueText == "_completedQueue")
                  && accesses.All(node => node.Ancestors().OfType<LockStatementSyntax>()
                      .Any(scope => scope.Expression is IdentifierNameSyntax gate && gate.Identifier.ValueText == "_queueGate")),
                "140-14C-1: JPEG worker queue access and capacity migration share one synchronization gate");
        }

        private static void JpegWorkerStopTimeoutTracksOrphanedThread()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraJpegPipeline.cs");

            Check(source.Contains("TryJoinOrphanedWorker", StringComparison.Ordinal)
                  && source.Contains("_orphanedWorker = worker", StringComparison.Ordinal),
                "140-14D-1: JPEG worker stop timeout tracks orphaned workers for the next start");
        }

        private static void CaptureCameraIsHiddenAndNotSaved()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraCaptureResources.cs");

            Check(source.Contains("go.hideFlags = HideFlags.HideAndDontSave", StringComparison.Ordinal),
                "140-14E-1: hidden capture camera is not shown or saved in scenes");
        }

        private static void OutputModeWarningIsNotLoggedFromPropertyGetter()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs");
            var property = PhaseValidationSourceHelpers.SourceProperty(source, "private CameraOutputMode ResolvedOutputMode");

            Check(!property.Contains("Debug.LogWarning", StringComparison.Ordinal)
                  && source.Contains("WarnIfRuntimeOutputModeSwitchIgnored", StringComparison.Ordinal),
                "140-14F-1: output mode warning is emitted from an explicit method, not a property getter");
        }

        private static void VideoFrameFactoryNullCheckRunsBeforeOtherValidation()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraVideoPublishPipeline.cs");
            var method = PhaseValidationSourceHelpers.SourceMethod(
                source.Replace("\r\n", "\n", StringComparison.Ordinal),
                "public CameraVideoSubmitResult SubmitVideoFrame<TFrameBytes>(\n            TFrameBytes frameBytes,\n            CameraCaptureIdentity identity)");

            Check(!method.Contains("Func<byte[]>", StringComparison.Ordinal)
                  && method.Contains("ICameraVideoFrameBytesSource", StringComparison.Ordinal)
                  && method.Contains("frameBytes.CopyTo(_rgbScratch)", StringComparison.Ordinal)
                  && method.Contains("var ownedFrameBytes = _rgbScratch", StringComparison.Ordinal),
                "architecture guard: 140-14G-1: video submit accepts a frame byte source and reuses the pipeline RGB scratch buffer");
        }

        private static void VideoFrameSubmitAvoidsPerFrameClosure()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Video.cs");
            var method = PhaseValidationSourceHelpers.SourceMethod(
                source.Replace("\r\n", "\n", StringComparison.Ordinal),
                "private void SubmitVideoFrame(\n            AsyncGPUReadbackRequest req,\n            CameraVideoOutputProfile profile,\n            CameraCaptureIdentity identity)");

            Check(!method.Contains("() => readbackData.ToArray()", StringComparison.Ordinal)
                  && method.Contains("new CameraVideoReadbackFrameBytesSource(req)", StringComparison.Ordinal)
                  && method.Contains("readbackData,", StringComparison.Ordinal),
                "architecture guard: 140-14G-2: camera video readback submit does not allocate a per-frame bytes factory closure");

            Check(source.Contains("private readonly NativeArray<byte> _data;", StringComparison.Ordinal)
                  && source.Contains("public int Length => _data.Length;", StringComparison.Ordinal)
                  && source.Contains("destination.Length < _data.Length", StringComparison.Ordinal)
                  && source.Contains("NativeArray<byte>.Copy(_data, 0, destination, 0, _data.Length);", StringComparison.Ordinal)
                  && !source.Contains("_data.CopyTo(destination);", StringComparison.Ordinal),
                "architecture guard: 140-14G-2b: camera video readback byte source copies exactly the NativeArray length into pooled destinations");
        }

        private static void CameraDemandChecksReuseResolvedProfile()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs");
            var lateUpdate = PhaseValidationSourceHelpers.SourceMethod(source, "private void LateUpdate");
            var readback = PhaseValidationSourceHelpers.SourceMethod(source, "private void OnReadbackComplete");

            Check(lateUpdate.Contains("HasSensorCompressedImageDemand(profile)", StringComparison.Ordinal)
                  && readback.Contains("HasSensorCompressedImageDemand(profile)", StringComparison.Ordinal)
                  && source.Contains("private bool HasSensorCompressedImageDemand(CameraVideoOutputProfile profile)", StringComparison.Ordinal),
                "architecture guard: 140-14G-3: camera compressed-image demand reuses the per-frame resolved profile");
        }

        private static void RawImageBuilderDocumentsPackedRgb24Assumption()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraRawImageFrameBuilder.cs");

            Check(source.Contains("AsyncGPUReadback RGB24 buffers are expected to be tightly packed", StringComparison.Ordinal),
                "140-14H-1: raw RGB image builder documents the packed readback assumption");
        }

        private static void PhaseWiringIsPresent()
        {
            var csproj = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(csproj.Contains("Phase140_14Validation.cs", StringComparison.Ordinal),
                "140-14I-1: test project compiles Phase140_14Validation");
            Check(registry.Contains("\"--phase140-14\"", StringComparison.Ordinal)
                  && registry.Contains("Phase140_14Validation.Validate", StringComparison.Ordinal),
                "140-14I-2: validation registry exposes --phase140-14");
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = FindRepoRoot();
            return File.ReadAllText(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        }

        private static string FindRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                var gitPath = Path.Combine(dir, ".git");
                if (Directory.Exists(gitPath) || File.Exists(gitPath))
                    return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }

            throw new InvalidOperationException("Unable to locate repository root.");
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException("FAIL: " + message);
            _passed++;
            Console.WriteLine("[PASS] " + message);
        }
    }
}
