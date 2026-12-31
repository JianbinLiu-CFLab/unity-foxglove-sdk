// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Tests;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    [Trait("Domain", "Protocol")]
    public sealed class BinaryEncodingContractsTests
    {
        [Fact]
        public void BinaryEncodingEncodingAndGuardContractsHold()
        {
            var bin = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Protocol/BinaryEncoding.cs");
            var binFields = bin.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .Select(v => v.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("JsonEncodingBytes", binFields);
            Assert.Contains("ProtobufEncodingBytes", binFields);

            var binMethods = bin.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Select(m => m.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("GetCachedServiceEncodingBytes", binMethods);
            Assert.Contains("WriteU32LEUnchecked", binMethods);
            Assert.Contains("WriteU64LEUnchecked", binMethods);

            var encodeSvcResp = SingleMethod(bin, "EncodeServerServiceCallResponse");
            Assert.Contains(
                encodeSvcResp.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "GetCachedServiceEncodingBytes"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "encoding");
            Assert.Contains(
                encodeSvcResp.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "WriteU32LEUnchecked");

            var encodeFetchSuccess = SingleMethod(bin, "EncodeFetchAssetResponseSuccess");
            Assert.Contains(
                encodeFetchSuccess.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "WriteU32LEUnchecked"
                    && i.ArgumentList.Arguments.Count == 3
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "frame"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "6"
                    && i.ArgumentList.Arguments[2].Expression.ToString() == "0u");

            Assert.Contains(
                bin.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.GreaterThanExpression) && b.ToString() == "encodingLength > int.MaxValue");
            var playbackDecode = SingleMethod(bin, "TryDecodePlaybackControlRequest");
            var capGuard = playbackDecode.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(s => s.Condition.ToString() == "idLen > MaxPlaybackRequestIdBytes"
                    && s.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>()
                        .Any(r => r.Expression?.IsKind(SyntaxKind.FalseLiteralExpression) == true));
            var maxIntGuard = playbackDecode.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(s => s.Condition.ToString() == "idLen > int.MaxValue"
                    && s.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>()
                        .Any(r => r.Expression?.IsKind(SyntaxKind.FalseLiteralExpression) == true));
            var idLenCast = playbackDecode.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == "idLenInt" && v.Initializer?.Value.ToString() == "(int)idLen");
            Assert.True(capGuard.SpanStart < idLenCast.SpanStart);
            Assert.True(maxIntGuard.SpanStart < idLenCast.SpanStart);

            var binEncRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Protocol/BinaryEncoding.cs");
            var fetchSuccess = binEncRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "EncodeFetchAssetResponseSuccess"))
                .ToArray();
            Assert.NotEmpty(fetchSuccess);
            foreach (var m in fetchSuccess)
            {
                var zeroAssigns = m.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                    .Where(a => a.Left is ElementAccessExpressionSyntax ea
                                && string.Equals(ea.Expression.ToString(), "frame", StringComparison.Ordinal)
                                && string.Equals(a.Right.ToString(), "0", StringComparison.Ordinal))
                    .Select(a => ((ElementAccessExpressionSyntax)a.Left).ArgumentList.Arguments.FirstOrDefault()?.Expression.ToString())
                    .ToHashSet(StringComparer.Ordinal);
                Assert.False(
                    zeroAssigns.Contains("6") && zeroAssigns.Contains("7") && zeroAssigns.Contains("8") && zeroAssigns.Contains("9"),
                    "EncodeFetchAssetResponseSuccess must use WriteU32LE instead of manual zeroing of frame[6..9].");
            }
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
