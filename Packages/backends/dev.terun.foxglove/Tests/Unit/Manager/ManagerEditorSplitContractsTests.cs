// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST and XML structural contracts for FoxgloveManagerEditor partial-class split isolation and validation robustness.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Manager
{
    public sealed class ManagerEditorSplitContractsTests
    {
        private const string EditorDir = "Packages/backends/dev.terun.foxglove/Editor/Manager";

        private static readonly string[][] EditorSymbolProfiles =
        {
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_LINUX" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_OSX" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR" },
        };

        private static readonly string[] PartialFiles =
        {
            "FoxgloveManagerEditor.cs",
            "FoxgloveManagerEditor.DataTransport.cs",
            "FoxgloveManagerEditor.PublishData.cs",
            "FoxgloveManagerEditor.SubscribeData.cs",
            "FoxgloveManagerEditor.Mcap.cs",
            "FoxgloveManagerEditor.Diagnostics.cs",
            "FoxgloveManagerEditor.Security.cs",
            "FoxgloveManagerEditor.Helpers.cs",
            "FoxgloveManagerEditor.TerunServices.cs",
        };

        private static readonly string[] ProviderDrawerFiles =
        {
            "Packages/ros2/dev.terun.ros2.bridge/Editor/Ros2BridgeProviderDrawer.cs",
            "Packages/ros2/dev.terun.ros2.native/Editor/Native/TerunR2fuProviderDrawer.cs",
        };

        private static readonly string[] FoldoutFields =
        {
            "_connectionSecurityExpanded",
            "_dataTransportExpanded",
            "_dataTransportPublishExpanded",
            "_dataTransportSubscribeExpanded",
            "_mcapExpanded",
            "_terunServicesExpanded",
            "_schemaEvidenceAdvancedExpanded",
            "_remoteFileAccessExpanded",
            "_diagnosticsExpanded",
        };

        private static readonly string[] SectionMethods =
        {
            "DrawConnectionSecuritySection",
            "DrawDataTransportSection",
            "DrawPublishDataSection",
            "DrawSubscribeDataSection",
            "DrawMcapSection",
            "DrawDiagnosticsSection",
            "DrawTerunServicesSection",
            "DrawRemoteFileAccessSection",
            "DrawSchemaEvidenceSection",
            "DrawSecureWebSocketSection",
        };

        private static readonly string[] BannedProviderIdentifiers =
        {
            "Ros2BridgeTransportProvider",
            "TerunRos2TransportProvider",
            "DrawRos2BridgeSection",
            "DrawR2fuRuntimeSection",
        };

        [Fact]
        public void FoxgloveManagerEditorSplitContracts()
        {
            foreach (var symbols in EditorSymbolProfiles)
            {
                VerifyEditorSplitForProfile(symbols);
            }
        }

        private static void VerifyEditorSplitForProfile(string[] symbols)
        {
            var trees = new Dictionary<string, SyntaxNode>(StringComparer.Ordinal);
            foreach (var file in PartialFiles)
            {
                var relPath = EditorDir + "/" + file;
                Assert.True(File.Exists(RepoPath(relPath)), "Missing partial file: " + relPath);
                trees[file] = ParseTree(relPath, symbols);
            }

            foreach (var pair in trees)
            {
                var file = pair.Key;
                var root = pair.Value;
                var namespaces = root.DescendantNodes().OfType<NamespaceDeclarationSyntax>()
                    .Where(n => n.Name.ToString() == "Unity.FoxgloveSDK.Editor")
                    .ToList();
                Assert.NotEmpty(namespaces);

                var editorClasses = namespaces
                    .SelectMany(n => n.Members.OfType<ClassDeclarationSyntax>())
                    .Where(c => c.Identifier.ValueText == "FoxgloveManagerEditor"
                        && c.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                        && c.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword)))
                    .ToList();
                Assert.Single(editorClasses);

                var usesTransportMode = root.DescendantNodes().OfType<IdentifierNameSyntax>()
                    .Any(id => id.Identifier.ValueText == "FoxgloveTransportMode");
                if (usesTransportMode)
                {
                    var usings = root.DescendantNodes().OfType<UsingDirectiveSyntax>()
                        .Select(u => u.Name.ToString())
                        .ToList();
                    Assert.Contains("Unity.FoxgloveSDK.Transport", usings);
                }

                var codeTokens = CollectActiveAndDisabledTokens(root);
                var identifierTexts = codeTokens.Where(t => t.IsKind(SyntaxKind.IdentifierToken))
                    .Select(t => t.ValueText)
                    .ToList();
                var stringTexts = codeTokens.Where(t => t.IsKind(SyntaxKind.StringLiteralToken)
                        || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    .Select(t => t.ValueText)
                    .ToList();

                var customEditorAttrs = root.DescendantNodes().OfType<AttributeSyntax>()
                    .Where(a =>
                    {
                        var attrName = a.Name.ToString();
                        return attrName == "CustomEditor" || attrName == "CustomEditorAttribute";
                    })
                    .ToList();
                if (file == "FoxgloveManagerEditor.cs")
                {
                    Assert.Single(customEditorAttrs);
                    var arg = Assert.Single(customEditorAttrs[0].ArgumentList.Arguments);
                    Assert.True(arg.Expression is TypeOfExpressionSyntax typeofExpr
                        && typeofExpr.Type.ToString() == "Components.FoxgloveManager");
                }
                else
                {
                    Assert.Empty(customEditorAttrs);
                    Assert.False(
                        identifierTexts.Any(t => t == "CustomEditor" || t == "CustomEditorAttribute"),
                        "CustomEditor token in non-main partial (including disabled branches): " + file);
                }

                var drawerClasses = root.DescendantNodes().OfType<ClassDeclarationSyntax>()
                    .Where(c => c.Identifier.ValueText == "AssetRootDefinitionDrawer")
                    .ToList();
                if (file == "FoxgloveManagerEditor.cs")
                {
                    Assert.Single(drawerClasses);
                }
                else
                {
                    Assert.Empty(drawerClasses);
                    Assert.False(
                        identifierTexts.Any(t => t.IndexOf("AssetRootDefinitionDrawer", StringComparison.Ordinal) >= 0)
                        || stringTexts.Any(s => s.IndexOf("AssetRootDefinitionDrawer", StringComparison.Ordinal) >= 0),
                        "AssetRootDefinitionDrawer reference in non-main partial: " + file);
                }

                foreach (var banned in BannedProviderIdentifiers)
                {
                    Assert.False(
                        identifierTexts.Any(t => t.IndexOf(banned, StringComparison.Ordinal) >= 0),
                        "Banned provider identifier in " + file + ": " + banned);
                    Assert.False(
                        stringTexts.Any(s => s.IndexOf(banned, StringComparison.Ordinal) >= 0),
                        "Banned provider literal in " + file + ": " + banned);
                }
            }

            foreach (var fieldName in FoldoutFields)
            {
                var count = 0;
                foreach (var root in trees.Values)
                {
                    count += root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                        .Where(f => f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                            && f.Declaration.Type is PredefinedTypeSyntax pt
                            && pt.Keyword.IsKind(SyntaxKind.BoolKeyword))
                        .SelectMany(f => f.Declaration.Variables)
                        .Count(v => v.Identifier.ValueText == fieldName);
                }
                Assert.Equal(1, count);
            }

            foreach (var methodName in SectionMethods)
            {
                var count = 0;
                foreach (var root in trees.Values)
                {
                    count += root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                        .Count(m => m.Identifier.ValueText == methodName
                            && m.ReturnType is PredefinedTypeSyntax pt
                            && pt.Keyword.IsKind(SyntaxKind.VoidKeyword));
                }
                Assert.Equal(1, count);
            }

            foreach (var drawerPath in ProviderDrawerFiles)
            {
                Assert.True(File.Exists(RepoPath(drawerPath)), "Missing provider drawer: " + drawerPath);
                var root = ParseTree(drawerPath, symbols);
                var implementsSeam = root.DescendantNodes().OfType<ClassDeclarationSyntax>()
                    .Any(c => c.BaseList != null
                        && c.BaseList.Types.Any(t => t.Type.ToString() == "ITerunTransportProviderDrawer"));
                Assert.True(implementsSeam, "Drawer must implement ITerunTransportProviderDrawer: " + drawerPath);

                var registersDrawer = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression is MemberAccessExpressionSyntax ma
                        && ma.Expression.ToString() == "TerunTransportProviderDrawerRegistry"
                        && ma.Name.Identifier.ValueText == "Register");
                Assert.True(registersDrawer, "Drawer must register via TerunTransportProviderDrawerRegistry.Register: " + drawerPath);
            }
        }

        private static string RepoPath(string relativePath)
            => Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static List<SyntaxToken> CollectActiveAndDisabledTokens(SyntaxNode root)
        {
            var tokens = new List<SyntaxToken>();
            foreach (var token in root.DescendantTokens(descendIntoTrivia: false))
            {
                tokens.Add(token);
            }

            foreach (var trivia in root.DescendantTrivia())
            {
                if (!trivia.IsKind(SyntaxKind.DisabledTextTrivia))
                    continue;
                var lines = trivia.ToString().Split('\n');
                var filtered = new List<string>(lines.Length);
                foreach (var rawLine in lines)
                {
                    var trimmed = rawLine.TrimStart();
                    if (IsPreprocessorDirectiveLine(trimmed))
                        continue;
                    filtered.Add(rawLine);
                }
                foreach (var disabledToken in SyntaxFactory.ParseTokens(string.Join("\n", filtered)))
                {
                    if (disabledToken.IsKind(SyntaxKind.InterpolatedStringToken))
                    {
                        var interpolated = SyntaxFactory.ParseExpression(disabledToken.Text);
                        foreach (var nested in interpolated.DescendantTokens(descendIntoTrivia: false))
                        {
                            tokens.Add(nested);
                        }
                        continue;
                    }
                    tokens.Add(disabledToken);
                }
            }
            return tokens;
        }

        private static bool IsPreprocessorDirectiveLine(string trimmed)
        {
            if (trimmed.Length < 2 || trimmed[0] != '#')
                return false;
            var rest = trimmed.Substring(1).TrimStart();
            string[] directives = { "if", "elif", "else", "endif", "define", "undef", "region", "endregion", "pragma", "warning", "error", "line" };
            foreach (var directive in directives)
            {
                if (!rest.StartsWith(directive, StringComparison.Ordinal))
                    continue;
                if (rest.Length == directive.Length || char.IsWhiteSpace(rest[directive.Length])
                    || rest[directive.Length] == '(' || rest[directive.Length] == '!')
                {
                    return true;
                }
            }
            return false;
        }

        private static SyntaxNode ParseTree(string relativePath, string[] symbols)
        {
            var fullPath = RepoPath(relativePath);
            var options = symbols == null
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(symbols);
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options, path: fullPath);
            var errors = tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
            Assert.Empty(errors);
            return tree.GetRoot();
        }
    }
}
