// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class VideoEncoderDocsContractsTests
    {
        [Fact]
        public void VideoFfmpegAndOpenH264DocsContractsHold()
        {
            var sidecarRoots = B4V1ParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/CameraVideoSidecarSession.cs");
            var ensureStartedMethods = sidecarRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "EnsureStarted", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(ensureStartedMethods);
            foreach (var method in ensureStartedMethods)
            {
                var idents = method.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken))
                    .Select(t => t.ValueText)
                    .ToArray();
                Assert.DoesNotContain("EncodeToJPG", idents);
                Assert.DoesNotContain("CameraCompressedImageBuilder", idents);
            }

            var inspectorDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Documentation~/en/12_Inspector_Reference.md");
            var inspectorLines = B4V1AllDocLines(inspectorDoc);
            B4V1AssertContainsLine(inspectorLines, "H.265", StringComparison.Ordinal);
            B4V1AssertContainsLine(inspectorLines, "HEVC", StringComparison.Ordinal);
            B4V1AssertContainsLine(inspectorLines, "format", StringComparison.Ordinal);
            B4V1AssertContainsLine(inspectorLines, "h265", StringComparison.Ordinal);
            B4V1AssertContainsLine(inspectorLines, "FFmpeg Help", StringComparison.Ordinal);
            B4V1AssertContainsLine(inspectorLines, "H.264", StringComparison.Ordinal);
            B4V1AssertContainsLine(inspectorLines, "does not bundle, download, install, or modify", StringComparison.Ordinal);
            B4V1AssertContainsLine(inspectorLines, "libx264", StringComparison.Ordinal);

            var cameraEditorRoots = B4V1ParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            foreach (var forbidden in new[]
            {
                "FfmpegInstaller",
                "FfmpegInstallManifest",
                "DownloadFfmpeg",
                "FfmpegInstallLocation",
                "Download FFmpeg",
            })
            {
                B4V1AssertNoSymbolOrLiteralContaining(cameraEditorRoots, forbidden, StringComparison.Ordinal);
            }
            B4V1AssertNoForbiddenGuiLayoutButton(cameraEditorRoots);

            var troubleshootingDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Documentation~/en/11_Troubleshooting.md");
            var troubleshootingLines = B4V1AllDocLines(troubleshootingDoc);
            B4V1AssertContainsLine(troubleshootingLines, "FFmpeg Help", StringComparison.Ordinal);
            B4V1AssertContainsLine(troubleshootingLines, "PATH", StringComparison.Ordinal);
            B4V1AssertContainsLine(troubleshootingLines, "does not bundle, download, install, or modify", StringComparison.Ordinal);
            B4V1AssertContainsLine(troubleshootingLines, "GPL", StringComparison.Ordinal);

            var noticesDoc = MarkdownContractDocument.LoadRepositoryFile("THIRD_PARTY_NOTICES.md");
            var noticesLines = B4V1AllDocLines(noticesDoc);
            Assert.DoesNotContain(noticesLines, l => l.IndexOf("Bundled FFmpeg", StringComparison.Ordinal) >= 0);
            B4V1AssertContainsLine(noticesLines, "OpenH264 headers", StringComparison.Ordinal);
            B4V1AssertContainsLine(noticesLines, "BSD-2-Clause", StringComparison.Ordinal);

            var openH264Readme = MarkdownContractDocument.LoadRepositoryFile("Scripts/native/openh264_probe/README.md");
            var openH264Lines = B4V1AllDocLines(openH264Readme);
            foreach (var token in new[]
            {
                "third-party/openh264",
                "source",
                "Do not commit",
                "Cisco",
                "GREEN",
                "YELLOW",
                "RED",
                "BLOCKED",
                "source-only",
                "Cisco's prebuilt OpenH264 binaries",
                "RGB24",
                "I420",
                "Manual Smoke",
            })
            {
                B4V1AssertContainsLine(openH264Lines, token, StringComparison.Ordinal);
            }

            var manifestRoots = B4V1ParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/OpenH264OfficialBinaryManifest.cs");
            B4V1AssertNoSymbolOrLiteralContaining(manifestRoots, "latest", StringComparison.Ordinal);

            var installerRoots = B4V1ParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/OpenH264OfficialBinaryInstaller.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(installerRoots, "SetEnvironmentVariable");
            B4V1AssertNoSymbolOrLiteralContaining(installerRoots, "SetEnvironmentVariable", StringComparison.Ordinal);
            B4V1AssertNoSymbolOrLiteralContaining(installerRoots, "Program Files", StringComparison.Ordinal);
            B4V1AssertNoSymbolOrLiteralContaining(installerRoots, "releases/latest", StringComparison.Ordinal);
        }

        [Fact]
        public void VideoAndGuiButtonReceiverContractsCatchMutations()
        {
            var clean = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class C { void Run() { var p = new PointCloudPoint(1f, 2f, 3f); var ok = GetComponent<OtherPublisher>(); } }",
                "SyntheticCleanB4V1.cs");
            B4V1AssertNoForbiddenGuiLayoutButton(clean);
            B4V1AssertNoTaskRun(clean);

            foreach (var badTaskRun in new[]
            {
                "class C { void Run() { Task.Run(() => {}); } }",
                "class C { void Run() { System.Threading.Tasks.Task.Run(() => {}); } }",
                "class C { void Run() { global::System.Threading.Tasks.Task.Run(() => {}); } }",
                "using static System.Threading.Tasks.Task; class C { void Run() { Run(() => {}); } }",
            })
            {
                var roots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badTaskRun, "SyntheticBadTaskRun.cs");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => B4V1AssertNoTaskRun(roots));
            }

            foreach (var badButton in new[]
            {
                "class C { void Draw() { GUILayout.Button(\"Install FFmpeg\"); } }",
                "class C { void Draw() { UnityEngine.GUILayout.Button(\"Browse\"); } }",
                "class C { void Draw() { global::UnityEngine.GUILayout.Button(\"Install FFmpeg\"); } }",
            })
            {
                var roots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badButton, "SyntheticBadGuiButton.cs");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => B4V1AssertNoForbiddenGuiLayoutButton(roots));
            }
        }

        private static void B4V1AssertNoForbiddenGuiLayoutButton(IReadOnlyList<CompilationUnitSyntax> roots)
        {
            RoslynNegativeContractAssert.AssertNoInvocation(roots, "Button",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && B4V1IsTypeReceiver(ma.Expression, "GUILayout")
                        && call.ArgumentList.Arguments.Count > 0
                        && call.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                        && lit.IsKind(SyntaxKind.StringLiteralExpression)
                        && (string.Equals(lit.Token.ValueText, "Install FFmpeg", StringComparison.Ordinal)
                            || string.Equals(lit.Token.ValueText, "Browse", StringComparison.Ordinal)));
        }

        private static void B4V1AssertNoTaskRun(IReadOnlyList<CompilationUnitSyntax> roots)
        {
            foreach (var root in roots)
            {
                var staticUsing = root.DescendantNodes()
                    .OfType<UsingDirectiveSyntax>()
                    .FirstOrDefault(u => u.StaticKeyword.IsKind(SyntaxKind.StaticKeyword)
                                         && B4V1IsTypeReceiver(u.Name, "Task"));
                Assert.Null(staticUsing);
            }

            RoslynNegativeContractAssert.AssertNoMemberAccess(roots, "Run",
                node => node is MemberAccessExpressionSyntax ma
                        && B4V1IsTypeReceiver(ma.Expression, "Task"));
        }

        private static GenericNameSyntax B4V1ExtractInvokedGenericName(ExpressionSyntax expr)
        {
            while (expr is ParenthesizedExpressionSyntax paren)
                expr = paren.Expression;

            if (expr is GenericNameSyntax g)
                return g;
            if (expr is MemberAccessExpressionSyntax ma && ma.Name is GenericNameSyntax maGen)
                return maGen;
            if (expr is MemberBindingExpressionSyntax mb && mb.Name is GenericNameSyntax mbGen)
                return mbGen;
            return null;
        }

        private static bool B4V1IsTypeReceiver(ExpressionSyntax expr, string simpleTypeName)
        {
            return string.Equals(B4V1ExtractTerminalIdentifier(expr), simpleTypeName, StringComparison.Ordinal);
        }

        private static string B4V1ExtractTerminalIdentifier(ExpressionSyntax expr)
        {
            while (expr is ParenthesizedExpressionSyntax paren)
                expr = paren.Expression;

            if (expr is IdentifierNameSyntax id)
                return id.Identifier.ValueText;
            if (expr is GenericNameSyntax gen)
                return gen.Identifier.ValueText;
            if (expr is MemberAccessExpressionSyntax ma)
                return ma.Name.Identifier.ValueText;
            if (expr is AliasQualifiedNameSyntax aq)
                return aq.Name.Identifier.ValueText;
            if (expr is QualifiedNameSyntax qn)
                return qn.Right.Identifier.ValueText;
            return null;
        }

        private static IReadOnlyList<CompilationUnitSyntax> B4V1ParseWithPartials(string primaryRelativePath)
        {
            var rootDir = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var primaryFull = RoslynNegativeContractAssert.ResolveRepositoryFile(primaryRelativePath);
            var files = new List<string> { primaryRelativePath };
            var dir = Path.GetDirectoryName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            if (!string.IsNullOrEmpty(dir))
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                    .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(rootDir, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                        files.Add(rel);
                }

                var decomposedDir = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposedDir))
                {
                    foreach (var part in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                        .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(rootDir, part).Replace('\\', '/');
                        if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                            files.Add(rel);
                    }
                }
            }

            var roots = new List<CompilationUnitSyntax>();
            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            return roots;
        }

        private static void B4V1AssertNoSymbolOrLiteralContaining(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string fragment,
            StringComparison comparison)
        {
            foreach (var root in roots)
            {
                var identHit = root.DescendantTokens()
                    .FirstOrDefault(t => t.IsKind(SyntaxKind.IdentifierToken)
                                         && t.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(identHit == default,
                    "Forbidden identifier containing '" + fragment + "' found: " + identHit.ValueText);

                var literalHit = root.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .FirstOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                         && l.Token.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(literalHit);

                var interpHit = root.DescendantNodes()
                    .OfType<InterpolatedStringTextSyntax>()
                    .FirstOrDefault(t => t.TextToken.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(interpHit);
            }
        }

        private static void B4V1AssertNoQualifiedOrLiteralContaining(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string qualifiedFragment,
            StringComparison comparison)
        {
            foreach (var root in roots)
            {
                var qHit = root.DescendantNodes()
                    .OfType<QualifiedNameSyntax>()
                    .FirstOrDefault(q => q.ToString().IndexOf(qualifiedFragment, comparison) >= 0);
                Assert.Null(qHit);

                var mHit = root.DescendantNodes()
                    .OfType<MemberAccessExpressionSyntax>()
                    .FirstOrDefault(m => m.ToString().IndexOf(qualifiedFragment, comparison) >= 0);
                Assert.Null(mHit);

                var lHit = root.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .FirstOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                         && l.Token.ValueText.IndexOf(qualifiedFragment, comparison) >= 0);
                Assert.Null(lHit);
            }
        }

        private static IReadOnlyList<string> B4V1AllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }

        private static void B4V1AssertContainsLine(
            IReadOnlyList<string> lines,
            string expectedFragment,
            StringComparison comparison)
        {
            Assert.Contains(lines, l => l.IndexOf(expectedFragment, comparison) >= 0);
        }
    }
}
