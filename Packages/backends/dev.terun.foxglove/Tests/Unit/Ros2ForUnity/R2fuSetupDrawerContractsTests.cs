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
        public sealed class R2fuSetupDrawerContractsTests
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
        public void SetupDrawerAndProviderIsolationContracts()
        {
            var setupDrawer = ParseTree(AdapterPackage + "/Editor/Ros2ForUnityManagerSetupDrawer.cs", R2fuEditorSymbols);
            Assert.Contains("ITerunManagerSetupDrawer", CollectIdentifiers(setupDrawer));
            var exitCatch = setupDrawer.DescendantNodes().OfType<CatchClauseSyntax>()
                .FirstOrDefault(c => c.Declaration != null
                    && c.Declaration.Type.ToString() == "Exception"
                    && c.Declaration.Identifier.ValueText == "exception"
                    && c.Filter != null);
            Assert.NotNull(exitCatch);
            var exitConjuncts = FlattenTopLevelLogicalAnd(exitCatch.Filter.FilterExpression);
            Assert.Contains(exitConjuncts, expr =>
                expr is PrefixUnaryExpressionSyntax notExpr
                && notExpr.IsKind(SyntaxKind.LogicalNotExpression)
                && UnwrapParentheses(notExpr.Operand) is BinaryExpressionSyntax isExpr
                && isExpr.IsKind(SyntaxKind.IsExpression)
                && isExpr.Left.ToString() == "exception"
                && isExpr.Right.ToString() == "ExitGUIException");
            AssertMemberAccess(setupDrawer, "MessageType", "Warning");

            var drawerRegistry = ParseTree("Packages/backends/dev.terun.foxglove/Editor/Manager/TerunTransportProviderDrawerRegistry.cs", null);
            Assert.Contains(drawerRegistry.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.Identifier.ValueText == "TerunManagerSetupDrawerRegistry"
                    && c.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && c.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));

            var dataTransport = ParseTree("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.DataTransport.cs", null);
            Assert.Contains(dataTransport.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "DrawTerunTransportProviderExtensions"
                    && inv.ArgumentList.Arguments.Count == 0);

            var providerDrawer = ParseTree(AdapterPackage + "/Editor/Native/TerunR2fuProviderDrawer.cs", R2fuEditorSymbols);
            var providerIds = CollectIdentifiers(providerDrawer);
            foreach (var token in new[]
            {
                "TerunRos2CustomTypesupportInspector",
                "DrawCustomTypesupportPreflight",
                "TerunRos2SubscriptionDiagnosticsInspector",
                "DrawTerunNativeSubscriptionDiagnostics",
            })
            {
                Assert.Contains(token, providerIds);
            }
            AssertMemberAccess(providerDrawer, "TerunTransportCapabilities", "Publish");
            AssertMemberAccess(providerDrawer, "TerunTransportCapabilities", "Subscribe");
            Assert.Contains(providerDrawer.DescendantNodes().OfType<GenericNameSyntax>(),
                g => g.Identifier.ValueText == "GetComponent"
                    && g.TypeArgumentList.Arguments.Count == 1
                    && g.TypeArgumentList.Arguments[0].ToString() == "TerunRos2TransportProvider");

            var guard = ParseTree(AdapterPackage + "/Editor/Ros2ForUnityRuntimePlayModeGuard.cs", R2fuEditorSymbols);
            var guardIds = CollectIdentifiers(guard);
            foreach (var token in new[]
            {
                "R2fuProviderId",
                "PublishTransportIdsSerializedProperty",
                "SubscribeTransportIdSerializedProperty",
            })
            {
                Assert.Contains(token, guardIds);
            }

            using (var doc = JsonDocument.Parse(File.ReadAllBytes(RepoPath(AdapterPackage + "/Editor/Unity2Foxglove.Ros2ForUnity.Editor.asmdef"))))
            {
                var root = doc.RootElement;
                var refs = root.GetProperty("references").EnumerateArray().Select(e => e.GetString()).ToList();
                var defines = root.GetProperty("defineConstraints").EnumerateArray().ToList();
                Assert.Contains("Unity.FoxgloveSDK.Editor", refs);
                Assert.Empty(defines);
            }

            var inspector = ParseTree(AdapterPackage + "/Editor/Ros2ForUnityRuntimeSelectorInspector.cs", R2fuEditorSymbols);
            Assert.Contains(inspector.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "EditorGUILayout.Popup"
                    && inv.ArgumentList.Arguments.Count >= 1
                    && IsStringLiteral(inv.ArgumentList.Arguments[0].Expression, "Active Runtime"));
            Assert.Contains(inspector.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "EditorGUI.BeginChangeCheck" && inv.ArgumentList.Arguments.Count == 0);
            Assert.Contains(inspector.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "EditorGUI.EndChangeCheck" && inv.ArgumentList.Arguments.Count == 0);
            AssertMemberAccess(inspector, "EditorApplication", "isPlayingOrWillChangePlaymode");
            Assert.Contains(inspector.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "SwitchAndResolve"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "projectDirectory"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "installed[runtimeIndex]");
            Assert.True(CollectStrings(inspector).Any(s => s.IndexOf("No active runtime", StringComparison.Ordinal) >= 0));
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
