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

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    [Trait("Domain", "Mcap")]
    public sealed class McapZeroCopyContractsTests
    {
        private const string CoreRoot = "Packages/backends/dev.terun.foxglove";

        [Fact]
        public void McapCompressionReadersAmendmentAndChannelApiContractsHold()
        {
            var compRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/IO/Mcap/Common/McapCompression.cs");
            foreach (var root in compRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => string.Equals(v.Identifier.ValueText, "copy", StringComparison.Ordinal)
                         && v.Initializer?.Value is ArrayCreationExpressionSyntax arr
                         && arr.Type.ElementType is PredefinedTypeSyntax pt
                         && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)
                         && arr.Type.RankSpecifiers.Any(r => r.Sizes.Any(s => string.Equals(s.ToString(), "sourceCount", StringComparison.Ordinal))));
            }
            RoslynNegativeContractAssert.AssertNoInvocation(
                compRoots,
                "ToArray",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && ma.Expression is InvocationExpressionSyntax wrap
                       && wrap.Expression is MemberAccessExpressionSyntax wrapMa
                       && string.Equals(wrapMa.Expression.ToString(), "compressor", StringComparison.Ordinal)
                       && string.Equals(wrapMa.Name.Identifier.ValueText, "Wrap", StringComparison.Ordinal));

            var confWriterRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Tests/McapConformance/McapConformanceWriter.cs");
            var recorderRoots = ParseWithPartialsAcrossProfiles(CoreRoot + "/Runtime/IO/Mcap/Recording/McapRecorder/McapRecorder.cs");
            var summaryWriterRoots = confWriterRoots.Concat(recorderRoots).ToArray();
            RoslynNegativeContractAssert.AssertNoInvocation(
                summaryWriterRoots,
                "ToArray",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "summaryBuilder", StringComparison.Ordinal));
            AssertNoByteArrayVar(summaryWriterRoots, "crcInput");

            var readerRoots = ParseWithPartialsAcrossProfiles(CoreRoot + "/Runtime/IO/Mcap/Reader/McapReader.cs");
            AssertNoByteArrayVar(readerRoots, "crcInput");

            var decoderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/IO/Mcap/Reader/McapRecordDecoder.cs");
            foreach (var root in decoderRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => string.Equals(v.Identifier.ValueText, "compressed", StringComparison.Ordinal)
                         && v.Initializer?.Value is ArrayCreationExpressionSyntax arr
                         && arr.Type.ElementType is PredefinedTypeSyntax pt
                         && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)
                         && arr.Type.RankSpecifiers.Any(r => r.Sizes.Any(s =>
                             SyntaxFactory.AreEquivalent(s, SyntaxFactory.ParseExpression("(int)compSize")))));
            }

            var streamingRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/IO/Mcap/Reader/McapStreamingReader.cs");
            foreach (var root in streamingRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => string.Equals(v.Identifier.ValueText, "headerBytes", StringComparison.Ordinal)
                         && v.Initializer?.Value is ArrayCreationExpressionSyntax arr
                         && arr.Type.ElementType is PredefinedTypeSyntax pt
                         && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)
                         && arr.Type.RankSpecifiers.Any(r => r.Sizes.Any(s =>
                             string.Equals(s.ToString(), "McapWriter.RecordHeaderLength", StringComparison.Ordinal))));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => string.Equals(a.Left.ToString(), "headerBytes", StringComparison.Ordinal)
                         && a.Right is ArrayCreationExpressionSyntax arr
                         && arr.Type.ElementType is PredefinedTypeSyntax pt
                         && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)
                         && arr.Type.RankSpecifiers.Any(r => r.Sizes.Any(s =>
                             string.Equals(s.ToString(), "McapWriter.RecordHeaderLength", StringComparison.Ordinal))));
            }

            var indexedRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/IO/Mcap/Reader/McapIndexedReader.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(indexedRoots, "_linearMessagesCache");
            RoslynNegativeContractAssert.AssertNoObjectCreation(
                indexedRoots,
                "List",
                creation => creation.Type is GenericNameSyntax g
                            && g.TypeArgumentList.Arguments.Count == 1
                            && string.Equals(g.TypeArgumentList.Arguments[0].ToString(), "McapMessage", StringComparison.Ordinal)
                            && creation.ArgumentList != null
                            && creation.ArgumentList.Arguments.Any(a =>
                                a.Expression is InvocationExpressionSyntax inv
                                && inv.Expression.ToString().EndsWith("ReadLinearMessages", StringComparison.Ordinal)));

            var amendRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/IO/Mcap/Recording/McapAmendmentWriter.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(amendRoots, "SetLength");

            var rawChanRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/Channels/FoxgloveRawChannel.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(rawChanRoots, "ReadOnlyMemory");

            var mgrChanRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.Channels.cs");
            var publishRaw = mgrChanRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "PublishRawChannel"))
                .ToArray();
            Assert.NotEmpty(publishRaw);
            RoslynNegativeContractAssert.AssertNoInvocation(publishRaw, "PublishJson");
            RoslynNegativeContractAssert.AssertNoInvocation(publishRaw, "PublishProto");

            var protoChanRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Schemas/Proto/Channels/FoxgloveProtoChannel.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                protoChanRoots,
                "PublishProto",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ma.Expression.ToString(), "_manager", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Count >= 2
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "Topic", StringComparison.Ordinal)
                       && string.Equals(inv.ArgumentList.Arguments[1].Expression.ToString(), "SchemaName", StringComparison.Ordinal));

            var unitCsproj = StructuredConfigContract.LoadXmlDocument(
                CoreRoot + "/Tests/Unit/FoxgloveSdk.UnitTests.csproj");
            var unitCompiles = StructuredConfigContract.ExtractMsBuildCompileItems(unitCsproj);
            Assert.DoesNotContain(unitCompiles, c =>
                c.Include.Replace('\\', '/').IndexOf("Runtime/Schemas/Proto/Channels/FoxgloveProtoChannel.cs", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static void AssertNoByteArrayVar(IEnumerable<CompilationUnitSyntax> roots, string varName)
        {
            foreach (var root in roots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => string.Equals(v.Identifier.ValueText, varName, StringComparison.Ordinal)
                         && v.Initializer?.Value is ArrayCreationExpressionSyntax arr
                         && arr.Type.ElementType is PredefinedTypeSyntax pt
                         && pt.Keyword.IsKind(SyntaxKind.ByteKeyword));
            }
        }

        private static IReadOnlyList<CompilationUnitSyntax> ParseWithPartialsAcrossProfiles(string primaryRelativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var primaryFull = RoslynNegativeContractAssert.ResolveRepositoryFile(primaryRelativePath);
            var files = new List<string> { primaryRelativePath };
            var dir = Path.GetDirectoryName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            if (!string.IsNullOrEmpty(dir))
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                        files.Add(rel);
                }

                var decomposedDir = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposedDir))
                {
                    foreach (var part in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                                 .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(repoRoot, part).Replace('\\', '/');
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

    }
}
