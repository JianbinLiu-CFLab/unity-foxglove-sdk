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
    public sealed class DracoPointCloudDocsContractsTests
    {
        [Fact]
        public void DracoPointCloudCodeAndDocsContractsHold()
        {
            var compressedRoots = B4V1ParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCompressedPointCloudPublisher.cs");
            B4V1AssertNoPointCloudMessageBuilderCalls(compressedRoots);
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
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/DracoPointCloudFanoutSource.cs");
            B4V1AssertPhase88FanoutBoundaries(fanoutRoots);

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
                "Packages/backends/dev.terun.foxglove/Runtime/Utilities/PointCloudQoS.cs");
            foreach (var root in qosRoots)
            {
                var outputModeEnums = root.DescendantNodes()
                    .OfType<EnumDeclarationSyntax>()
                    .Where(e => string.Equals(e.Identifier.ValueText, "PointCloudOutputMode", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(outputModeEnums);
            }

            var pointCloudRoots = B4V1ParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            B4V1AssertNoSymbolOrLiteralContaining(pointCloudRoots, "_helperExecutablePath", StringComparison.Ordinal);
            B4V1AssertNoTaskRun(pointCloudRoots);
            B4V1AssertNoSymbolOrLiteralContaining(pointCloudRoots, "BlockingCollection", StringComparison.Ordinal);

            var dracoCheckRoots = B4V1ParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/DracoPointCloudNativeCheck.cs");
            foreach (var forbidden in new[] { "download", "install", "PATH", "OpenFilePanel" })
                B4V1AssertNoSymbolOrLiteralContaining(dracoCheckRoots, forbidden, StringComparison.Ordinal);

            var combined89Lines = B4V1AllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                    "Packages/backends/dev.terun.foxglove/Documentation~/en/12_Inspector_Reference.md"))
                .Concat(B4V1AllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                    "Packages/backends/dev.terun.foxglove/Documentation~/en/11_Troubleshooting.md")))
                .Concat(B4V1AllDocLines(MarkdownContractDocument.LoadRepositoryFile(
                    "Packages/backends/dev.terun.foxglove/Documentation~/en/14_Typed_Sensor_Publishers.md")))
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

        [Fact]
        public void DracoBuilderAndFanoutReceiverContractsCatchMutations()
        {
            var clean = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class C { void Run() { var p = new PointCloudPoint(1f, 2f, 3f); var ok = GetComponent<OtherPublisher>(); } }",
                "SyntheticCleanB4V1.cs");
            B4V1AssertNoPointCloudMessageBuilderCalls(clean);
            B4V1AssertPhase88FanoutBoundaries(clean);

            foreach (var badBuilder in new[]
            {
                "class C { void Send() { PointCloudMessageBuilder.CreateJson(null); } }",
                "class C { void Send() { Unity.FoxgloveSDK.Schemas.PointCloudMessageBuilder.CreateJson(null); } }",
                "class C { void Send() { global::Unity.FoxgloveSDK.Schemas.PointCloudMessageBuilder.SerializeProtobuf(null); } }",
            })
            {
                var roots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badBuilder, "SyntheticBadBuilder.cs");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => B4V1AssertNoPointCloudMessageBuilderCalls(roots));
            }

            foreach (var badPhase88 in new[]
            {
                "class C { void Build() { var point = new PointCloudPoint(1f, 2f, 3f); point.Intensity = 1f; } }",
                "class C { void Build() { var point = new PointCloudPoint(1f, 2f, 3f); point.Ring = 1; } }",
                "class C { void Build() { var point = new PointCloudPoint { Intensity = 1f }; } }",
                "class C { void Init() { _raw = GetComponent<FoxglovePointCloudPublisher>(); } }",
                "class C { void Init() { _raw = this.GetComponent<FoxglovePointCloudPublisher>(); } }",
                "class C { void Init() { _raw = gameObject.GetComponent<Unity.FoxgloveSDK.Schemas.FoxglovePointCloudPublisher>(); } }",
                "class C { void Init() { _raw = this?.GetComponent<global::Unity.FoxgloveSDK.Schemas.FoxglovePointCloudPublisher>(); } }",
            })
            {
                var roots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(badPhase88, "SyntheticBadPhase88.cs");
                Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => B4V1AssertPhase88FanoutBoundaries(roots));
            }
        }

        private static void B4V1AssertNoPointCloudMessageBuilderCalls(IReadOnlyList<CompilationUnitSyntax> roots)
        {
            RoslynNegativeContractAssert.AssertNoMemberAccess(roots, "CreateJson",
                node => node is MemberAccessExpressionSyntax ma
                        && B4V1IsTypeReceiver(ma.Expression, "PointCloudMessageBuilder"));
            RoslynNegativeContractAssert.AssertNoMemberAccess(roots, "SerializeProtobuf",
                node => node is MemberAccessExpressionSyntax ma
                        && B4V1IsTypeReceiver(ma.Expression, "PointCloudMessageBuilder"));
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

        private static void B4V1AssertPhase88FanoutBoundaries(IReadOnlyList<CompilationUnitSyntax> roots)
        {
            foreach (var root in roots)
            {
                var intensityOrRingAssigns = root.DescendantNodes()
                    .OfType<AssignmentExpressionSyntax>()
                    .Where(a =>
                    {
                        var assignedMember = B4V1ExtractTerminalIdentifier(a.Left);
                        return string.Equals(assignedMember, "Intensity", StringComparison.Ordinal)
                               || string.Equals(assignedMember, "Ring", StringComparison.Ordinal);
                    })
                    .ToArray();
                Assert.Empty(intensityOrRingAssigns);

                var ambiguousGetComponent = root.DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Where(inv =>
                    {
                        var genericName = B4V1ExtractInvokedGenericName(inv.Expression);
                        return genericName != null
                               && string.Equals(genericName.Identifier.ValueText, "GetComponent", StringComparison.Ordinal)
                               && genericName.TypeArgumentList.Arguments.Count == 1
                               && string.Equals(
                                   B4V1ExtractTerminalIdentifier(genericName.TypeArgumentList.Arguments[0]),
                                   "FoxglovePointCloudPublisher",
                                   StringComparison.Ordinal)
                               && inv.ArgumentList.Arguments.Count == 0;
                    })
                    .ToArray();
                Assert.Empty(ambiguousGetComponent);
            }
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
