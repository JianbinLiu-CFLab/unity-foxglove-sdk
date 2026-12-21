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
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class R2fuSelectorAndGuardStructuralContractTests
    {
        private const string AdapterPackage = "Packages/dev.unity2foxglove.ros2forunity";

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
            Assert.Contains("RepositoryPackagesDirectory", discoveryIds);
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

        [Fact]
        public void SetupDrawerAndProviderIsolationContracts()
        {
            var setupDrawer = ParseTree(AdapterPackage + "/Editor/Ros2ForUnityManagerSetupDrawer.cs", R2fuEditorSymbols);
            Assert.Contains("IFoxRunManagerSetupDrawer", CollectIdentifiers(setupDrawer));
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

            var drawerRegistry = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxRunTransportProviderDrawerRegistry.cs", null);
            Assert.Contains(drawerRegistry.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.Identifier.ValueText == "FoxRunManagerSetupDrawerRegistry"
                    && c.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && c.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));

            var dataTransport = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.DataTransport.cs", null);
            Assert.Contains(dataTransport.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "DrawFoxRunTransportProviderExtensions"
                    && inv.ArgumentList.Arguments.Count == 0);

            var providerDrawer = ParseTree(AdapterPackage + "/Editor/Native/FoxRunR2fuProviderDrawer.cs", R2fuEditorSymbols);
            var providerIds = CollectIdentifiers(providerDrawer);
            foreach (var token in new[]
            {
                "FoxRunRos2CustomTypesupportInspector",
                "DrawCustomTypesupportPreflight",
                "FoxRunRos2SubscriptionDiagnosticsInspector",
                "DrawFoxRunNativeSubscriptionDiagnostics",
            })
            {
                Assert.Contains(token, providerIds);
            }
            AssertMemberAccess(providerDrawer, "FoxRunTransportCapabilities", "Publish");
            AssertMemberAccess(providerDrawer, "FoxRunTransportCapabilities", "Subscribe");
            Assert.Contains(providerDrawer.DescendantNodes().OfType<GenericNameSyntax>(),
                g => g.Identifier.ValueText == "GetComponent"
                    && g.TypeArgumentList.Arguments.Count == 1
                    && g.TypeArgumentList.Arguments[0].ToString() == "FoxRunRos2TransportProvider");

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

        [Fact]
        public void PlayModeGuardAndCleanRestartContracts()
        {
            var guard = ParseTree(AdapterPackage + "/Editor/Ros2ForUnityRuntimePlayModeGuard.cs", R2fuEditorSymbols);
            AssertMemberAccess(guard, "EditorApplication", "playModeStateChanged");
            AssertMemberAccess(guard, "PlayModeStateChange", "ExitingEditMode");
            AssertMemberAccess(guard, "CompilationPipeline", "compilationStarted");
            AssertMemberAccess(guard, "AssemblyReloadEvents", "beforeAssemblyReload");
            var guardIds = CollectIdentifiers(guard);
            Assert.Contains("BindActiveRuntimeForPlayMode", guardIds);
            Assert.Contains("GetRuntimePackageRequiringEditorRestart", guardIds);
            Assert.Contains("CompilationStartedWhileR2fuPlayModeKey", guardIds);
            Assert.Contains(guard.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "EditorApplication.isPlaying" && a.Right.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.Contains(guard.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "HasR2fuNativeDemand" && inv.ArgumentList.Arguments.Count == 0);
            Assert.Contains(guard.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression)
                    && b.Left.ToString() == "status.SelectedRuntime"
                    && b.Right.IsKind(SyntaxKind.NullLiteralExpression));
            var guardStrings = CollectStrings(guard);
            Assert.True(guardStrings.Any(s => s.IndexOf("Restart Unity before entering Play Mode", StringComparison.Ordinal) >= 0));
            Assert.True(guardStrings.Any(s => s.IndexOf("No selected ROS2 For Unity runtime is available", StringComparison.Ordinal) >= 0));
            Assert.True(guardStrings.Any(s => s.IndexOf("native ROS2/RMW DLLs cannot be safely unloaded during Play Mode", StringComparison.Ordinal) >= 0));

            var inspector = ParseTree(AdapterPackage + "/Editor/Ros2ForUnityRuntimeSelectorInspector.cs", R2fuEditorSymbols);
            Assert.Contains("GetRuntimePackageRequiringEditorRestart", CollectIdentifiers(inspector));
            Assert.True(CollectStrings(inspector).Any(s => s.IndexOf("Restart Unity", StringComparison.Ordinal) >= 0));
            Assert.Contains(inspector.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Ros2ForUnityRuntimeSelection.RestartEditor"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "projectDirectory");

            var restart = ParseTree(AdapterPackage + "/Editor/Decomposed/Ros2ForUnityRuntimeSelection/RestartAndEnvironment.cs", R2fuEditorSymbols);
            var restartIds = CollectIdentifiers(restart);
            Assert.Contains("RestartEditorInCleanProcess", restartIds);
            Assert.Contains("ProcessStartInfo", restartIds);
            Assert.Contains("BuildCleanRestartPath", restartIds);
            Assert.Contains(restart.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "UseShellExecute" && a.Right.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.Contains(restart.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "EditorApplication.Exit"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "0");
            Assert.DoesNotContain(restart.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "EditorApplication.OpenProject");

            var csproj = XDocument.Load(RepoPath("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            var includes = csproj.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .ToList();
            Assert.Contains("R2fuActiveRuntimeSelectorValidation.cs", includes);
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
