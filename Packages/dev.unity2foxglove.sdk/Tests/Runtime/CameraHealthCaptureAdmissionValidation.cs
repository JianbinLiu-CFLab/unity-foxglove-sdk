// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 172 validation for camera health-based capture admission.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class CameraHealthCaptureAdmissionValidation
    {
        private static int _passCount;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 172 Tests ---");
            _passCount = 0;

            VerifyPolicyShape();
            VerifyDiagnosticsAndInspectorSurface();
            VerifyVideoQueueContinuityBoundary();

            Console.WriteLine("Phase 172: " + _passCount + " checks passed.\n");
        }

        private static void VerifyPolicyShape()
        {
            // 172-1 migrated to CameraWirePolicyMsgPackAndManifestContractsTests.
        }

        private static void VerifyDiagnosticsAndInspectorSurface()
        {
            // 172-6 migrated to CameraWirePolicyMsgPackAndManifestContractsTests.
        }

        private static void VerifyVideoQueueContinuityBoundary()
        {
            var sidecarFiles = new[]
            {
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/FfmpegH264EncoderSidecar.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/FfmpegH265EncoderSidecar.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/OpenH264EncoderSidecar.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.cs"
            };

            var forbiddenDropCondition = SyntaxFactory.ParseExpression(
                "_outputCount >= _maxOutputQueue && _outputAccessUnits.TryDequeue(out _)");
            Check(sidecarFiles.All(path =>
                !CSharpSyntaxTree.ParseText(ReadRepoText(path)).GetRoot()
                    .DescendantNodes()
                    .OfType<WhileStatementSyntax>()
                    .Any(loop => SyntaxFactory.AreEquivalent(loop.Condition, forbiddenDropCondition))),
                "172-7: encoded video output queues do not silently drop old completed access units");
        }

        private static string ReadRepoText(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static string RepoPath(string relativePath)
        {
            var root = FindRepoRoot();
            return Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(
                        dir.FullName,
                        "Packages",
                        "dev.unity2foxglove.sdk",
                        "Tests",
                        "Runtime",
                        "FoxgloveSdk.Tests.csproj")))
                    return dir.FullName;

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);

            Console.WriteLine("[PASS] " + label);
            _passCount++;
        }
    }
}
