// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class UnityDemoSceneContractsTests
    {
        private const string ReplayAdapterGuid = "745c54bef9ea4071a9b783828520c63d";
        private const string PlaceholderReplayAdapterGuid = "b3d0f1e2a4b5c6d7e8f9a0b1c2d3e4f5";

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

        [Fact]
        public void UnityDemoScenesReferenceCurrentReplayAdapterScriptGuidInMonoBehaviourYamlRecords()
        {
            var repoRoot = LocateBoundaryRepoRoot();
            var scenePaths = new[]
            {
                "Unity2Foxglove/Assets/Scenes/SampleScene.unity",
                "Unity2Foxglove/Assets/Scenes/Phase138_Foxglove_MCAP_Smoke.unity",
            };

            var scriptGuidRegex = new Regex(@"^\s*m_Script:\s*\{[^}]*guid:\s*([0-9a-f]{32})\b", RegexOptions.Multiline | RegexOptions.CultureInvariant);
            foreach (var relPath in scenePaths)
            {
                var yaml = LoadUtf8Text(repoRoot, relPath);
                var documents = Regex.Split(yaml, @"(?m)^--- !u!");
                var monoBehaviourGuids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var doc in documents)
                {
                    if (!Regex.IsMatch(doc, @"(?m)^MonoBehaviour:\s*$"))
                        continue;
                    var match = scriptGuidRegex.Match(doc);
                    if (match.Success)
                        monoBehaviourGuids.Add(match.Groups[1].Value);
                }

                Assert.Contains(ReplayAdapterGuid, monoBehaviourGuids);
                Assert.DoesNotContain(PlaceholderReplayAdapterGuid, monoBehaviourGuids);
            }
        }

        private static string LoadUtf8Text(string repoRoot, string relativePath)
        {
            var fullPath = Path.Combine(repoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected file: " + relativePath);
            return File.ReadAllText(fullPath);
        }

        private static string LocateBoundaryRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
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
