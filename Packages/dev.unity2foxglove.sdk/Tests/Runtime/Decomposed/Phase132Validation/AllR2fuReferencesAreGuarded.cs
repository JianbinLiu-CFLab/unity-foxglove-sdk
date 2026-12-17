// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 132 ROS2 standard message expansion validation.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase132Validation.
    /// </summary>
    public static partial class Phase132Validation
    {
        private const string R2fuDefine = "UNITY2FOXGLOVE_ROS2_FOR_UNITY";

        private static bool AllR2fuReferencesAreGuarded(string text)
        {
            return PhaseRos2ForUnityValidationHelpers.AllR2fuReferencesAreGuarded(
                text, R2fuDefine, PhaseRos2ForUnityValidationHelpers.R2fuGuardTokens, out _);
        }

        private static IEnumerable<string> CoreProductionForbiddenTokens()
        {
            return new[]
            {
                "using ROS2;",
                "ROS2UnityComponent",
                "ROS2Node",
                "IPublisher<",
                "sensor_msgs.msg",
                "nav_msgs.msg",
                "geometry_msgs.msg"
            };
        }

        private static IEnumerable<string> OptionalRuntimeForbiddenTokens()
        {
            return new[]
            {
                "using ROS2;",
                "namespace ROS2",
                "ISubscription<",
                "ROS2UnityComponent",
                "ROS2Node",
                "IPublisher<",
                "tf2_msgs",
                "sensor_msgs.msg",
                "sensor_msgs",
                "nav_msgs.msg",
                "nav_msgs",
                "geometry_msgs.msg",
                "geometry_msgs",
                "std_msgs",
                "visualization_msgs",
                "builtin_interfaces",
                "ros2cs"
            };
        }

        private static IEnumerable<string> ExistingTextFilesOrSingleFile(string relativePath)
        {
            var path = RepoPath(relativePath);
            if (File.Exists(path))
                return new[] { path };
            if (!Directory.Exists(path))
                return Array.Empty<string>();
            return Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                .Where(file => file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                               || file.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase)
                               || file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                               || file.EndsWith(".md", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Structural token matcher for Phase132Validation: C# compilation units are
        /// parsed with Roslyn AST (nodes, tokens, string literals, and doc/comment trivia),
        /// while non-C# assets (.json descriptions, .md READMEs, .py helpers) use ordinal
        /// text matching.
        /// </summary>
        private static bool AllTokens(string text, params string[] tokens)
        {
            return AllTokens(text, (IEnumerable<string>)tokens);
        }

        /// <summary>
        /// Structural token matcher for Phase132Validation: C# compilation units are
        /// parsed with Roslyn AST, while non-C# assets use ordinal text matching.
        /// </summary>
        private static bool AllTokens(string text, IEnumerable<string> tokens)
        {
            var root = TryParseCSharpRoot(text);
            if (root != null)
                return tokens.All(token => MatchesCSharpSyntaxOrTrivia(root, token, StringComparison.Ordinal));
            return tokens.All(token => HasFragment(text, token, StringComparison.Ordinal));
        }

        /// <summary>
        /// Structural forbidden-token matcher for Phase132Validation: C# compilation units
        /// are inspected via Roslyn AST (active under R2FU/Editor profiles plus disabled
        /// preprocessor trivia), while non-C# assets use case-insensitive text matching.
        /// </summary>
        private static bool ContainsAny(string text, IEnumerable<string> tokens)
        {
            var root = TryParseCSharpRoot(text);
            if (root != null)
            {
                var tokenList = tokens as ICollection<string> ?? tokens.ToArray();
                if (tokenList.Any(token => MatchesCSharpSyntaxOrTrivia(root, token, StringComparison.OrdinalIgnoreCase)))
                    return true;
                foreach (var trivia in root.DescendantTrivia())
                {
                    if (trivia.IsKind(SyntaxKind.DisabledTextTrivia))
                    {
                        var disabledRoot = CSharpSyntaxTree.ParseText(trivia.ToFullString()).GetRoot();
                        if (tokenList.Any(token => MatchesCSharpSyntaxOrTrivia(disabledRoot, token, StringComparison.OrdinalIgnoreCase)))
                            return true;
                    }
                }

                return false;
            }

            return tokens.Any(token => HasFragment(text, token, StringComparison.OrdinalIgnoreCase));
        }

        private static CompilationUnitSyntax TryParseCSharpRoot(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;
            var options = CSharpParseOptions.Default.WithPreprocessorSymbols(
                R2fuDefine,
                "UNITY_EDITOR",
                "UNITY_EDITOR_WIN");
            var tree = CSharpSyntaxTree.ParseText(text, options);
            if (tree.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
                return null;
            var root = tree.GetCompilationUnitRoot();
            var hasCSharpStructure = root.Usings.Count > 0
                || root.Members.OfType<BaseNamespaceDeclarationSyntax>().Any()
                || root.Members.OfType<TypeDeclarationSyntax>().Any();
            return hasCSharpStructure ? root : null;
        }

        private static bool MatchesCSharpSyntaxOrTrivia(
            SyntaxNode root,
            string expected,
            StringComparison comparison)
        {
            if (string.IsNullOrEmpty(expected))
                return false;

            var trimmed = expected.Trim();

            // 1. Directive / namespace / generic prefix forms (e.g. "using ROS2;", "namespace ROS2", "IPublisher<", "CreatePublisher<tf2_msgs")
            if (trimmed.StartsWith("using ", StringComparison.Ordinal) && trimmed.EndsWith(";", StringComparison.Ordinal))
            {
                var nsName = trimmed.Substring(6, trimmed.Length - 7).Trim();
                return root.DescendantNodes()
                    .OfType<UsingDirectiveSyntax>()
                    .Any(u => string.Equals(u.Name?.ToString(), nsName, comparison));
            }

            if (trimmed.StartsWith("namespace ", StringComparison.Ordinal))
            {
                var nsName = trimmed.Substring(10).Trim();
                return root.DescendantNodes()
                    .OfType<BaseNamespaceDeclarationSyntax>()
                    .Any(ns => string.Equals(ns.Name.ToString(), nsName, comparison));
            }

            if (trimmed.EndsWith("<", StringComparison.Ordinal))
            {
                var genericId = trimmed.Substring(0, trimmed.Length - 1).Trim();
                return root.DescendantNodes()
                    .OfType<GenericNameSyntax>()
                    .Any(g => string.Equals(g.Identifier.ValueText, genericId, comparison));
            }

            var openAngle = FindCharOffset(trimmed, '<');
            if (openAngle > 0 && FindCharOffset(trimmed, '>') < 0)
            {
                var genericId = trimmed.Substring(0, openAngle).Trim();
                var argPrefix = trimmed.Substring(openAngle + 1).Trim();
                return root.DescendantNodes()
                    .OfType<GenericNameSyntax>()
                    .Any(g => string.Equals(g.Identifier.ValueText, genericId, comparison)
                              && g.TypeArgumentList.Arguments.Any(arg =>
                                  arg.ToString().StartsWith(argPrefix, comparison)));
            }

            // 2. Complete C# expression / type / invocation / attribute syntax via Roslyn AST
            var parsedType = SyntaxFactory.ParseTypeName(trimmed);
            if (!parsedType.ContainsDiagnostics && !string.IsNullOrWhiteSpace(parsedType.ToString()))
            {
                if (root.DescendantNodes().Any(node => SyntaxFactory.AreEquivalent(node, parsedType)))
                    return true;
            }

            var parsedExpr = SyntaxFactory.ParseExpression(trimmed);
            if (!parsedExpr.ContainsDiagnostics && !string.IsNullOrWhiteSpace(parsedExpr.ToString()))
            {
                if (root.DescendantNodes().Any(node => SyntaxFactory.AreEquivalent(node, parsedExpr)))
                    return true;

                if (parsedExpr is InvocationExpressionSyntax expectedInvocation
                    && expectedInvocation.Expression is SimpleNameSyntax expectedCallee)
                {
                    if (root.DescendantNodes()
                        .OfType<InvocationExpressionSyntax>()
                        .Any(inv =>
                            inv.Expression is MemberAccessExpressionSyntax ma
                            && SyntaxFactory.AreEquivalent(ma.Name, expectedCallee)
                            && SyntaxFactory.AreEquivalent(inv.ArgumentList, expectedInvocation.ArgumentList)))
                    {
                        return true;
                    }

                    if (root.DescendantNodes()
                        .OfType<AttributeSyntax>()
                        .Any(attr =>
                            string.Equals(attr.Name.ToString(), expectedCallee.Identifier.ValueText, comparison)
                            && attr.ArgumentList != null
                            && string.Equals(
                                attr.ArgumentList.ToString(),
                                expectedInvocation.ArgumentList.ToString(),
                                comparison)))
                    {
                        return true;
                    }
                }
            }

            // 3. Array creation (e.g. "double[9]", "double[36]") and declaration snippets (e.g. "_width = 32")
            if (root.DescendantNodes()
                .OfType<ArrayTypeSyntax>()
                .Any(arr => string.Equals(arr.ToString(), trimmed, comparison)))
            {
                return true;
            }

            if (root.DescendantNodes()
                .OfType<ArrayCreationExpressionSyntax>()
                .Any(arr => HasFragment(arr.Type.ToString(), trimmed, comparison)))
            {
                return true;
            }

            if (root.DescendantNodes()
                .OfType<VariableDeclaratorSyntax>()
                .Any(decl => HasFragment(decl.ToString(), trimmed, comparison)))
            {
                return true;
            }

            if (root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Any(method => HasFragment(method.Identifier.ValueText + method.TypeParameterList + method.ParameterList, trimmed, comparison)))
            {
                return true;
            }

            // 4. Identifiers, string literals, and comments/doc-comments via Roslyn tokens & trivia
            foreach (var tok in root.DescendantTokens())
            {
                if (tok.IsKind(SyntaxKind.IdentifierToken) && string.Equals(tok.ValueText, trimmed, comparison))
                    return true;
                if ((tok.IsKind(SyntaxKind.StringLiteralToken) || tok.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    && HasFragment(tok.ValueText, trimmed, comparison))
                {
                    return true;
                }
            }

            foreach (var trivia in root.DescendantTrivia())
            {
                if (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia)
                    || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)
                    || trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                    || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
                {
                    if (HasFragment(trivia.ToFullString(), trimmed, comparison))
                        return true;
                }
            }

            return false;
        }

        private static int FindCharOffset(string text, char target)
        {
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] == target)
                    return i;
            }

            return -1;
        }

        private static bool HasFragment(string text, string value, StringComparison comparison)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(value) || value.Length > text.Length)
                return false;
            var limit = text.Length - value.Length;
            for (var i = 0; i <= limit; i++)
            {
                if (string.Compare(text, i, value, 0, value.Length, comparison) == 0)
                    return true;
            }

            return false;
        }

        private static bool RepoFileExists(string relativePath)
        {
            return File.Exists(RepoPath(relativePath));
        }

        private static string ReadRepoText(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static string RepoPath(string relativePath)
        {
            return Path.Combine(FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static string Rel(string absolutePath)
        {
            var root = FindRepoRoot().TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return absolutePath.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                ? absolutePath.Substring(root.Length).Replace(Path.DirectorySeparatorChar, '/')
                : absolutePath;
        }

        private static string FindRepoRoot()
        {
            if (_repoRoot != null)
                return _repoRoot;
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new InvalidOperationException("Could not find repository root.");
            _repoRoot = root;
            return _repoRoot;
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] Phase 132: " + label);
            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
