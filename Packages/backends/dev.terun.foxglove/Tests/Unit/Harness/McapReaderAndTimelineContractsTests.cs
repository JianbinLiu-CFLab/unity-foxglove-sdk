// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class McapReaderAndTimelineContractsTests
    {
        private static readonly string McapTimelineRepoRoot = McapTimelineFindRepoRoot();

        [Fact]
        public void McapReaderSummaryAndChunkDelegationContractsHold()
        {
            var readerRoot = McapTimelineParse("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Reader/McapReader.cs");
            var readerClass = McapTimelineFindClass(readerRoot, "McapReader");
            Assert.True(readerClass.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword)));
            Assert.True(McapTimelineHasCall(readerClass, "McapSummaryBuilder.FromSummarySection"));
            Assert.True(readerClass.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                .Any(c => c.Type.ToString() == "McapSummaryBuilder"));
            Assert.True(McapTimelineHasCall(readerClass, "McapChunkReader.ReadChunkRecords"));
            Assert.True(McapTimelineHasCall(readerClass, "McapChunkReader.EnumerateMessages"));
            Assert.True(McapTimelineHasCall(readerClass, "McapChunkReader.EnumeratePrivateRecords"));

            var summaryRoot = McapTimelineParse("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Reader/McapSummaryBuilder.cs");
            var summaryClass = McapTimelineFindClass(summaryRoot, "McapSummaryBuilder");
            Assert.True(summaryClass.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword)));
            Assert.True(summaryClass.Modifiers.Any(m => m.IsKind(SyntaxKind.SealedKeyword)));
            Assert.True(summaryClass.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.ValueText == "FromSummarySection"));
            Assert.True(summaryClass.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.ValueText == "ApplyRecord"));
            Assert.True(summaryClass.Members.OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "Build" && m.ParameterList.Parameters.Count == 0));
            Assert.True(McapTimelineHasCall(summaryClass, "McapRecordDecoder.AddSequentialMessage"));
            Assert.True(McapTimelineHasCall(summaryClass, "McapRecordDecoder.ScanChunkRecords"));

            var chunkRoot = McapTimelineParse("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Reader/McapChunkReader.cs");
            var chunkClass = McapTimelineFindClass(chunkRoot, "McapChunkReader");
            Assert.True(chunkClass.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword)));
            Assert.True(chunkClass.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));
            Assert.True(chunkClass.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.ValueText == "ReadChunkRecords"));
            Assert.True(chunkClass.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.ValueText == "EnumerateMessages"));
            Assert.True(chunkClass.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.ValueText == "EnumeratePrivateRecords"));
            McapTimelineAssertThrowsMessage(chunkClass, "InvalidDataException", "MCAP chunk CRC mismatch.");
            McapTimelineAssertThrowsMessage(chunkClass, "InvalidDataException", "Chunk inner record content is truncated.");
        }

        [Fact]
        public void CursorBridgeRenderLoopRateAndDomContractsHold()
        {
            var helperTokens = McapTimelineTokenizeTs(McapTimelineReadText("Tools/foxglove-extensions/unity-cursor-bridge/src/helpers.ts"));
            Assert.True(McapTimelineHasTokenSequence(helperTokens, "export", "const", "DEFAULT_MAX_HZ", "=", "60", ";"));

            var domTokens = McapTimelineTokenizeTs(McapTimelineReadText("Tools/foxglove-extensions/unity-cursor-bridge/src/panel_dom.ts"));
            Assert.True(McapTimelineHasTokenSequence(domTokens, "export", "function", "buildPanelDom"));

            var panelSource = McapTimelineReadText("Tools/foxglove-extensions/unity-cursor-bridge/src/panel.ts");
            var panelTokens = McapTimelineTokenizeTs(panelSource);
            Assert.True(McapTimelineHasTokenSequence(panelTokens, "let", "minIntervalMs", "=", "1000", "/", "state", ".", "maxHz", ";"));
            var maxHzHandlerTokens = McapTimelineSliceTsBlockTokens(
                panelTokens, "panel", ".", "maxHzInput", ".", "addEventListener", "(", "<str>", ",");
            Assert.True(McapTimelineHasNonDeclarationTokenSequence(
                maxHzHandlerTokens, "minIntervalMs", "=", "1000", "/", "state", ".", "maxHz", ";"));

            var renderTokens = McapTimelineSliceTsBlockTokens(panelTokens, "context", ".", "onRender", "=");
            Assert.True(McapTimelineHasTokenSequence(renderTokens, "panel", ".", "replayTime", ".", "textContent", "="));
            Assert.True(McapTimelineHasTokenSequence(
                renderTokens,
                "shouldSendCursor", "(",
                "state", ".", "enabled", ",",
                "currentTime", ",",
                "lastCursorSec", ",",
                "lastCursorNsec", ",",
                "lastSentAtMs", ",",
                "nowMs", ",",
                "minIntervalMs", ",",
                "renderState", ".", "didSeek", "===", "true",
                ")"));
        }

        private static void McapTimelineAssertThrowsMessage(SyntaxNode scope, string exceptionType, string message)
            => Assert.True(scope.DescendantNodes().OfType<ThrowStatementSyntax>().Any(t =>
                t.Expression is ObjectCreationExpressionSyntax creation
                && creation.Type.ToString() == exceptionType
                && creation.ArgumentList != null
                && creation.ArgumentList.Arguments.Count == 1
                && creation.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                && lit.IsKind(SyntaxKind.StringLiteralExpression)
                && lit.Token.ValueText == message));

        private static ClassDeclarationSyntax McapTimelineFindClass(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == name);

        private static bool McapTimelineHasCall(SyntaxNode scope, string expr)
            => scope.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == expr);

        private static bool McapTimelineHasNonDeclarationTokenSequence(IReadOnlyList<string> tokens, params string[] expected)
        {
            for (var i = 0; i <= tokens.Count - expected.Length; i++)
            {
                if (i > 0 && (string.Equals(tokens[i - 1], "let", StringComparison.Ordinal)
                    || string.Equals(tokens[i - 1], "const", StringComparison.Ordinal)
                    || string.Equals(tokens[i - 1], "var", StringComparison.Ordinal)))
                    continue;
                var matched = true;
                for (var j = 0; j < expected.Length; j++)
                {
                    if (!string.Equals(tokens[i + j], expected[j], StringComparison.Ordinal))
                    {
                        matched = false;
                        break;
                    }
                }
                if (matched)
                    return true;
            }
            return false;
        }

        private static bool McapTimelineHasTokenSequence(IReadOnlyList<string> tokens, params string[] expected)
        {
            for (var i = 0; i <= tokens.Count - expected.Length; i++)
            {
                var matched = true;
                for (var j = 0; j < expected.Length; j++)
                {
                    if (!string.Equals(tokens[i + j], expected[j], StringComparison.Ordinal))
                    {
                        matched = false;
                        break;
                    }
                }
                if (matched)
                    return true;
                if (expected.Length > 0 && expected[^1] == ")")
                {
                    var withTrailingComma = expected.Take(expected.Length - 1).Concat(new[] { ",", ")" }).ToArray();
                    if (i <= tokens.Count - withTrailingComma.Length)
                    {
                        var commaMatched = true;
                        for (var j = 0; j < withTrailingComma.Length; j++)
                        {
                            if (!string.Equals(tokens[i + j], withTrailingComma[j], StringComparison.Ordinal))
                            {
                                commaMatched = false;
                                break;
                            }
                        }
                        if (commaMatched)
                            return true;
                    }
                }
            }
            return false;
        }

        private static List<string> McapTimelineTokenizeTs(string source)
        {
            var tokens = new List<string>();
            var i = 0;
            while (i < source.Length)
            {
                var ch = source[i];
                var next = i + 1 < source.Length ? source[i + 1] : '\0';
                if (char.IsWhiteSpace(ch)) { i++; continue; }
                if (ch == '/' && next == '/')
                {
                    while (i < source.Length && source[i] != '\n') i++;
                    continue;
                }
                if (ch == '/' && next == '*')
                {
                    i += 2;
                    while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/')) i++;
                    i += 2;
                    continue;
                }
                if (ch == '"' || ch == '\'' || ch == '`')
                {
                    var quote = ch;
                    i++;
                    while (i < source.Length && source[i] != quote)
                    {
                        if (source[i] == '\\') i++;
                        i++;
                    }
                    i++;
                    tokens.Add("<str>");
                    continue;
                }
                if (char.IsLetterOrDigit(ch) || ch == '_' || ch == '$')
                {
                    var start = i;
                    while (i < source.Length && (char.IsLetterOrDigit(source[i]) || source[i] == '_' || source[i] == '$')) i++;
                    tokens.Add(source.Substring(start, i - start));
                    continue;
                }
                if (i + 2 < source.Length && source.Substring(i, 3) == "===")
                {
                    tokens.Add("===");
                    i += 3;
                    continue;
                }
                tokens.Add(ch.ToString());
                i++;
            }
            return tokens;
        }

        private static List<string> McapTimelineSliceTsBlockTokens(IReadOnlyList<string> tokens, params string[] marker)
        {
            var start = -1;
            for (var i = 0; i <= tokens.Count - marker.Length; i++)
            {
                var matched = true;
                for (var j = 0; j < marker.Length; j++)
                {
                    if (!string.Equals(tokens[i + j], marker[j], StringComparison.Ordinal))
                    {
                        matched = false;
                        break;
                    }
                }
                if (matched) { start = i + marker.Length; break; }
            }
            Assert.True(start >= 0, "Missing TypeScript marker: " + string.Concat(marker));
            var open = -1;
            for (var i = start; i < tokens.Count; i++)
            {
                if (tokens[i] == "{") { open = i; break; }
            }
            Assert.True(open >= 0, "Missing opening brace after: " + string.Concat(marker));
            var depth = 0;
            for (var i = open; i < tokens.Count; i++)
            {
                if (tokens[i] == "{") depth++;
                else if (tokens[i] == "}")
                {
                    depth--;
                    if (depth == 0)
                        return tokens.Skip(open).Take(i - open + 1).ToList();
                }
            }
            throw new InvalidOperationException("Unclosed TypeScript block after: " + string.Concat(marker));
        }

        private static SyntaxNode McapTimelineParse(string relativePath)
            => CSharpSyntaxTree.ParseText(McapTimelineReadText(relativePath)).GetRoot();

        private static string McapTimelineReadText(string relativePath)
        {
            var full = Path.Combine(McapTimelineRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return File.ReadAllText(full);
        }

        private static string McapTimelineFindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || File.Exists(Path.Combine(dir.FullName, ".git"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git")))
                    return dir.FullName;
                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }
    }
}
