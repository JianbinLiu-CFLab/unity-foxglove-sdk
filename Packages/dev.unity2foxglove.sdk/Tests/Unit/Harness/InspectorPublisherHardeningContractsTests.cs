// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST contracts for Phase 140-22 editor async checks, replay preflight workers, and inspector caches.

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
    /// Verifies structural contracts for non-blocking editor executable checks, MCAP replay
    /// preflight background workers, schema evidence actions, and editor caches.
    /// </summary>
    [Trait("Phase", "140-22")]
    [Trait("Domain", "Harness")]
    public sealed class InspectorPublisherHardeningContractsTests
    {
        /// <summary>
        /// Verifies FoxgloveCameraPublisherEditor runs executable probes asynchronously, guards
        /// delayed browse callbacks and install windows, and resets cached tasks on disable.
        /// </summary>
        [Fact]
        public void CameraPublisherEditorAsyncAndBrowseContractsHold()
        {
            var paths = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.Paths.cs");
            var startFfmpeg = FindMethod(paths, "StartFfmpegCheck");
            Assert.Contains(startFfmpeg.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Task.Run"
                    && i.ArgumentList.Arguments.Any(a => a.Expression is ParenthesizedLambdaExpressionSyntax l
                        && l.ToString().Contains("FfmpegExecutableCheck.Check", StringComparison.Ordinal)));
            Assert.Contains(startFfmpeg.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                    && a.Left.ToString() == "EditorApplication.update"
                    && a.Right.ToString() == "CompleteFfmpegCheckIfReady");

            var startOpenH264 = FindMethod(paths, "StartOpenH264Check");
            Assert.Contains(startOpenH264.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Task.Run"
                    && i.ArgumentList.Arguments.Any(a => a.Expression is ParenthesizedLambdaExpressionSyntax l
                        && l.ToString().Contains("OpenH264ExecutableCheck.Check", StringComparison.Ordinal)));
            Assert.Contains(startOpenH264.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                    && a.Left.ToString() == "EditorApplication.update"
                    && a.Right.ToString() == "CompleteOpenH264CheckIfReady");

            var scheduleBrowse = FindMethod(paths, "ScheduleBrowsePath");
            Assert.Contains(scheduleBrowse.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                    && a.Left.ToString() == "EditorApplication.delayCall");
            Assert.Contains(scheduleBrowse.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression)
                    && SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("serializedObject.targetObject == null")));

            var windows = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.Windows.cs");
            Assert.Contains(windows.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "windowStillAlive"
                    && v.Initializer != null
                    && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("this != null")));

            var sections = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.Sections.cs");
            Assert.Contains(sections.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "StartOpenH264Check"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "installedHelperPath"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "installedDllPath");
            Assert.Contains(paths.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ScheduleBrowsePath");

            var editor = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            var onDisable = FindMethod(editor, "OnDisable");
            Assert.Contains(onDisable.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_openH264CheckTask"
                    && a.Right.IsKind(SyntaxKind.NullLiteralExpression));
            Assert.Contains(editor.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "BuildCameraOutputModeLabels" && i.ArgumentList.Arguments.Count == 0);
            Assert.Contains(editor.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "CameraVideoOutputProfile.ForMode");
        }

        /// <summary>
        /// Verifies MCAP replay preflight drawers run workers asynchronously with assembly-reload
        /// cleanup and schema evidence opening reports errors cleanly.
        /// </summary>
        [Fact]
        public void McapPreflightAndEvidenceEditorContractsHold()
        {
            var preflight = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Manager/McapReplayPreflightDrawer.cs");
            Assert.Contains(preflight.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Task.Run"
                    && i.ArgumentList.Arguments.Any(a => a.ToString().Contains("AnalyzeReplayMcapWorker", StringComparison.Ordinal)));
            Assert.Contains(preflight.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                    && a.Left.ToString() == "EditorApplication.update"
                    && a.Right.ToString() == "CompleteAnalyzeReplayMcapIfReady");
            Assert.Contains(preflight.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                    && a.Left.ToString() == "AssemblyReloadEvents.beforeAssemblyReload"
                    && a.Right.ToString() == "CancelPendingWork");
            Assert.Contains(preflight.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                    && a.Left.ToString() == "EditorApplication.update"
                    && a.Right.ToString() == "CompleteFindLatestRecordingIfReady");
            Assert.Contains(preflight.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Task.Run"
                    && i.ArgumentList.Arguments.Any(a => a.ToString().Contains("FindLatestReadableRecordingWorker", StringComparison.Ordinal)));
            Assert.Contains(preflight.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                    && a.Left.ToString() == "EditorApplication.update"
                    && a.Right.ToString() == "CompleteFindLatestRecordingIfReady");

            var preflightLiterals = GatherStringLiterals(preflight);
            Assert.Contains(preflightLiterals, s => s.Contains("Analyzing replay file", StringComparison.Ordinal));
            Assert.Contains(preflightLiterals, s => s.Contains("Searching latest readable recording", StringComparison.Ordinal));
            var findLatest = FindMethod(preflight, "FindLatestReadableRecordingWorker");
            Assert.Contains(findLatest.DescendantNodes().OfType<CatchClauseSyntax>(),
                c => c.Declaration?.Type.ToString() == "Exception" && c.Declaration.Identifier.ValueText == "ex");
            Assert.Contains(GatherStringLiterals(findLatest), s => s.Contains("Skipping unreadable MCAP", StringComparison.Ordinal));

            var mcap = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Mcap.cs");
            var openEvidence = FindMethod(mcap, "OpenCurrentEvidenceRoot");
            Assert.Contains(mcap.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "OpenCurrentEvidenceRoot" && i.ArgumentList.Arguments.Count == 0);
            Assert.Contains(openEvidence.DescendantNodes().OfType<CatchClauseSyntax>(),
                c => c.Declaration?.Type.ToString() == "System.Exception" && c.Declaration.Identifier.ValueText == "ex");
            Assert.Contains(GatherStringLiterals(openEvidence), s => s.Contains("Failed to open current schema evidence", StringComparison.Ordinal));
        }

        /// <summary>
        /// Verifies FoxgloveManagerEditor keeps Root CA caching, distributor restart on edit-mode
        /// return, instance-scoped security foldout state, and camera info type caching.
        /// </summary>
        [Fact]
        public void ManagerRootCaAndCameraInfoCacheContractsHold()
        {
            var manager = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");
            VerifyField(manager, "_cachedRootCaFingerprintPath", "string", isStatic: false);
            FindMethod(manager, "GetCachedRootCaFingerprint");
            VerifyField(manager, "_lastRootCaDistributorPath", "string", isStatic: true);
            FindMethod(manager, "RestartEditorRootCaDistributorIfPossible");
            Assert.Contains(manager.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "PlayModeStateChange.EnteredEditMode");
            VerifyField(manager, "_connectionSecurityExpanded", "bool", isStatic: false);

            var cameraInfo = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraInfoPublisherEditor.cs");
            Assert.Contains(cameraInfo.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression is MemberAccessExpressionSyntax ma
                    && ma.Name.Identifier.ValueText == "TryGetValue"
                    && i.ArgumentList.Arguments.Count >= 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "typeName");
        }

        private static void VerifyField(SyntaxNode root, string fieldName, string expectedType, bool isStatic)
        {
            var declarator = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == fieldName);
            var decl = Assert.IsType<FieldDeclarationSyntax>(declarator.Parent.Parent);
            Assert.Equal(expectedType, decl.Declaration.Type.ToString());
            Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Equal(isStatic, decl.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string methodName)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == methodName);
        }

        private static string[] GatherStringLiterals(SyntaxNode root)
        {
            return root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToArray();
        }

        private static CompilationUnitSyntax ParseTree(string relativePath)
        {
            var text = File.ReadAllText(ResolveFile(relativePath));
            return CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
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
