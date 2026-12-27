// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-16 validation for video sidecar and codec review fixes.

using System;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_16Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-16: Video Encoding Sidecars and Codecs ===");
            _passed = 0;

            OpenH264RuntimeTreatsZeroLengthAsSkipSentinel();
            OpenH264InstallerUsesTemporaryDownloadsBeforeFinalPaths();
            OpenH264HelperSourcesStayByteIdentical();
            ExperimentalOpenH264ProbeCarriesDllPathAndSynchronousCleanup();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 163-16: {_passed} checks passed.");
        }

        private static void OpenH264RuntimeTreatsZeroLengthAsSkipSentinel()
        {
            // 163-16A-2 and 163-16A-4 migrated to RuntimePhase16310To24McapVideoAndBuildContractsTests.
        }

        private static void OpenH264InstallerUsesTemporaryDownloadsBeforeFinalPaths()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264OfficialBinaryInstaller.cs");
            var install = PhaseValidationSourceHelpers.SourceMethod(source, "internal static OpenH264InstallResult Install");

            Check(VerifiesDownloadedArchiveBeforeCreatingDll(install),
                "163-16C-1: OpenH264 installer verifies downloaded archive before creating the temporary DLL");
        }

        private static void OpenH264HelperSourcesStayByteIdentical()
        {
            var package = ReadRepoBytes("Packages/dev.unity2foxglove.sdk/Editor/Native/OpenH264/openh264_probe_encoder.cpp");
            var script = ReadRepoBytes("Scripts/native/openh264_probe/openh264_probe_encoder.cpp");
            Check(package.SequenceEqual(script),
                "163-16D-1: package and script OpenH264 helper sources are byte-identical");
        }

        private static void ExperimentalOpenH264ProbeCarriesDllPathAndSynchronousCleanup()
        {
            // 163-16G-4 migrated to RuntimePhase16310To24McapVideoAndBuildContractsTests.
        }

        private static void PhaseWiringIsPresent()
        {
            // 163-16H-2 migrated to RuntimePhase16310To24McapVideoAndBuildContractsTests.
        }

        private static bool VerifiesDownloadedArchiveBeforeCreatingDll(string install)
        {
            var calls = SyntaxFactory.ParseMemberDeclaration(install).DescendantNodes()
                .OfType<InvocationExpressionSyntax>().ToArray();
            var download = calls.FirstOrDefault(call => call.Expression is IdentifierNameSyntax name
                && name.Identifier.ValueText == "DownloadFile"
                && call.ArgumentList.Arguments.Count >= 2
                && SyntaxFactory.AreEquivalent(call.ArgumentList.Arguments[0].Expression,
                    SyntaxFactory.ParseExpression("OpenH264OfficialBinaryManifest.DownloadUrl"))
                && call.ArgumentList.Arguments[1].Expression is IdentifierNameSyntax destination
                && destination.Identifier.ValueText == "safeCompressedDownload");
            var verify = calls.FirstOrDefault(call => SyntaxFactory.AreEquivalent(call.Expression,
                    SyntaxFactory.ParseExpression("OpenH264ArtifactHashVerifier.TryVerifySha256"))
                && call.ArgumentList.Arguments.Count >= 2
                && call.ArgumentList.Arguments[0].Expression is IdentifierNameSyntax input
                && input.Identifier.ValueText == "safeCompressedDownload"
                && SyntaxFactory.AreEquivalent(call.ArgumentList.Arguments[1].Expression,
                    SyntaxFactory.ParseExpression("OpenH264OfficialBinaryManifest.CompressedAssetSha256")));
            var create = calls.FirstOrDefault(call => call.Expression is MemberAccessExpressionSyntax member
                && member.Name.Identifier.ValueText == "TryCreateProtectedFile"
                && call.ArgumentList.Arguments.FirstOrDefault()?.Expression is IdentifierNameSyntax file
                && file.Identifier.ValueText == "tempDllName");
            return download != null && verify != null && create != null
                && download.Span.End < verify.SpanStart && verify.Span.End < create.SpanStart;
        }

        private static byte[] ReadRepoBytes(string relativePath)
        {
            var path = Path.Combine(Phase16Validation.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            return File.ReadAllBytes(path);
        }

        private static string ReadRepoText(string relativePath)
        {
            var path = Path.Combine(Phase16Validation.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            return PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);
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
