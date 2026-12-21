// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST and XML structural contracts for FoxgloveManagerEditor partial-class split isolation and validation robustness.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class EditorSplitAndValidationRobustnessStructuralContractTests
    {
        private const string EditorDir = "Packages/dev.unity2foxglove.sdk/Editor/Manager";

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
            "FoxgloveManagerEditor.FoxServices.cs",
        };

        private static readonly string[] ProviderDrawerFiles =
        {
            "Packages/dev.unity2foxglove.ros2bridge/Editor/Ros2BridgeProviderDrawer.cs",
            "Packages/dev.unity2foxglove.ros2forunity/Editor/Native/FoxRunR2fuProviderDrawer.cs",
        };

        private static readonly string[] FoldoutFields =
        {
            "_connectionSecurityExpanded",
            "_dataTransportExpanded",
            "_dataTransportPublishExpanded",
            "_dataTransportSubscribeExpanded",
            "_mcapExpanded",
            "_foxServicesExpanded",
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
            "DrawFoxServicesSection",
            "DrawRemoteFileAccessSection",
            "DrawSchemaEvidenceSection",
            "DrawSecureWebSocketSection",
        };

        private static readonly string[] BannedProviderIdentifiers =
        {
            "Ros2BridgeTransportProvider",
            "FoxRunRos2TransportProvider",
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
                        && c.BaseList.Types.Any(t => t.Type.ToString() == "IFoxRunTransportProviderDrawer"));
                Assert.True(implementsSeam, "Drawer must implement IFoxRunTransportProviderDrawer: " + drawerPath);

                var registersDrawer = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression is MemberAccessExpressionSyntax ma
                        && ma.Expression.ToString() == "FoxRunTransportProviderDrawerRegistry"
                        && ma.Name.Identifier.ValueText == "Register");
                Assert.True(registersDrawer, "Drawer must register via FoxRunTransportProviderDrawerRegistry.Register: " + drawerPath);
            }
        }

        [Fact]
        public void ValidationRobustnessContracts()
        {
            var p134_2 = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase134_2Validation.cs", null);
            var getWireInit = RequireLocalInitializer(p134_2, "getWireIndex");
            Assert.True(IsOrdinalIndexOfCall(getWireInit, "parameterStore", "GetWireParameters", null));
            var lockInit = Assert.IsType<ConditionalExpressionSyntax>(RequireLocalInitializer(p134_2, "lockIndex"));
            Assert.True(IsNonNegativeCheck(lockInit.Condition, "getWireIndex"));
            Assert.True(IsOrdinalIndexOfCall(lockInit.WhenTrue, "parameterStore", "lock (_lock)", "getWireIndex"));
            Assert.True(IsMinusOne(lockInit.WhenFalse));
            Assert.Contains(p134_2.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.LogicalAndExpression)
                    && IsNonNegativeCheck(b.Left, "foreachIndex")
                    && IsNonNegativeCheck(b.Right, "lockIndex"));

            var p134_14 = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase134_14Validation.cs", null);
            var tryEncodeInit = Assert.IsType<ConditionalExpressionSyntax>(RequireLocalInitializer(p134_14, "tryEncodeIndex"));
            Assert.True(tryEncodeInit.Condition is BinaryExpressionSyntax notNull
                && notNull.IsKind(SyntaxKind.NotEqualsExpression)
                && notNull.Left.ToString() == "tryEncode"
                && notNull.Right.IsKind(SyntaxKind.NullLiteralExpression));
            Assert.Equal("tryEncode.SpanStart", tryEncodeInit.WhenTrue.ToString());
            Assert.True(IsMinusOne(tryEncodeInit.WhenFalse));
            Assert.True(IsMinusOne(RequireLocalInitializer(p134_14, "validateIndex")));
            Assert.Equal("int.MaxValue", RequireLocalInitializer(p134_14, "buildIndex").ToString());
            Assert.Contains(p134_14.DescendantNodes().OfType<IfStatementSyntax>(),
                s => IsNonNegativeCheck(s.Condition, "tryEncodeIndex"));

            var p137f = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase137FValidation.cs", null);
            var detachInit = Assert.IsType<ConditionalExpressionSyntax>(RequireLocalInitializer(p137f, "detachRollback"));
            Assert.True(IsNonNegativeCheck(detachInit.Condition, "catchIndex"));
            Assert.True(IsMinusOne(detachInit.WhenFalse));

            var p134_35 = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase134_35Validation.cs", null);
            var p134_35FindRoot = RequireMethod(p134_35, "FindRepoRoot");
            Assert.Contains(p134_35FindRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Phase16Validation.FindRepoRoot");
            var scriptsDirChecks = p134_35.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(i => i.Expression.ToString() == "Directory.Exists"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression is InvocationExpressionSyntax combine
                    && combine.Expression.ToString() == "Path.Combine"
                    && combine.ArgumentList.Arguments.Count == 2
                    && combine.ArgumentList.Arguments[0].Expression.ToString() == "dir.FullName"
                    && IsStringLiteral(combine.ArgumentList.Arguments[1].Expression, "Scripts"))
                .ToList();
            Assert.Empty(scriptsDirChecks);

            var p137 = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase137Validation.cs", null);
            var directTypeGetTypes = p137.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(i =>
                {
                    var callee = i.Expression.ToString();
                    return (callee == "Type.GetType"
                            || callee == "System.Type.GetType"
                            || callee == "global::System.Type.GetType")
                        && i.ArgumentList.Arguments.Count == 1;
                })
                .ToList();
            Assert.Empty(directTypeGetTypes);
            Assert.Contains(p137.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Check"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression is BinaryExpressionSyntax b
                    && b.IsKind(SyntaxKind.NotEqualsExpression)
                    && b.Left.ToString() == "repoRoot"
                    && b.Right.IsKind(SyntaxKind.NullLiteralExpression)
                    && IsStringLiteral(i.ArgumentList.Arguments[1].Expression, "137-0: repository root located"));
            Assert.Contains(p137.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Check"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression is InvocationExpressionSyntax existsCall
                    && existsCall.Expression.ToString() == "File.Exists"
                    && existsCall.ArgumentList.Arguments.Count == 1
                    && existsCall.ArgumentList.Arguments[0].Expression.ToString() == "csprojPath"
                    && IsStringLiteral(i.ArgumentList.Arguments[1].Expression, "137-9: runtime validation csproj exists"));
            Assert.Contains(p137.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "AppDomain.CurrentDomain.GetAssemblies");
            Assert.Contains(p137.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "assembly.GetType"
                    && i.ArgumentList.Arguments.Count == 3
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "typeName"
                    && i.ArgumentList.Arguments[1].NameColon != null
                    && i.ArgumentList.Arguments[1].NameColon.Name.Identifier.ValueText == "throwOnError"
                    && i.ArgumentList.Arguments[1].Expression.IsKind(SyntaxKind.FalseLiteralExpression)
                    && i.ArgumentList.Arguments[2].NameColon != null
                    && i.ArgumentList.Arguments[2].NameColon.Name.Identifier.ValueText == "ignoreCase"
                    && i.ArgumentList.Arguments[2].Expression.IsKind(SyntaxKind.FalseLiteralExpression));

            var p137c = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase137CValidation.cs", null);
            var p137cRepoPath = RequireMethod(p137c, "RepoPath");
            Assert.True(p137cRepoPath.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                && p137cRepoPath.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                && p137cRepoPath.ReturnType is PredefinedTypeSyntax ret
                && ret.Keyword.IsKind(SyntaxKind.StringKeyword)
                && p137cRepoPath.ParameterList.Parameters.Count == 1
                && p137cRepoPath.ParameterList.Parameters[0].Identifier.ValueText == "relativePath");
            Assert.Contains(p137cRepoPath.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Phase16Validation.FindRepoRoot");
            Assert.Contains(p137c.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Check"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression is InvocationExpressionSyntax existsCall
                    && existsCall.Expression.ToString() == "File.Exists"
                    && existsCall.ArgumentList.Arguments.Count == 1
                    && existsCall.ArgumentList.Arguments[0].Expression.ToString() == "entryPath"
                    && IsStringLiteral(i.ArgumentList.Arguments[1].Expression, "137C-7: FoxgloveSourceEmitter entry source exists"));

            var p137g = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase137GValidation.cs", null);
            Assert.Contains(p137g.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is BinaryExpressionSyntax b
                    && b.IsKind(SyntaxKind.EqualsExpression)
                    && b.Left.ToString() == "repoRoot"
                    && b.Right.IsKind(SyntaxKind.NullLiteralExpression)
                    && s.Statement.DescendantNodesAndSelf().OfType<ThrowStatementSyntax>()
                        .Any(t => t.Expression is ObjectCreationExpressionSyntax oc
                            && oc.Type.ToString() == "DirectoryNotFoundException"
                            && oc.ArgumentList != null
                            && oc.ArgumentList.Arguments.Count == 1
                            && IsStringLiteral(oc.ArgumentList.Arguments[0].Expression,
                                "Could not find repository root for Phase137G validation.")));

            var csproj = XDocument.Load(RepoPath("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            var includes = csproj.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .ToList();
            Assert.Contains("Phase163_53Validation.cs", includes);
        }

        private static bool IsOrdinalIndexOfCall(ExpressionSyntax expr, string receiver, string needle, string startIndexLocal)
        {
            if (!(expr is InvocationExpressionSyntax inv))
                return false;
            if (!(inv.Expression is MemberAccessExpressionSyntax ma)
                || ma.Expression.ToString() != receiver
                || ma.Name.Identifier.ValueText != "IndexOf")
                return false;
            var args = inv.ArgumentList.Arguments;
            if (startIndexLocal == null)
            {
                return args.Count == 2
                    && IsStringLiteral(args[0].Expression, needle)
                    && args[1].Expression.ToString() == "StringComparison.Ordinal";
            }
            return args.Count == 3
                && IsStringLiteral(args[0].Expression, needle)
                && args[1].Expression.ToString() == startIndexLocal
                && args[2].Expression.ToString() == "StringComparison.Ordinal";
        }

        private static bool IsNonNegativeCheck(ExpressionSyntax expr, string identifier)
            => expr is BinaryExpressionSyntax b
                && b.IsKind(SyntaxKind.GreaterThanOrEqualExpression)
                && b.Left.ToString() == identifier
                && b.Right is LiteralExpressionSyntax lit
                && lit.IsKind(SyntaxKind.NumericLiteralExpression)
                && lit.Token.ValueText == "0";

        private static bool IsMinusOne(ExpressionSyntax expr)
            => expr is PrefixUnaryExpressionSyntax unary
                && unary.IsKind(SyntaxKind.UnaryMinusExpression)
                && unary.Operand is LiteralExpressionSyntax lit
                && lit.IsKind(SyntaxKind.NumericLiteralExpression)
                && lit.Token.ValueText == "1";

        private static bool IsStringLiteral(ExpressionSyntax expr, string expected)
            => expr is LiteralExpressionSyntax lit
                && lit.IsKind(SyntaxKind.StringLiteralExpression)
                && lit.Token.ValueText == expected;

        private static ExpressionSyntax RequireLocalInitializer(SyntaxNode root, string variableName)
        {
            var declarator = root.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .FirstOrDefault(v => v.Identifier.ValueText == variableName && v.Initializer != null);
            Assert.NotNull(declarator);
            return declarator.Initializer.Value;
        }

        private static MethodDeclarationSyntax RequireMethod(SyntaxNode root, string name)
        {
            var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == name);
            Assert.NotNull(method);
            return method;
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
