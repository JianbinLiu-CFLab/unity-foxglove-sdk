// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Transport
{
    [Trait("Domain", "Transport")]
    public sealed class TransportPriorityContractsTests
    {
        [Fact]
        public void TransportBroadcastPriorityContractsHold()
        {

            var iTransport = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Transport/Abstractions/IFoxgloveTransport.cs");
            Assert.Contains(
                iTransport.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "BroadcastDataBinary");
            var wsBackend = ParseCSharp(
                "Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/Decomposed/ManagedWsBackend/ManagedWsBackend.LifecycleAndMessaging.cs");
            var bcastControl = SingleMethod(wsBackend, "BroadcastBinary");
            Assert.Contains(
                bcastControl.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "FramePriority.Control");
            var bcastData = SingleMethod(wsBackend, "BroadcastDataBinary");
            Assert.Contains(
                bcastData.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "FramePriority.Data");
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
