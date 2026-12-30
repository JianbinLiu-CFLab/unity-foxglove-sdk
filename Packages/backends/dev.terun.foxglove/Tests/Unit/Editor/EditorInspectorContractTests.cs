// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Editor
// Purpose: Structural contracts for Unity Editor inspectors, schema evidence settings/hooks, encoding popup mapping, and performance runner budgets.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Editor
{
    public sealed class EditorInspectorContractTests
    {
        private static readonly string[] UnityRuntimeSymbols = { "UNITY_5_3_OR_NEWER" };
        private static readonly string[] UnityEditorSymbols =
        {
            "UNITY_5_3_OR_NEWER",
            "UNITY_EDITOR",
            "UNITY_EDITOR_WIN",
        };

        /// <summary>
        /// Enforces that DrawTerunEncoding maps serialized enum values without using enumValueIndex.
        /// </summary>
        internal static void EnforceTerunEncodingEditorLabelsContract()
        {
            var encodingLabelsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunEncodingEditorLabels.cs");
            var drawMethods = encodingLabelsRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "DrawTerunEncoding"))
                .ToArray();
            Assert.NotEmpty(drawMethods);
            RoslynNegativeContractAssert.AssertNoMemberAccess(drawMethods, "enumValueIndex");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(drawMethods, "enumValueIndex");
        }

        [Fact]
        public void SchemaEvidenceEditorAndManagerRecordingWiringContractsHold()
        {
            var manager = ParseWithSymbols(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.cs",
                UnityRuntimeSymbols);
            var sourceVar = LocateFieldVar(manager, "_identityModeSource");
            var sourceDecl = (FieldDeclarationSyntax)sourceVar.Parent.Parent;
            Assert.Contains(sourceDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.DoesNotContain(sourceDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("SchemaIdentityModeSource", sourceDecl.Declaration.Type.ToString());

            var overrideVar = LocateFieldVar(manager, "_identityModeOverride");
            var overrideDecl = (FieldDeclarationSyntax)overrideVar.Parent.Parent;
            Assert.Contains(overrideDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.DoesNotContain(overrideDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("SchemaIdentityMode", overrideDecl.Declaration.Type.ToString());
            Assert.NotNull(overrideVar.Initializer);
            Assert.Equal("SchemaIdentityMode.Off", overrideVar.Initializer.Value.ToString());
            Assert.Contains(manager.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "EffectiveSchemaIdentityMode"
                     && p.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                     && !p.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));

            var setup = ParseWithSymbols(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Setup.cs",
                UnityRuntimeSymbols);
            var setupRecording = LocateMethod(setup, "SetupRecording");
            Assert.Contains(setupRecording.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Equal("bool", setupRecording.ReturnType.ToString());
            Assert.Contains(setup.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "SchemaEvidenceSidecarWriter.StageSidecar");
            Assert.Contains(setup.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "SchemaEvidenceSidecarWriter.PublishStagedSidecar");
            Assert.Contains(setup.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "EffectiveSchemaIdentityMode");
            Assert.Contains(setup.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.Name.Identifier.ValueText == "ReplayStartHadSchemaMismatch");
            Assert.Contains(GatherLiterals(setup),
                s => s.IndexOf("mixed replay/live data", StringComparison.Ordinal) >= 0);

            var server = ParseWithSymbols(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.cs",
                UnityRuntimeSymbols);
            Assert.Contains(server.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is PrefixUnaryExpressionSyntax notExpr
                     && notExpr.IsKind(SyntaxKind.LogicalNotExpression)
                     && notExpr.Operand.ToString() == "SetupRecording()");

            var codegen = ParseWithSymbols(
                "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunCodeGenerator.cs",
                UnityEditorSymbols);
            Assert.Contains(codegen.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Unity2FoxgloveSchemaEvidencePaths.ResolveTerunOutputDirectory");

            var playHook = ParseWithSymbols(
                "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunManifestPlayModeHook.cs",
                UnityEditorSymbols);
            Assert.Contains(playHook.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TerunCodeGenerator.GenerateManifestFilesOnlyWithResult"
                     && i.ArgumentList.Arguments.Count == 0);
            Assert.Contains(playHook.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Unity2FoxgloveSchemaManifestGenerator.GenerateArtifacts"
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].Expression.ToString() == "refresh.Manifest");

            var aggregateGen = ParseWithSymbols(
                "Packages/backends/dev.terun.foxglove/Editor/SchemaManifest/Unity2FoxgloveSchemaManifestGenerator.cs",
                UnityEditorSymbols);
            Assert.Contains(aggregateGen.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Unity2FoxgloveSchemaEvidencePaths.ResolveUnity2FoxgloveOutputDirectory");

            var mcapEditor = ParseWithSymbols(
                "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.Mcap.cs",
                UnityEditorSymbols);
            var editorLiterals = GatherLiterals(mcapEditor);
            foreach (var expected in new[]
                     {
                         "Schema Evidence (Advanced)",
                         "_identityModeSource",
                         "_identityModeOverride",
                         "Apply Project Defaults",
                         "Refresh Evidence Now",
                         "Edit Project Settings",
                         "Open Current Evidence",
                         "Copy Hash",
                     })
            {
                Assert.Contains(expected, editorLiterals);
            }

            var evidenceSettings = ParseWithSymbols(
                "Packages/backends/dev.terun.foxglove/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidenceSettings.cs",
                UnityEditorSymbols);
            var drawSettings = LocateMethod(evidenceSettings, "DrawSettings");
            Assert.Contains(drawSettings.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "previousMode" && v.Initializer?.Value.ToString() == "DefaultIdentityMode");
            Assert.Contains(drawSettings.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression) && b.Left.ToString() == "mode" && b.Right.ToString() == "previousMode");
            Assert.Contains(drawSettings.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "shouldSave" && a.Right.IsKind(SyntaxKind.TrueLiteralExpression));
            Assert.Contains(drawSettings.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "TryNormalizeAssetsRootCached" && inv.ArgumentList.Arguments.Count == 3);
            Assert.Contains(drawSettings.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "EditorGUILayout.HelpBox"
                       && inv.ArgumentList.Arguments.Count == 2
                       && inv.ArgumentList.Arguments[0].Expression.ToString() == "error"
                       && inv.ArgumentList.Arguments[1].Expression.ToString() == "MessageType.Error");
            Assert.Contains(evidenceSettings.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryNormalizeAssetsRootCached"
                     && m.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && m.Modifiers.Any(SyntaxKind.StaticKeyword)
                     && m.ReturnType.ToString() == "bool");
        }

        [Fact]
        public void ManagerLidarInspectorsEncodingLabelsAndPerformanceBudgetContractsHold()
        {
            EnforceTerunEncodingEditorLabelsContract();

            var mgrEditorTrees = ParseWithPartials(
                "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.cs");
            Assert.Contains(
                mgrEditorTrees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>()),
                m => m.Identifier.ValueText == "DrawTerunServicesSection");
            var onInspectorGui = mgrEditorTrees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Single(m => m.Identifier.ValueText == "OnInspectorGUI");
            var drawCalls = onInspectorGui.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(i => i.Expression.ToString() == "DrawSection"
                            && i.ArgumentList.Arguments.Count >= 1
                            && i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax)
                .ToList();
            var mcapDraw = drawCalls.First(i => ((LiteralExpressionSyntax)i.ArgumentList.Arguments[0].Expression).Token.ValueText == "MCAP Record & Replay");
            var svcDraw = drawCalls.First(i => ((LiteralExpressionSyntax)i.ArgumentList.Arguments[0].Expression).Token.ValueText == "TerunServices");
            var diagDraw = drawCalls.First(i => ((LiteralExpressionSyntax)i.ArgumentList.Arguments[0].Expression).Token.ValueText == "Diagnostics");
            Assert.True(mcapDraw.SpanStart < svcDraw.SpanStart && svcDraw.SpanStart < diagDraw.SpanStart);

            var lidarEditor = ParseWithSymbols(
                "Packages/backends/dev.terun.foxglove/Editor/Sensors/VirtualLidarEditor.cs",
                UnityEditorSymbols);
            foreach (var fieldName in new[]
                     {
                         "_profileSource",
                         "_metadataJson",
                         "_customPixelsPerColumn",
                         "_overrideTIl",
                         "_maxRaycastCommandsPerFixedUpdate"
                     })
            {
                Assert.True(lidarEditor.DescendantNodes().OfType<FieldDeclarationSyntax>()
                    .Any(f => f.Declaration.Type.ToString() == "SerializedProperty"
                              && f.Declaration.Variables.Any(v => v.Identifier.ValueText == fieldName)),
                    "Missing SerializedProperty field: " + fieldName);
            }

            var lidarGui = LocateMethod(lidarEditor, "OnInspectorGUI");
            Assert.True(lidarGui.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "DrawProfileSection" && inv.ArgumentList.Arguments.Count == 0));
            Assert.True(lidarGui.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "DrawTIlSection" && inv.ArgumentList.Arguments.Count == 0));

            var runnerRoot = ParseWithSymbols(
                "Packages/backends/dev.terun.foxglove/Tests/Performance/PerformanceRunner.cs",
                Array.Empty<string>());
            Assert.True(runnerRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                && a.Left.ToString() == "maxGen2Collections"
                && a.Right is ConditionalExpressionSyntax cond
                && cond.Condition.ToString() == "isFull"
                && cond.WhenTrue.ToString() == "50"
                && cond.WhenFalse.ToString() == "10"));
        }

        private static CompilationUnitSyntax ParseWithSymbols(string relativePath, string[] symbols)
            => CSharpSyntaxTree.ParseText(
                File.ReadAllText(RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath)),
                CSharpParseOptions.Default.WithPreprocessorSymbols(symbols)).GetCompilationUnitRoot();

        private static List<CompilationUnitSyntax> ParseWithPartials(string relativePath)
        {
            var full = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var list = new List<CompilationUnitSyntax> { ParseWithSymbols(relativePath, UnityEditorSymbols) };
            var dir = Path.GetDirectoryName(full);
            var stem = Path.GetFileNameWithoutExtension(full);
            if (dir != null)
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.Ordinal))
                    list.Add(ParseWithSymbols(Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/'), UnityEditorSymbols));
            }

            return list;
        }

        private static List<string> GatherLiterals(SyntaxNode root)
        {
            var result = root.DescendantNodes()
                .OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToList();
            result.AddRange(root.DescendantNodes()
                .OfType<InterpolatedStringTextSyntax>()
                .Select(t => t.TextToken.ValueText));
            return result;
        }

        private static MethodDeclarationSyntax LocateMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == name);

        private static VariableDeclaratorSyntax LocateFieldVar(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);
    }
}
