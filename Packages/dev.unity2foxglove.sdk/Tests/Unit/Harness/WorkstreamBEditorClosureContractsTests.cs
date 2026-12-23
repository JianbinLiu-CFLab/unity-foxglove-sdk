// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST contracts for Workstream B Editor selection transactions, inspector diagnostics, scanner fail-closed rules, and build preprocess guards.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies structural contracts for Workstream B interactive selection coordination,
    /// inspector diagnostics, reflection assembly scanning, and build-only link.xml guards.
    /// </summary>
    [Trait("Phase", "Workstream-B")]
    [Trait("Domain", "Editor closure")]
    public sealed class WorkstreamBEditorClosureContractsTests
    {
        /// <summary>
        /// Verifies the interactive selection transaction and coordinator wait for Package Manager
        /// registration, persist terminal status before resolving, and complete explicitly.
        /// </summary>
        [Fact]
        public void InteractiveSelectionTransactionAndCoordinatorContractsHold()
        {
            var transaction = ParseTree("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityCustomTypesupportSelectionTransaction.cs", "UNITY_EDITOR");
            Assert.Contains(transaction.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression != null && r.Expression.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.Contains(transaction.DescendantNodes().OfType<EnumMemberDeclarationSyntax>(),
                e => e.Identifier.ValueText == "ResolvePending");

            var coordinator = ParseTree("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityInteractiveSelectionCoordinator.cs", "UNITY_EDITOR");
            Assert.Contains(coordinator.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                    && a.Left.ToString() == "Events.registeredPackages");
            Assert.Contains(coordinator.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "SessionState.SetString");
            Assert.Contains(coordinator.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Ros2ForUnityCustomTypesupportSelectionTransaction.EvaluateActive");
            Assert.Contains(coordinator.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Ros2ForUnityInteractiveSelectionState.TryRestore");
            Assert.Contains(coordinator.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_lifecycle.MarkTimedOut");
            Assert.Contains(coordinator.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.Name.Identifier.ValueText == "Generation");
            Assert.Contains(coordinator.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables),
                v => v.Identifier.ValueText == "PendingStatusKey");
            Assert.Contains(coordinator.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "Ros2ForUnityInteractiveSelectionCoordinatorCore");
            Assert.Contains(coordinator.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "Retry" && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.InternalKeyword)));
            Assert.Contains(coordinator.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "Complete"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.InternalKeyword))
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                    && m.ReturnType.ToString() == "void"
                    && m.ParameterList.Parameters.Count == 0);

            var cancel = coordinator.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "Cancel"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.InternalKeyword))
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                    && m.ReturnType.ToString() == "void"
                    && m.ParameterList.Parameters.Count == 0);
            var persistCall = cancel.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "PersistPending"
                    && i.ArgumentList.Arguments.Count == 0
                    && !i.Ancestors().OfType<IfStatementSyntax>().Any());
            var resolveCall = cancel.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "Backend.Resolve" && i.ArgumentList.Arguments.Count == 0);
            Assert.True(persistCall.SpanStart < resolveCall.SpanStart);

            var selection = ParseTree("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs", "UNITY_EDITOR");
            Assert.Contains(selection.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "CompleteInteractiveSelection");
        }

        /// <summary>
        /// Verifies inspector notices describe frozen captured Providers and selector inspectors
        /// route errors through ReportSelectorFailure with pending-resolve controls.
        /// </summary>
        [Fact]
        public void InspectorDiagnosticsAndFrozenSessionNoticeContractsHold()
        {
            var publish = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.PublishData.cs");
            var subscribe = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.SubscribeData.cs");
            Assert.Contains(GatherStringLiterals(publish), s => s.Contains("active session retains its captured Provider", StringComparison.Ordinal));
            Assert.Contains(GatherStringLiterals(subscribe), s => s.Contains("active session retains its captured Provider", StringComparison.Ordinal));

            var manager = ParseTree("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityManagerSetupDrawer.cs", "UNITY_EDITOR");
            var custom = ParseTree("Packages/dev.unity2foxglove.ros2forunity/Editor/FoxRunRos2CustomTypesupportInspector.cs", "UNITY_EDITOR");
            var coordinator = ParseTree("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityInteractiveSelectionCoordinator.cs", "UNITY_EDITOR");
            Assert.Contains(manager.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith("ReportSelectorFailure", StringComparison.Ordinal));
            Assert.Contains(custom.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith("ReportSelectorFailure", StringComparison.Ordinal));
            Assert.Contains(custom.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith("DrawPendingResolveControls", StringComparison.Ordinal));
            Assert.Contains(coordinator.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "DrawPendingResolveControls");
        }

        /// <summary>
        /// Verifies FoxrunAssemblyScanner keys cache identity on ModuleVersionId and only permits
        /// ignoring ReflectionTypeLoadException when the scan completed.
        /// </summary>
        [Fact]
        public void AssemblyScannerFailClosedContractsHold()
        {
            var scanner = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunAssemblyScanner.cs");
            Assert.Contains(scanner.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.Name.Identifier.ValueText == "ModuleVersionId");
            Assert.Contains(scanner.DescendantNodes().OfType<IfStatementSyntax>(),
                i => SyntaxFactory.AreEquivalent(
                    i.Condition,
                    SyntaxFactory.ParseExpression("ignoreReflectionTypeLoadExceptions && complete")));
        }

        /// <summary>
        /// Verifies build-only link.xml ownership guards, OpenH264 auto-install platform gating,
        /// and batch selection manifest restoration contracts.
        /// </summary>
        [Fact]
        public void BuildPreprocessOpenH264AndBatchSelectionContractsHold()
        {
            var build = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunBuildPreprocess.cs");
            var buildClass = build.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "FoxrunBuildPreprocess");
            Assert.Contains(buildClass.AttributeLists.SelectMany(a => a.Attributes),
                a => a.Name.ToString() == "InitializeOnLoad");
            Assert.Contains(build.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "GeneratedLinkMarker");
            Assert.Contains(build.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "MonitorBuildLifecycle");
            Assert.Contains(build.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "IsOwnedGeneratedLinkXml");
            Assert.Contains(build.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "BuildPipeline.isBuildingPlayer");

            var preprocess = build.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "OnPreprocessBuild"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                    && m.ReturnType.ToString() == "void");
            var activeAssign = preprocess.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .First(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_buildWasActive"
                    && a.Right.IsKind(SyntaxKind.TrueLiteralExpression));
            var cleanupCall = preprocess.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "RemoveStaleGeneratedLinkXmlAtStartup" && i.ArgumentList.Arguments.Count == 0);
            Assert.True(activeAssign.SpanStart < cleanupCall.SpanStart);

            var installer = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264OfficialBinaryInstaller.cs");
            Assert.Contains(installer.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "IsAutomaticInstallSupported"
                    && p.Type.ToString() == "bool"
                    && p.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                    && p.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword)));

            var cameraSections = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.Sections.cs");
            Assert.Contains(cameraSections.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "EditorGUI.DisabledScope"
                    && o.ArgumentList != null
                    && o.ArgumentList.Arguments.Count == 1
                    && SyntaxFactory.AreEquivalent(
                        o.ArgumentList.Arguments[0].Expression,
                        SyntaxFactory.ParseExpression("!OpenH264OfficialBinaryInstaller.IsAutomaticInstallSupported")));

            var batch = ParseTree("Packages/dev.unity2foxglove.ros2forunity/Editor/Phase181Ros2RuntimeBatchSelection.cs", "UNITY_EDITOR");
            Assert.Contains(batch.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "Ros2ForUnityInteractiveSelectionCoordinatorCore");
            Assert.Contains(batch.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "Ros2ForUnitySelectionLifecycleDefaults.ResolveTimeout");
            var restore = batch.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "RestoreOriginalManifestBeforeFailure");
            Assert.Contains(restore.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith(".RestoreManifest", StringComparison.Ordinal));
            var fail = batch.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "FailAndExit");
            var restoreCall = fail.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(i => i.Expression.ToString() == "RestoreOriginalManifestBeforeFailure"
                    && i.ArgumentList.Arguments.Count == 0);
            var clearCall = fail.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(i => i.Expression.ToString() == "ClearPendingSelection"
                    && i.ArgumentList.Arguments.Count == 0);
            var exitCall = fail.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(i => i.Expression.ToString() == "EditorApplication.Exit"
                    && i.ArgumentList.Arguments.Count == 1);
            Assert.True(restoreCall.SpanStart < clearCall.SpanStart);
            Assert.True(clearCall.SpanStart < exitCall.SpanStart);
            Assert.Contains(batch.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression)
                    && SyntaxFactory.AreEquivalent(
                        b,
                        SyntaxFactory.ParseExpression("selection.Code != Ros2ForUnityCustomTypesupportSelectionCode.ResolvePending")));
        }

        private static string[] GatherStringLiterals(SyntaxNode root)
        {
            return root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToArray();
        }

        private static CompilationUnitSyntax ParseTree(string relativePath, params string[] preprocessorSymbols)
        {
            var text = File.ReadAllText(ResolveFile(relativePath));
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(text, options).GetCompilationUnitRoot();
        }

        private static string ResolveFile(string relativePath)
        {
            var explicitRoot = Environment.GetEnvironmentVariable("UNITY2FOXGLOVE_REPO_ROOT");
            var dir = !string.IsNullOrWhiteSpace(explicitRoot)
                ? new DirectoryInfo(Path.GetFullPath(explicitRoot))
                : new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git"))
                    || File.Exists(Path.Combine(dir.FullName, ".git")))
                {
                    return Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                }

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root for " + relativePath);
        }
    }
}
