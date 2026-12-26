// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness/Contracts
// Purpose: Shared Roslyn AST negative boundary and structural assertion primitives for Plan 233 contracts.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness.Contracts
{
    /// <summary>
    /// Provides fail-closed Roslyn syntax assertions enforcing negative API/architecture boundaries,
    /// conditional-compilation branch coverage, branch-local mutation isolation, field contracts,
    /// and top-level statement call ordering.
    /// </summary>
    internal static class RoslynNegativeContractAssert
    {
        private const int ExhaustiveDirectiveSymbolLimit = 6;

        /// <summary>
        /// Standard Unity and ROS2 preprocessor symbol profiles covering standalone, player, and editor builds.
        /// </summary>
        public static readonly IReadOnlyList<string[]> StandardUnitySymbolProfiles = new[]
        {
            Array.Empty<string>(),
            new[] { "UNITY_5_3_OR_NEWER" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_LINUX" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_OSX" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_STANDALONE_WIN" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_STANDALONE_LINUX" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_STANDALONE_OSX" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_STANDALONE_WIN", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_STANDALONE_LINUX", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY2FOXGLOVE_R2FU_VALIDATION" },
            new[] { "UNITY2FOXGLOVE_R2FU_VALIDATION" },
        };

        /// <summary>
        /// Locates the repository root directory by walking upward until the SDK package manifest is found.
        /// </summary>
        public static string LocateRepositoryRoot()
        {
            var current = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(current))
            {
                var candidate = Path.Combine(current, "Packages", "dev.unity2foxglove.sdk", "package.json");
                if (File.Exists(candidate))
                    return current;
                current = Path.GetDirectoryName(current);
            }

            current = Directory.GetCurrentDirectory();
            while (!string.IsNullOrEmpty(current))
            {
                var candidate = Path.Combine(current, "Packages", "dev.unity2foxglove.sdk", "package.json");
                if (File.Exists(candidate))
                    return current;
                current = Path.GetDirectoryName(current);
            }

            throw new DirectoryNotFoundException("Unable to locate repository root containing Packages/dev.unity2foxglove.sdk/package.json.");
        }

        /// <summary>
        /// Resolves a repository-relative path to an existing file on disk.
        /// </summary>
        public static string ResolveRepositoryFile(string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath))
                throw new ArgumentException("Repository-relative path is required.", nameof(relativePath));

            var fullPath = Path.Combine(LocateRepositoryRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
                throw new FileNotFoundException("Expected repository file was not found: " + relativePath, fullPath);
            return fullPath;
        }

        /// <summary>
        /// Parses a single C# source file using the specified preprocessor symbols.
        /// </summary>
        public static CompilationUnitSyntax ParseRepositoryFile(string relativePath, params string[] preprocessorSymbols)
        {
            var fullPath = ResolveRepositoryFile(relativePath);
            return ParseSourceText(File.ReadAllText(fullPath), relativePath, preprocessorSymbols);
        }

        /// <summary>
        /// Parses raw C# source text using the specified preprocessor symbols.
        /// </summary>
        public static CompilationUnitSyntax ParseSourceText(
            string sourceText,
            string logicalPath = "<memory>",
            params string[] preprocessorSymbols)
        {
            var options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9);
            if (preprocessorSymbols != null && preprocessorSymbols.Length > 0)
                options = options.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(sourceText, options, logicalPath).GetCompilationUnitRoot();
        }

        /// <summary>
        /// Parses a repository C# file across every reachable preprocessor combination so conditional
        /// compilation branches cannot hide forbidden code.
        /// </summary>
        public static IReadOnlyList<CompilationUnitSyntax> ParseRepositoryFileAcrossProfiles(
            string relativePath,
            IEnumerable<string[]> extraProfiles = null)
        {
            var fullPath = ResolveRepositoryFile(relativePath);
            return ParseSourceAcrossProfiles(File.ReadAllText(fullPath), relativePath, extraProfiles);
        }

        /// <summary>
        /// Parses raw C# source text across every reachable preprocessor combination discovered from its
        /// directive symbols plus standard Unity/ROS2 profiles.
        /// </summary>
        public static IReadOnlyList<CompilationUnitSyntax> ParseSourceAcrossProfiles(
            string sourceText,
            string logicalPath = "<memory>",
            IEnumerable<string[]> extraProfiles = null)
        {
            var discoveredSymbols = DiscoverDirectiveSymbols(sourceText);
            var seenProfiles = new HashSet<string>(StringComparer.Ordinal);
            var trees = new List<CompilationUnitSyntax>();

            void AddProfile(IEnumerable<string> symbols)
            {
                var ordered = symbols
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(s => s, StringComparer.Ordinal)
                    .ToArray();
                var key = string.Join(";", ordered);
                if (seenProfiles.Add(key))
                    trees.Add(ParseSourceText(sourceText, logicalPath, ordered));
            }

            if (discoveredSymbols.Count == 0)
            {
                AddProfile(Array.Empty<string>());
            }
            else if (discoveredSymbols.Count <= ExhaustiveDirectiveSymbolLimit)
            {
                var combinations = 1 << discoveredSymbols.Count;
                for (var mask = 0; mask < combinations; mask++)
                {
                    var active = new List<string>(discoveredSymbols.Count);
                    for (var bit = 0; bit < discoveredSymbols.Count; bit++)
                    {
                        if ((mask & (1 << bit)) != 0)
                            active.Add(discoveredSymbols[bit]);
                    }
                    AddProfile(active);
                }
            }
            else
            {
                foreach (var profile in StandardUnitySymbolProfiles)
                    AddProfile(profile);
                AddProfile(discoveredSymbols);
                foreach (var symbol in discoveredSymbols)
                    AddProfile(new[] { symbol });
            }

            if (extraProfiles != null)
            {
                foreach (var profile in extraProfiles)
                {
                    if (profile != null)
                        AddProfile(profile);
                }
            }

            return trees;
        }

        /// <summary>
        /// Asserts that none of the provided syntax scopes contain an invocation of <paramref name="methodName"/>
        /// matching the optional predicate.
        /// </summary>
        public static void AssertNoInvocation(
            IEnumerable<SyntaxNode> scopes,
            string methodName,
            Func<InvocationExpressionSyntax, bool> predicate = null)
        {
            if (scopes == null)
                throw new ArgumentNullException(nameof(scopes));
            if (string.IsNullOrWhiteSpace(methodName))
                throw new ArgumentException("Method name is required.", nameof(methodName));

            foreach (var scope in scopes)
            {
                if (scope == null)
                    continue;
                foreach (var invocation in scope.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>())
                {
                    if (!string.Equals(ExtractInvokedMethodName(invocation), methodName, StringComparison.Ordinal))
                        continue;
                    if (predicate != null && !predicate(invocation))
                        continue;

                    Assert.Fail(FormatViolation("Forbidden invocation", methodName, invocation));
                }
            }
        }

        /// <summary>
        /// Asserts that none of the provided syntax scopes construct <paramref name="typeName"/> with <c>new</c>.
        /// </summary>
        public static void AssertNoObjectCreation(
            IEnumerable<SyntaxNode> scopes,
            string typeName,
            Func<ObjectCreationExpressionSyntax, bool> predicate = null)
        {
            if (scopes == null)
                throw new ArgumentNullException(nameof(scopes));
            if (string.IsNullOrWhiteSpace(typeName))
                throw new ArgumentException("Type name is required.", nameof(typeName));

            foreach (var scope in scopes)
            {
                if (scope == null)
                    continue;
                foreach (var creation in scope.DescendantNodesAndSelf().OfType<ObjectCreationExpressionSyntax>())
                {
                    if (!MatchesTypeName(creation.Type, typeName))
                        continue;
                    if (predicate != null && !predicate(creation))
                        continue;

                    Assert.Fail(FormatViolation("Forbidden object creation", typeName, creation));
                }
            }
        }

        /// <summary>
        /// Asserts that none of the provided syntax scopes access a member named <paramref name="memberName"/>.
        /// </summary>
        public static void AssertNoMemberAccess(
            IEnumerable<SyntaxNode> scopes,
            string memberName,
            Func<SyntaxNode, bool> predicate = null)
        {
            if (scopes == null)
                throw new ArgumentNullException(nameof(scopes));
            if (string.IsNullOrWhiteSpace(memberName))
                throw new ArgumentException("Member name is required.", nameof(memberName));

            foreach (var scope in scopes)
            {
                if (scope == null)
                    continue;
                foreach (var node in scope.DescendantNodesAndSelf())
                {
                    string accessed = null;
                    if (node is MemberAccessExpressionSyntax access)
                        accessed = access.Name.Identifier.ValueText;
                    else if (node is MemberBindingExpressionSyntax binding)
                        accessed = binding.Name.Identifier.ValueText;

                    if (!string.Equals(accessed, memberName, StringComparison.Ordinal))
                        continue;
                    if (predicate != null && !predicate(node))
                        continue;

                    Assert.Fail(FormatViolation("Forbidden member access", memberName, node));
                }
            }
        }

        /// <summary>
        /// Asserts that none of the provided syntax scopes reference a type or identifier named <paramref name="typeName"/>.
        /// </summary>
        public static void AssertNoTypeReference(IEnumerable<SyntaxNode> scopes, string typeName)
        {
            if (scopes == null)
                throw new ArgumentNullException(nameof(scopes));
            if (string.IsNullOrWhiteSpace(typeName))
                throw new ArgumentException("Type name is required.", nameof(typeName));

            foreach (var scope in scopes)
            {
                if (scope == null)
                    continue;
                foreach (var name in scope.DescendantNodesAndSelf().OfType<SimpleNameSyntax>())
                {
                    if (string.Equals(name.Identifier.ValueText, typeName, StringComparison.Ordinal))
                        Assert.Fail(FormatViolation("Forbidden type reference", typeName, name));
                }
            }
        }

        /// <summary>
        /// Asserts that none of the provided compilation units import <paramref name="namespacePrefix"/>
        /// or any sub-namespace beneath it.
        /// </summary>
        public static void AssertNoUsingDirective(IEnumerable<CompilationUnitSyntax> roots, string namespacePrefix)
        {
            if (roots == null)
                throw new ArgumentNullException(nameof(roots));
            if (string.IsNullOrWhiteSpace(namespacePrefix))
                throw new ArgumentException("Namespace prefix is required.", nameof(namespacePrefix));

            var dottedPrefix = namespacePrefix + ".";
            foreach (var root in roots)
            {
                if (root == null)
                    continue;
                foreach (var directive in root.DescendantNodes().OfType<UsingDirectiveSyntax>())
                {
                    var nameText = directive.Name?.ToString() ?? string.Empty;
                    if (string.Equals(nameText, namespacePrefix, StringComparison.Ordinal)
                        || nameText.StartsWith(dottedPrefix, StringComparison.Ordinal))
                    {
                        Assert.Fail(FormatViolation("Forbidden using directive", namespacePrefix, directive));
                    }
                }
            }
        }

        /// <summary>
        /// Asserts that a specific branch or scope never assigns, increments, decrements, or passes
        /// <paramref name="identifierName"/> by <c>ref</c> or <c>out</c>.
        /// </summary>
        public static void AssertNoAssignmentToIdentifier(SyntaxNode scope, string identifierName)
        {
            if (scope == null)
                throw new ArgumentNullException(nameof(scope));
            if (string.IsNullOrWhiteSpace(identifierName))
                throw new ArgumentException("Identifier name is required.", nameof(identifierName));

            foreach (var assignment in scope.DescendantNodesAndSelf().OfType<AssignmentExpressionSyntax>())
            {
                if (IsTargetIdentifier(assignment.Left, identifierName))
                    Assert.Fail(FormatViolation("Forbidden assignment", identifierName, assignment));
            }

            foreach (var unary in scope.DescendantNodesAndSelf().OfType<PrefixUnaryExpressionSyntax>())
            {
                if ((unary.IsKind(SyntaxKind.PreIncrementExpression) || unary.IsKind(SyntaxKind.PreDecrementExpression))
                    && IsTargetIdentifier(unary.Operand, identifierName))
                {
                    Assert.Fail(FormatViolation("Forbidden unary mutation", identifierName, unary));
                }
            }

            foreach (var postfix in scope.DescendantNodesAndSelf().OfType<PostfixUnaryExpressionSyntax>())
            {
                if ((postfix.IsKind(SyntaxKind.PostIncrementExpression) || postfix.IsKind(SyntaxKind.PostDecrementExpression))
                    && IsTargetIdentifier(postfix.Operand, identifierName))
                {
                    Assert.Fail(FormatViolation("Forbidden unary mutation", identifierName, postfix));
                }
            }

            foreach (var argument in scope.DescendantNodesAndSelf().OfType<ArgumentSyntax>())
            {
                if ((argument.RefKindKeyword.IsKind(SyntaxKind.RefKeyword) || argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword))
                    && IsTargetIdentifier(argument.Expression, identifierName))
                {
                    Assert.Fail(FormatViolation("Forbidden ref/out mutation", identifierName, argument));
                }
            }
        }

        /// <summary>
        /// Verifies a field's type, required and forbidden modifiers, and initializer expression on a type declaration.
        /// </summary>
        public static void AssertFieldContract(
            TypeDeclarationSyntax typeDeclaration,
            string fieldName,
            string expectedType,
            SyntaxKind[] requiredModifiers = null,
            SyntaxKind[] forbiddenModifiers = null,
            string expectedInitializerExpression = null,
            bool requireNoInitializer = false)
        {
            if (typeDeclaration == null)
                throw new ArgumentNullException(nameof(typeDeclaration));
            if (string.IsNullOrWhiteSpace(fieldName))
                throw new ArgumentException("Field name is required.", nameof(fieldName));

            FieldDeclarationSyntax matchedField = null;
            VariableDeclaratorSyntax matchedDeclarator = null;
            foreach (var field in typeDeclaration.Members.OfType<FieldDeclarationSyntax>())
            {
                foreach (var variable in field.Declaration.Variables)
                {
                    if (string.Equals(variable.Identifier.ValueText, fieldName, StringComparison.Ordinal))
                    {
                        matchedField = field;
                        matchedDeclarator = variable;
                        break;
                    }
                }
                if (matchedDeclarator != null)
                    break;
            }

            Assert.True(matchedField != null && matchedDeclarator != null,
                "Expected field '" + fieldName + "' on type '" + typeDeclaration.Identifier.ValueText + "'.");

            if (!string.IsNullOrWhiteSpace(expectedType))
            {
                Assert.Equal(
                    NormalizeSyntax(expectedType),
                    NormalizeSyntax(matchedField.Declaration.Type.ToString()));
            }

            if (requiredModifiers != null)
            {
                foreach (var modifier in requiredModifiers)
                {
                    Assert.True(
                        matchedField.Modifiers.Any(m => m.IsKind(modifier)),
                        "Field '" + fieldName + "' is missing required modifier " + modifier + ".");
                }
            }

            if (forbiddenModifiers != null)
            {
                foreach (var modifier in forbiddenModifiers)
                {
                    Assert.False(
                        matchedField.Modifiers.Any(m => m.IsKind(modifier)),
                        "Field '" + fieldName + "' has forbidden modifier " + modifier + ".");
                }
            }

            if (requireNoInitializer)
            {
                Assert.True(
                    matchedDeclarator.Initializer == null,
                    "Field '" + fieldName + "' must not have an initializer.");
            }
            else if (expectedInitializerExpression != null)
            {
                Assert.True(
                    matchedDeclarator.Initializer != null,
                    "Field '" + fieldName + "' must declare default initializer '" + expectedInitializerExpression + "'.");
                Assert.Equal(
                    NormalizeSyntax(expectedInitializerExpression),
                    NormalizeSyntax(matchedDeclarator.Initializer.Value.ToString()));
            }
        }

        /// <summary>
        /// Verifies that the specified methods are invoked in strictly ascending order among the
        /// direct top-level statements of <paramref name="block"/>, ignoring early-return guard blocks.
        /// </summary>
        public static void AssertTopLevelCallOrder(BlockSyntax block, params string[] orderedMethodNames)
        {
            if (block == null)
                throw new ArgumentNullException(nameof(block));
            if (orderedMethodNames == null || orderedMethodNames.Length < 2)
                throw new ArgumentException("At least two method names are required to assert call order.", nameof(orderedMethodNames));

            var searchIndex = 0;
            for (var targetIndex = 0; targetIndex < orderedMethodNames.Length; targetIndex++)
            {
                var targetName = orderedMethodNames[targetIndex];
                var foundAt = -1;
                for (var stmtIndex = searchIndex; stmtIndex < block.Statements.Count; stmtIndex++)
                {
                    if (DirectStatementCallsMethod(block.Statements[stmtIndex], targetName))
                    {
                        foundAt = stmtIndex;
                        break;
                    }
                }

                Assert.True(
                    foundAt >= 0,
                    "Expected top-level call to '" + targetName + "' at or after statement index "
                    + searchIndex + " in block starting at line " + (block.GetLocation().GetLineSpan().StartLinePosition.Line + 1) + ".");
                searchIndex = foundAt + 1;
            }
        }

        /// <summary>
        /// Returns all method declarations with the specified name inside <paramref name="root"/>.
        /// </summary>
        public static IReadOnlyList<MethodDeclarationSyntax> FindMethodsByName(SyntaxNode root, string methodName)
        {
            return root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Where(m => string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal))
                .ToArray();
        }

        private static bool DirectStatementCallsMethod(StatementSyntax statement, string methodName)
        {
            if (statement is IfStatementSyntax || statement is SwitchStatementSyntax)
                return false;

            if (statement is ExpressionStatementSyntax || statement is LocalDeclarationStatementSyntax || statement is ReturnStatementSyntax)
            {
                return statement.DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Any(inv => string.Equals(ExtractInvokedMethodName(inv), methodName, StringComparison.Ordinal));
            }

            return false;
        }

        private static string ExtractInvokedMethodName(InvocationExpressionSyntax invocation)
        {
            if (invocation.Expression is IdentifierNameSyntax id)
                return id.Identifier.ValueText;
            if (invocation.Expression is GenericNameSyntax generic)
                return generic.Identifier.ValueText;
            if (invocation.Expression is MemberAccessExpressionSyntax access)
                return access.Name.Identifier.ValueText;
            if (invocation.Expression is MemberBindingExpressionSyntax binding)
                return binding.Name.Identifier.ValueText;
            return string.Empty;
        }

        private static bool MatchesTypeName(TypeSyntax typeSyntax, string expectedTypeName)
        {
            if (typeSyntax is SimpleNameSyntax simple)
                return string.Equals(simple.Identifier.ValueText, expectedTypeName, StringComparison.Ordinal);
            if (typeSyntax is QualifiedNameSyntax qualified)
            {
                return string.Equals(qualified.ToString(), expectedTypeName, StringComparison.Ordinal)
                    || string.Equals(qualified.Right.Identifier.ValueText, expectedTypeName, StringComparison.Ordinal);
            }
            return string.Equals(typeSyntax?.ToString(), expectedTypeName, StringComparison.Ordinal);
        }

        private static bool IsTargetIdentifier(ExpressionSyntax expression, string identifierName)
        {
            if (expression is IdentifierNameSyntax id)
                return string.Equals(id.Identifier.ValueText, identifierName, StringComparison.Ordinal);
            if (expression is MemberAccessExpressionSyntax access)
                return string.Equals(access.Name.Identifier.ValueText, identifierName, StringComparison.Ordinal);
            return false;
        }

        private static List<string> DiscoverDirectiveSymbols(string sourceText)
        {
            var tree = CSharpSyntaxTree.ParseText(sourceText, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9));
            var symbols = new HashSet<string>(StringComparer.Ordinal);
            foreach (var trivia in tree.GetRoot().DescendantTrivia())
            {
                if (!trivia.HasStructure)
                    continue;
                var structure = trivia.GetStructure();
                ExpressionSyntax condition = null;
                if (structure is IfDirectiveTriviaSyntax ifDirective)
                    condition = ifDirective.Condition;
                else if (structure is ElifDirectiveTriviaSyntax elifDirective)
                    condition = elifDirective.Condition;

                if (condition == null)
                    continue;
                foreach (var identifier in condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
                {
                    var text = identifier.Identifier.ValueText;
                    if (!string.Equals(text, "true", StringComparison.Ordinal)
                        && !string.Equals(text, "false", StringComparison.Ordinal))
                    {
                        symbols.Add(text);
                    }
                }
            }

            return symbols.OrderBy(s => s, StringComparer.Ordinal).ToList();
        }

        private static string NormalizeSyntax(string syntaxText)
        {
            var sb = new StringBuilder(syntaxText.Length);
            var inWhitespace = false;
            for (var i = 0; i < syntaxText.Length; i++)
            {
                var ch = syntaxText[i];
                if (char.IsWhiteSpace(ch))
                {
                    if (!inWhitespace && sb.Length > 0)
                    {
                        sb.Append(' ');
                        inWhitespace = true;
                    }
                }
                else
                {
                    sb.Append(ch);
                    inWhitespace = false;
                }
            }
            return sb.ToString().Trim();
        }

        private static string FormatViolation(string kind, string target, SyntaxNode node)
        {
            var lineSpan = node.GetLocation().GetLineSpan();
            var lineNumber = lineSpan.StartLinePosition.Line + 1;
            var path = string.IsNullOrEmpty(lineSpan.Path) ? "<memory>" : lineSpan.Path;
            return kind + " '" + target + "' at " + path + ":" + lineNumber + " -> " + NormalizeSyntax(node.ToString());
        }
    }
}
