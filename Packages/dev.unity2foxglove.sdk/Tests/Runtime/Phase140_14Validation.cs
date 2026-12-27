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
            JpegWorkerQueuesUseVolatileReferences();
            OutputModeWarningIsNotLoggedFromPropertyGetter();
            VideoFrameFactoryNullCheckRunsBeforeOtherValidation();
            VideoFrameSubmitAvoidsPerFrameClosure();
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
        }

        private static void JpegWorkerQueuesUseVolatileReferences()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraJpegPipeline.cs");

            var accesses = SyntaxFactory.ParseCompilationUnit(source).DescendantNodes()
                .OfType<IdentifierNameSyntax>()
                .Where(node => node.Identifier.ValueText is "_encodeQueue" or "_completedQueue").ToArray();
            Check(accesses.Any(node => node.Identifier.ValueText == "_encodeQueue")
                  && accesses.Any(node => node.Identifier.ValueText == "_completedQueue")
                  && accesses.All(node => node.Ancestors().OfType<LockStatementSyntax>()
                      .Any(scope => scope.Expression is IdentifierNameSyntax gate && gate.Identifier.ValueText == "_queueGate")),
                "140-14C-1: JPEG worker queue access and capacity migration share one synchronization gate");
        }

        private static void OutputModeWarningIsNotLoggedFromPropertyGetter()
        {
            // 140-14F-1 migrated to RuntimePhase140HTo14017CadenceMcapAndSensorContractsTests.
        }

        private static void VideoFrameFactoryNullCheckRunsBeforeOtherValidation()
        {
            // 140-14G-1 migrated to RuntimePhase140HTo14017CadenceMcapAndSensorContractsTests.
        }

        private static void VideoFrameSubmitAvoidsPerFrameClosure()
        {
            // 140-14G-2 and 140-14G-2b migrated to RuntimePhase140HTo14017CadenceMcapAndSensorContractsTests.
        }

        private static void PhaseWiringIsPresent()
        {
            // 140-14I-2 migrated to RuntimePhase140HTo14017CadenceMcapAndSensorContractsTests.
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
