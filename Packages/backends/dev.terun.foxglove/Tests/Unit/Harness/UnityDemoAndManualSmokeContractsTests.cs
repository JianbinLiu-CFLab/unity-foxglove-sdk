// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, Unity scene YAML, and asmdef JSON contracts for demo runtime and manual smoke scripts.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies structural contracts for FullDemoVisualization runtime scripts, demo scenes,
    /// the DotNetTests asmdef boundary, and manual acceptance smoke scripts.
    /// </summary>
    [Trait("Phase", "140-27")]
    [Trait("Domain", "Harness")]
    public sealed class UnityDemoAndManualSmokeContractsTests
    {
        /// <summary>
        /// Verifies FullDemoVisualization session gating, ResetPose service contract, strict UTF-8
        /// decoding, MouseDragCube input guards, and publisher lookup contracts.
        /// </summary>
        [Fact]
        public void FullDemoRuntimeAndInputContractsHold()
        {
            var setup = ParseTree("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs");
            Assert.Contains(setup.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "runtime"
                    && v.Initializer != null
                    && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("_manager?.Runtime")));
            Assert.Contains(setup.DescendantNodes().OfType<IfStatementSyntax>(),
                i => SyntaxFactory.AreEquivalent(i.Condition, SyntaxFactory.ParseExpression("runtime?.Session == null")));
            Assert.Contains(setup.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_initialized"
                    && a.Right.ToString() == "false");
            var resetPose = setup.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "ResetPose"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                    && m.ReturnType.ToString() == "ResetPoseResponse"
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].Type?.ToString() == "ResetPoseRequest"
                    && m.ParameterList.Parameters[0].Identifier.ValueText == "request");
            Assert.Contains(resetPose.AttributeLists.SelectMany(a => a.Attributes),
                a => a.Name.ToString() == "TerunService");
            Assert.Contains(resetPose.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression != null
                    && SyntaxFactory.AreEquivalent(
                        r.Expression,
                        SyntaxFactory.ParseExpression("new ResetPoseResponse { status = \"error\", reason = \"cube not found\" }")));
            var strictUtf8 = setup.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .First(f => f.Declaration.Type.ToString() == "UTF8Encoding"
                    && f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                    && f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                    && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "StrictUtf8"
                        && v.Initializer != null
                        && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("new UTF8Encoding(false, true)"))));
            Assert.NotNull(strictUtf8);
            Assert.Contains(setup.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "FindFirstObjectByType<FoxgloveSceneCubePublisher>"
                    && i.ArgumentList.Arguments.Count == 0);
            var setupComments = setup.DescendantTrivia(descendIntoTrivia: true)
                .Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                    || t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineCommentTrivia));
            Assert.Contains(setupComments, t => t.ToFullString().Contains("scene cube publisher", StringComparison.OrdinalIgnoreCase));

            var mouseInput = ParseTree("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/MouseDragCube.cs", "ENABLE_INPUT_SYSTEM");
            var mouseLegacy = ParseTree("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/MouseDragCube.cs", "ENABLE_LEGACY_INPUT_MANAGER");
            Assert.Contains(mouseInput.DescendantTrivia(descendIntoTrivia: true)
                .Select(t => t.GetStructure()).OfType<IfDirectiveTriviaSyntax>(),
                d => SyntaxFactory.AreEquivalent(d.Condition, SyntaxFactory.ParseExpression("ENABLE_INPUT_SYSTEM")));
            Assert.Contains(mouseInput.DescendantTrivia(descendIntoTrivia: true)
                .Select(t => t.GetStructure()).OfType<ElifDirectiveTriviaSyntax>(),
                d => SyntaxFactory.AreEquivalent(d.Condition, SyntaxFactory.ParseExpression("ENABLE_LEGACY_INPUT_MANAGER")));
            Assert.Contains(mouseInput.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryReadMouse");
            Assert.Contains(mouseLegacy.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryReadMouse");
            var camField = VerifyMutableInstanceField(mouseInput, "_camera", "Camera", SyntaxKind.PrivateKeyword);
            Assert.Null(camField.Initializer);
            Assert.Contains(mouseInput.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_camera"
                    && a.Right.ToString() == "Camera.main");
            Assert.Contains(mouseInput.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "cam"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "_camera");

            var testLog = ParseTree("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/TestLog.cs");
            var posField = VerifyMutableInstanceField(testLog, "_position2", "Vector3", SyntaxKind.PrivateKeyword);
            Assert.Null(posField.Initializer);
            Assert.Contains(testLog.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "FindFirstObjectByType<FoxgloveSceneCubePublisher>"
                    && i.ArgumentList.Arguments.Count == 0);
        }

        /// <summary>
        /// Verifies live and package demo scenes keep _enableTerunInbound and _disableNormalPublish
        /// enabled, and Unity.FoxgloveSDK.DotNetTests.asmdef keeps its compile boundary.
        /// </summary>
        [Fact]
        public void DemoScenesAndDotNetTestAsmdefContractsHold()
        {
            var liveBlocks = ParseYamlDocuments("Unity2Foxglove/Assets/Scenes/SampleScene.unity");
            var packageBlocks = ParseYamlDocuments("Packages/backends/dev.terun.foxglove/Samples~/FullDemoVisualization/Scenes/FullDemoVisualization.unity");
            Assert.Contains(liveBlocks, b => b.Any(l => l == "  _enableTerunInbound: 1"));
            Assert.Contains(packageBlocks, b => b.Any(l => l == "  _enableTerunInbound: 1"));
            Assert.Contains(liveBlocks, b =>
                b.Any(l => l == "  m_EditorClassIdentifier: Assembly-CSharp::FoxgloveDebugOverlaySmoke")
                && b.Any(l => l == "  _disableNormalPublish: 1"));

            using var doc = JsonDocument.Parse(File.ReadAllText(ResolveFile("Packages/backends/dev.terun.foxglove/Tests/Unity.FoxgloveSDK.DotNetTests.asmdef")));
            var root = doc.RootElement;
            var constraints = root.GetProperty("defineConstraints").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.Equal(new[] { "UNITY2FOXGLOVE_DOTNET_TESTS" }, constraints);
            Assert.False(root.GetProperty("autoReferenced").GetBoolean());
            Assert.True(root.GetProperty("noEngineReferences").GetBoolean());
        }

        /// <summary>
        /// Verifies overlay smoke defaults and missing StartExecutor reflection hook warnings stay
        /// intact under Unity Editor Windows R2FU defines.
        /// </summary>
        [Fact]
        public void OverlaySmokeAndMissingHookGuardContractsHold()
        {
            var overlay = ParseTree("Unity2Foxglove/Assets/Scripts/ManualAcceptance/FoxgloveDebugOverlaySmoke.cs");
            var disableNormal = VerifyMutableInstanceField(overlay, "_disableNormalPublish", "bool", SyntaxKind.PrivateKeyword);
            var disableDecl = Assert.IsType<FieldDeclarationSyntax>(disableNormal.Parent.Parent);
            Assert.Contains(disableDecl.AttributeLists.SelectMany(a => a.Attributes),
                a => a.Name.ToString() == "SerializeField");
            Assert.NotNull(disableNormal.Initializer);
            Assert.True(disableNormal.Initializer.Value.IsKind(SyntaxKind.TrueLiteralExpression));

            var symbols = new[] { "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" };
            var phase110 = ParseTree("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase110StringSmokeBatchAcceptance.cs", symbols);
            var warned110 = VerifyMutableInstanceField(phase110, "_warnedMissingStartExecutor", "bool", SyntaxKind.PrivateKeyword);
            Assert.True(warned110.Initializer == null || warned110.Initializer.Value.IsKind(SyntaxKind.FalseLiteralExpression));
            var literals110 = GatherStringLiterals(phase110);
            Assert.Contains(literals110, s => s.Contains("StartExecutor reflection hook was not found", StringComparison.Ordinal)
                && s.Contains("continuing without explicit executor start", StringComparison.Ordinal));

            var phase127 = ParseTree("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase127R2FURealProjectSmoke.cs", symbols);
            var warned127 = VerifyMutableInstanceField(phase127, "_warnedMissingStartExecutor", "bool", SyntaxKind.PrivateKeyword);
            Assert.True(warned127.Initializer == null || warned127.Initializer.Value.IsKind(SyntaxKind.FalseLiteralExpression));
            var literals127 = GatherStringLiterals(phase127);
            Assert.Contains(literals127, s => s.Contains("StartExecutor reflection hook was not found", StringComparison.Ordinal)
                && s.Contains("continuing without explicit executor start", StringComparison.Ordinal));
            Assert.Contains(literals127, s => s.Contains("UNITY2FOXGLOVE_R2FU_EXECUTOR_STARTED=False", StringComparison.Ordinal));
        }

        /// <summary>
        /// Verifies long-running probe counters, container normalization before indexing, trigger
        /// smoke logging, and context readiness signatures.
        /// </summary>
        [Fact]
        public void ManualProbeCounterAndContextContractsHold()
        {
            var probe = ParseTree("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Terun115FManualProbe.cs");
            var frameField = VerifyMutableInstanceField(probe, "_frameCount", "long", SyntaxKind.PrivateKeyword);
            Assert.Null(frameField.Initializer);
            var update = probe.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "Update"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                    && m.ReturnType.ToString() == "void"
                    && m.ParameterList.Parameters.Count == 0);
            var ensureCall = update.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "EnsureCollections" && i.ArgumentList.Arguments.Count == 0);
            var arrayAccess = update.DescendantNodes().OfType<ElementAccessExpressionSyntax>()
                .First(e => SyntaxFactory.AreEquivalent(e, SyntaxFactory.ParseExpression("sampleArray[0]")));
            Assert.True(ensureCall.SpanStart < arrayAccess.SpanStart);
            Assert.Contains(update.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && SyntaxFactory.AreEquivalent(a.Left, SyntaxFactory.ParseExpression("sampleList[2]"))
                    && SyntaxFactory.AreEquivalent(a.Right, SyntaxFactory.ParseExpression("(float)(_frameCount % 16777216L)")));

            var trigger = ParseTree("Unity2Foxglove/Assets/Scripts/Terun/TerunTriggerTelemetrySmoke.cs");
            var fixedCounter = VerifyMutableInstanceField(trigger, "fixedCounter", "long", SyntaxKind.PublicKeyword);
            Assert.Null(fixedCounter.Initializer);
            Assert.Contains(trigger.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "LogTriggerResult"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                    && m.ReturnType.ToString() == "void");

            var context = ParseTree("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase109Ros2ForUnityContext.cs");
            Assert.Contains(context.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "IsAvailable"
                    && p.Type.ToString() == "bool"
                    && p.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                    && !p.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword)));
            Assert.Contains(context.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryEnsureReady"
                    && m.ReturnType.ToString() == "bool"
                    && m.ParameterList.Parameters.Count == 0
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                    && !m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword)));
        }

        private static VariableDeclaratorSyntax VerifyMutableInstanceField(
            SyntaxNode root,
            string fieldName,
            string expectedType,
            params SyntaxKind[] requiredModifiers)
        {
            var declarator = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == fieldName);
            var decl = Assert.IsType<FieldDeclarationSyntax>(declarator.Parent.Parent);
            Assert.Equal(expectedType, decl.Declaration.Type.ToString());
            Assert.DoesNotContain(decl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.DoesNotContain(decl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.DoesNotContain(decl.Modifiers, m => m.IsKind(SyntaxKind.ConstKeyword));
            foreach (var modifier in requiredModifiers)
                Assert.Contains(decl.Modifiers, m => m.IsKind(modifier));
            return declarator;
        }

        private static string[] GatherStringLiterals(SyntaxNode root)
        {
            return root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToArray();
        }

        private static List<string[]> ParseYamlDocuments(string relativePath)
        {
            var docs = new List<string[]>();
            var current = new List<string>();
            foreach (var line in File.ReadAllLines(ResolveFile(relativePath)))
            {
                if (line.StartsWith("--- ", StringComparison.Ordinal))
                {
                    if (current.Count > 0)
                        docs.Add(current.ToArray());
                    current = new List<string> { line };
                }
                else
                {
                    current.Add(line);
                }
            }
            if (current.Count > 0)
                docs.Add(current.ToArray());
            return docs;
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
