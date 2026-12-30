// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST and asmdef structural contracts for the R2FU active runtime selector, setup drawer, and Play Mode guard.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

using Unity.FoxgloveSDK.UnitTests.Harness;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
        public sealed class R2fuRuntimeSelectorContractsTests
    {
        private const string AdapterPackage = "Packages/ros2/dev.terun.ros2.native";

        private static readonly string[] R2fuEditorSymbols =
        {
            "UNITY_5_3_OR_NEWER",
            "UNITY_EDITOR",
            "UNITY_EDITOR_WIN",
            "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
        };

        [Fact]
        public void RuntimeSelectionAndDefineInstallerContracts()
        {
            var selection = ParseTree(AdapterPackage + "/Editor/Ros2ForUnityRuntimeSelection.cs", R2fuEditorSymbols);
            var discovery = ParseTree(AdapterPackage + "/Editor/Decomposed/Ros2ForUnityRuntimeSelection/Discovery.cs", R2fuEditorSymbols);
            var manifest = ParseTree(AdapterPackage + "/Editor/Decomposed/Ros2ForUnityRuntimeSelection/Manifest.cs", R2fuEditorSymbols);
            var session = ParseTree(AdapterPackage + "/Editor/Decomposed/Ros2ForUnityRuntimeSelection/SessionAndCommunication.cs", R2fuEditorSymbols);
            var selectionIds = CollectIdentifiers(selection);
            var discoveryIds = CollectIdentifiers(discovery);
            var manifestIds = CollectIdentifiers(manifest);
            var sessionIds = CollectIdentifiers(session);
            Assert.Contains("RuntimePackagePrefix", selectionIds);
            Assert.Contains("DiscoverCandidateRuntimes", discoveryIds);
            Assert.Contains("Ros2ForUnityRepositoryPackages", discoveryIds);
            Assert.Contains("BuildRuntimePackageReference", manifestIds);
            Assert.Contains("GetRelativePath", manifestIds);
            Assert.Contains("SplitPathParts", manifestIds);
            Assert.Contains("ReadManifestRuntimePackages", discoveryIds);
            Assert.Contains("ActiveRuntimePackage", selectionIds);
            Assert.Contains("SwitchActiveRuntimePackage", selectionIds);
            Assert.Contains("RemoveRuntimePackageDependencies", manifestIds);
            Assert.Contains("AddRuntimePackageDependency", manifestIds);
            Assert.Contains("SessionRuntimeKey", sessionIds);
            Assert.Contains("SessionState", sessionIds);
            Assert.Contains(manifest.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "GetRelativePath"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "projectPackagesDirectory"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "runtimePackageDirectory");
            Assert.Contains(selection.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Client.Resolve"
                    && inv.ArgumentList.Arguments.Count == 0);

            var installer = ParseTree(AdapterPackage + "/Editor/Ros2ForUnityRuntimeDefineInstaller.cs", R2fuEditorSymbols);
            Assert.Contains(installer.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Ros2ForUnityRuntimeSelection.GetStatus"
                    && inv.ArgumentList.Arguments.Count == 0);
            Assert.Contains(installer.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "EnsureSymbol"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "parts"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "Ros2ForUnityRuntimeSelection.BaseCompileSymbol");
            Assert.Contains(installer.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "RemoveSymbol"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "parts"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "Ros2ForUnityRuntimeSelection.BaseCompileSymbol");
        }

        private static void AssertMemberAccess(SyntaxNode root, string target, string member)
        {
            Assert.Contains(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.Expression.ToString() == target && ma.Name.Identifier.ValueText == member);
        }

        private static List<ExpressionSyntax> FlattenTopLevelLogicalAnd(ExpressionSyntax expr)
        {
            var result = new List<ExpressionSyntax>();
            var stack = new Stack<ExpressionSyntax>();
            stack.Push(expr);
            while (stack.Count > 0)
            {
                var cur = UnwrapParentheses(stack.Pop());
                if (cur is BinaryExpressionSyntax bin && bin.IsKind(SyntaxKind.LogicalAndExpression))
                {
                    stack.Push(bin.Right);
                    stack.Push(bin.Left);
                }
                else
                {
                    result.Add(cur);
                }
            }

            return result;
        }

        private static ExpressionSyntax UnwrapParentheses(ExpressionSyntax expr)
        {
            while (expr is ParenthesizedExpressionSyntax paren)
            {
                expr = paren.Expression;
            }

            return expr;
        }

        private static bool IsStringLiteral(ExpressionSyntax expr, string expected)
            => expr is LiteralExpressionSyntax lit
                && lit.IsKind(SyntaxKind.StringLiteralExpression)
                && lit.Token.ValueText == expected;

        private static HashSet<string> CollectIdentifiers(SyntaxNode root)
            => new HashSet<string>(
                root.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken)).Select(t => t.ValueText),
                StringComparer.Ordinal);

        private static List<string> CollectStrings(SyntaxNode root)
            => root.DescendantTokens()
                .Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                .Select(t => t.ValueText)
                .ToList();

        private static string RepoPath(string relativePath)
            => Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static SyntaxNode ParseTree(string relativePath, string[] symbols)
        {
            var fullPath = RepoPath(relativePath);
            var options = symbols == null
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(symbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options, path: fullPath).GetRoot();
        }

    }
}
