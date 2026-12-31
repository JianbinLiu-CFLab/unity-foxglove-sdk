// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    [Trait("Domain", "Mcap")]
    public sealed class McapDataLoaderContractsTests
    {
        [Fact]
        public void DataLoaderAndRemoteHttpHardeningContractsHold()
        {
            var server = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Remote/RemoteMcapHttpServer.cs");
            var disposeTimeout = FindFieldDeclarator(server, "DisposeWaitTimeout");
            Assert.NotNull(disposeTimeout.Initializer);
            Assert.Equal("TimeSpan.FromMilliseconds(50)", disposeTimeout.Initializer.Value.ToString());

            var decodeReg = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDecodeRegistry.cs", "UNITY_5_3_OR_NEWER");
            Assert.Contains(decodeReg.DescendantNodes().OfType<AttributeSyntax>(),
                a => a.Name.ToString().IndexOf("RuntimeInitializeOnLoadMethod", StringComparison.Ordinal) >= 0);
            Assert.True(HasCall(decodeReg, "FactoryDiagnostics.Clear"));
            Assert.Contains(decodeReg.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "BuiltInFactories"
                    && a.Right.ToString() == "CreateBuiltInFactoriesLazy()");

            var router = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Remote/RemoteMcapHttpRouter.cs");
            var copy = router.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "CopyAndCloseAsync" && m.ParameterList.Parameters.Count == 4);
            Assert.True(HasCall(copy, "ArrayPool<byte>.Shared.Rent", "81920"));
            Assert.Contains(copy.DescendantNodes().OfType<FinallyClauseSyntax>(),
                f => HasCall(f.Block, "ArrayPool<byte>.Shared.Return", "buffer"));
            Assert.True(HasCall(router, "_source.GetManifestBytes"));

            var dataSource = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Remote/RemoteMcapDataSourcePrototype.cs");
            Assert.NotNull(FindFieldDeclarator(dataSource, "_cachedManifestBytes"));
            Assert.NotNull(FindMethod(dataSource, "GetManifestBytes"));

            foreach (var rel in new[]
            {
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDataLoaderMessage.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDataLoaderSchema.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDecodeRegistry.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDecodedDataLoaderTypes.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Remote/RemoteMcapHttpRouter.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Remote/RemoteMcapManifestMapper.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Remote/RemoteMcapModels.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/DataLoader/McapFoxgloveProtobufDecoderFactory.cs",
            })
            {
                foreach (var symbols in new[] { Array.Empty<string>(), new[] { "UNITY_5_3_OR_NEWER" } })
                {
                    var tree = ParseCSharp(rel, symbols);
                    Assert.False(tree.DescendantNodes().OfType<ArrayCreationExpressionSyntax>().Any(
                        a => a.Type.ElementType.ToString() == "byte"
                            && a.Type.RankSpecifiers.Count == 1
                            && a.Type.RankSpecifiers[0].Sizes.Count == 1
                            && a.Type.RankSpecifiers[0].Sizes[0].ToString() == "0"));
                }
            }

            var loader = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs");
            Assert.Contains(loader.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression != null && r.Expression.ToString() == "Array.Empty<McapDataLoaderMessage>()");
        }

        [Fact]
        public void McapWriterReaderAndAmendmentContractsHold()
        {
            var httpServer = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Remote/RemoteMcapHttpServer.cs");
            Assert.Contains(
                httpServer.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && m.ReturnType.ToString() == "void"
                    && m.Identifier.ValueText == "DisposeStopSource"
                    && m.ParameterList.Parameters.Count == 0);
            Assert.Contains(
                httpServer.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith(".ContinueWith", StringComparison.Ordinal)
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "_ => DisposeStopSource()"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "TaskScheduler.Default");

            var decodeReg = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDecodeRegistry.cs");
            Assert.Contains(
                decodeReg.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Type.ToString() == "Lazy<List<IMcapMessageDecoderFactory>>"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "BuiltInFactories"
                        && v.Initializer?.Value.ToString() == "CreateBuiltInFactoriesLazy()"));
            Assert.Contains(
                decodeReg.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "GetBuiltInFactories" && m.ParameterList.Parameters.Count == 0);
            Assert.Contains(
                decodeReg.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith(".AddRange", StringComparison.Ordinal)
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "GetBuiltInFactories()");

            var writerTrees = ParseWithPartials("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Writer/McapWriter.cs");
            var writerMethods = writerTrees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => m.Modifiers.Any(SyntaxKind.PublicKeyword))
                .Select(m => m.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var required in new[]
            {
                "WriteHeader", "WriteSchema", "WriteChannel", "WriteMessage", "WriteChunk",
                "WriteMessageIndex", "WriteChunkIndex", "WriteAttachment", "WriteMetadata",
                "WriteStatistics", "WriteSummaryOffset", "WriteDataEnd", "WriteFooter"
            })
            {
                Assert.Contains(required, writerMethods);
            }

            var readerTrees = ParseWithPartials("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Reader/McapReader.cs");
            Assert.Contains(
                readerTrees.SelectMany(t => t.DescendantNodes().OfType<FieldDeclarationSyntax>()),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "DefaultRecordSizeLimit"));
            Assert.Contains(
                readerTrees.SelectMany(t => t.DescendantNodes().OfType<LiteralExpressionSyntax>()),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText.Contains("MCAP opcode 0x00 is invalid", StringComparison.Ordinal));

            var dataLoader = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs");
            var dlMethods = dataLoader.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Select(m => m.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("CreateDecodedIterator", dlMethods);
            Assert.Contains("TryDecodeMessage", dlMethods);

            var amend = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Recording/McapAmendmentWriter.cs");
            Assert.Contains(
                amend.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "DataEndOffset");
            Assert.Contains(
                amend.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "File.Replace");
            Assert.Contains(
                amend.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith(".Flush", StringComparison.Ordinal)
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.TrueLiteralExpression));
            Assert.Contains(
                amend.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith(".WriteDataEnd", StringComparison.Ordinal));
        }

        private static List<CompilationUnitSyntax> ParseWithPartials(string relativePath)
        {
            var full = Path.Combine(TestRepoRootLocator.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            var list = new List<CompilationUnitSyntax>
            {
                CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetCompilationUnitRoot()
            };
            var dir = Path.GetDirectoryName(full);
            var stem = Path.GetFileNameWithoutExtension(full);
            var decomposed = dir == null ? null : Path.Combine(dir, "Decomposed", stem);
            if (decomposed != null && Directory.Exists(decomposed))
            {
                foreach (var part in Directory.GetFiles(decomposed, "*.cs", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
                    list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(part)).GetCompilationUnitRoot());
            }
            return list;
        }

        private static bool HasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
        {
            var actual = member.Modifiers.Select(m => m.Kind()).OrderBy(k => k).ToArray();
            return actual.SequenceEqual(expected.OrderBy(k => k));
        }

        private static MethodDeclarationSyntax SingleMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);

        private static VariableDeclaratorSyntax FindFieldDeclarator(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);

        private static bool HasCall(SyntaxNode root, string expressionText, params string[] expectedArgs)
            => root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText
                    && (expectedArgs.Length == 0
                        || (i.ArgumentList.Arguments.Count == expectedArgs.Length
                            && expectedArgs.Select((arg, idx) => i.ArgumentList.Arguments[idx].ToString() == arg).All(ok => ok))));

        private static CompilationUnitSyntax ParseCSharp(string relativePath, params string[] preprocessorSymbols)
        {
            var fullPath = Path.Combine(TestRepoRootLocator.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

    }
}
