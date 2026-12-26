// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Zero-row Roslyn AST and Markdown contracts for Plan 233-B4 (Phases 76, 77, 80, 81, 87, 88, 89).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies Plan 233-B4 contracts covering H.265 video fallback, manual-only FFmpeg setup UX,
    /// OpenH264 source/installer boundaries, and Draco CompressedPointCloud code and docs contracts.
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class RuntimePhase76To89VideoOpenH264AndDracoDocsContractsTests
    {
        private static readonly string[][] B4V1Profiles = new[]
        {
            Array.Empty<string>(),
            new[] { "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY_5_3_OR_NEWER" },
            new[] { "UNITY_STANDALONE_WIN", "UNITY_5_3_OR_NEWER" },
            new[] { "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY_5_3_OR_NEWER", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
            new[] { "UNITY_STANDALONE_WIN", "UNITY_5_3_OR_NEWER", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
        };

        /// <summary>
        /// Verifies Phase76 H.265 sidecar fallback, Phase77 manual FFmpeg setup UX/docs/notices,
        /// Phase80 OpenH264 probe README, and Phase81 OpenH264 installer/editor/notices boundaries.
        /// </summary>
        [Fact]
        public void Phase76To81VideoFfmpegAndOpenH264ContractsHold()
        {
            var sidecarRoots = B4V1ParseWithPartials(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/CameraVideoSidecarSession.cs");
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
                "Packages/dev.unity2foxglove.sdk/Documentation~/en/12_Inspector_Reference.md");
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
                "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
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
            RoslynNegativeContractAssert.AssertNoInvocation(cameraEditorRoots, "Button",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "GUILayout", StringComparison.Ordinal)
                        && call.ArgumentList.Arguments.Count > 0
                        && call.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                        && lit.IsKind(SyntaxKind.StringLiteralExpression)
                        && (string.Equals(lit.Token.ValueText, "Install FFmpeg", StringComparison.Ordinal)
                            || string.Equals(lit.Token.ValueText, "Browse", StringComparison.Ordinal)));

            var troubleshootingDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.sdk/Documentation~/en/11_Troubleshooting.md");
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
                "Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264OfficialBinaryManifest.cs");
            B4V1AssertNoSymbolOrLiteralContaining(manifestRoots, "latest", StringComparison.Ordinal);

            var installerRoots = B4V1ParseWithPartials(
                "Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264OfficialBinaryInstaller.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(installerRoots, "SetEnvironmentVariable");
            B4V1AssertNoSymbolOrLiteralContaining(installerRoots, "SetEnvironmentVariable", StringComparison.Ordinal);
            B4V1AssertNoSymbolOrLiteralContaining(installerRoots, "Program Files", StringComparison.Ordinal);
            B4V1AssertNoSymbolOrLiteralContaining(installerRoots, "releases/latest", StringComparison.Ordinal);
        }

        /// <summary>
        /// Verifies Phase87, Phase88, and Phase89 Draco CompressedPointCloud code boundaries,
        /// native helper docs, evidence template, and user documentation contracts.
        /// </summary>
        [Fact]
        public void Phase87To89DracoPointCloudCodeAndDocsContractsHold()
        {
            var compressedRoots = B4V1ParseWithPartials(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCompressedPointCloudPublisher.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(compressedRoots, "CreateJson",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "PointCloudMessageBuilder", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(compressedRoots, "SerializeProtobuf",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "PointCloudMessageBuilder", StringComparison.Ordinal));
            B4V1AssertNoQualifiedOrLiteralContaining(compressedRoots, "Foxglove.PointCloud", StringComparison.Ordinal);
            B4V1AssertNoSymbolOrLiteralContaining(compressedRoots, "_helperExecutablePath", StringComparison.Ordinal);
            B4V1AssertNoSymbolOrLiteralContaining(compressedRoots, "_encodeTimeoutMs", StringComparison.Ordinal);

            var dracoReadme = MarkdownContractDocument.LoadRepositoryFile("Scripts/native/draco_probe/README.md");
            var dracoLines = B4V1AllDocLines(dracoReadme);
            foreach (var token in new[]
            {
                "uint32 point_count",
                "float32 x",
                "uint32 payload_length",
                "stderr",
                "POINT_CLOUD",
                "11-bit",
                "compression level 7",
                "Draco source tag",
                "Result States",
            })
            {
                B4V1AssertContainsLine(dracoLines, token, StringComparison.Ordinal);
            }

            var fanoutRoots = B4V1ParseWithPartials(
                "Unity2Foxglove/Assets/Scripts/PointCloud/Phase88PointCloudFanoutSource.cs");
            foreach (var root in fanoutRoots)
            {
                var intensityOrRingAssigns = root.DescendantNodes()
                    .OfType<AssignmentExpressionSyntax>()
                    .Where(a => string.Equals(a.Left.ToString(), "Intensity", StringComparison.Ordinal)
                                || string.Equals(a.Left.ToString(), "Ring", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(intensityOrRingAssigns);

                var ambiguousGetComponent = root.DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Where(inv => inv.Expression is GenericNameSyntax g
                                  && string.Equals(g.Identifier.ValueText, "GetComponent", StringComparison.Ordinal)
                                  && g.TypeArgumentList.Arguments.Count == 1
                                  && string.Equals(g.TypeArgumentList.Arguments[0].ToString(), "FoxglovePointCloudPublisher", StringComparison.Ordinal)
                                  && inv.ArgumentList.Arguments.Count == 0)
                    .ToArray();
                Assert.Empty(ambiguousGetComponent);
            }

            var dracoEvidence = MarkdownContractDocument.LoadRepositoryFile(
                "Scripts/smoke/mcap/phase88_draco_evidence_template.md");
            var dracoEvidenceLines = B4V1AllDocLines(dracoEvidence);
            foreach (var token in new[]
            {
                "Final Verdict",
                "GREEN",
                "YELLOW",
                "RED",
                "BLOCKED",
                "git status --short --branch",
                "Draco Source",
                "Raw Probe Output",
                "Compressed Probe Output",
                "MCAP Byte-Level Inspection",
                "Synchronous Native Plugin Caveat",
                "same generated PointCloudFrame",
                "parameter-equivalent",
            })
            {
                B4V1AssertContainsLine(dracoEvidenceLines, token, StringComparison.Ordinal);
            }

            var qosRoots = B4V1ParseWithPartials(
                "Packages/dev.unity2foxglove.sdk/Runtime/Utilities/PointCloudQoS.cs");
            foreach (var root in qosRoots)
            {
                var outputModeEnums = root.DescendantNodes()
                    .OfType<EnumDeclarationSyntax>()
                    .Where(e => string.Equals(e.Identifier.ValueText, "PointCloudOutputMode", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(outputModeEnums);
            }

            var pointCloudRoots = B4V1ParseWithPartials(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            B4V1AssertNoSymbolOrLiteralContaining(pointCloudRoots, "_helperExecutablePath", StringComparison.Ordinal);
            RoslynNegativeContractAssert.AssertNoInvocation(pointCloudRoots, "Run",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "Task", StringComparison.Ordinal));
            B4V1AssertNoSymbolOrLiteralContaining(pointCloudRoots, "BlockingCollection", StringComparison.Ordinal);

            var dracoCheckRoots = B4V1ParseWithPartials(
                "Packages/dev.unity2foxglove.sdk/Editor/Publishers/DracoPointCloudNativeCheck.cs");
            foreach (var forbidden in new[] { "download", "install", "PATH", "OpenFilePanel" })
                B4V1AssertNoSymbolOrLiteralContaining(dracoCheckRoots, forbidden, StringComparison.Ordinal);

            var combined89Lines = B4V1AllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                    "Packages/dev.unity2foxglove.sdk/Documentation~/en/12_Inspector_Reference.md"))
                .Concat(B4V1AllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                    "Packages/dev.unity2foxglove.sdk/Documentation~/en/11_Troubleshooting.md")))
                .Concat(B4V1AllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                    "Packages/dev.unity2foxglove.sdk/Documentation~/en/14_Typed_Sensor_Publishers.md")))
                .ToArray();
            foreach (var token in new[]
            {
                "Point Cloud Output Mode",
                "Raw",
                "Draco",
                "foxglove.CompressedPointCloud",
                "format = `draco`",
                "bundled Windows native plugin",
                "Unity2FoxgloveDracoNative.dll",
                "publishes nothing",
                "raw mode",
                "worker thread",
                "main thread",
                "Provider",
            })
            {
                B4V1AssertContainsLine(combined89Lines, token, StringComparison.Ordinal);
            }
            Assert.DoesNotContain(combined89Lines, l =>
                l.IndexOf("synchronous native", StringComparison.OrdinalIgnoreCase) >= 0);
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
            {
                foreach (var profile in B4V1Profiles)
                    roots.Add(RoslynNegativeContractAssert.ParseRepositoryFile(file, profile));
            }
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
