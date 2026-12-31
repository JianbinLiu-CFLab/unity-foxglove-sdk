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
using System.Text.RegularExpressions;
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
        private static readonly Regex Phase192SectionsRegex = new Regex(
            @"^\s*///\s*<remarks>Phase192 source sections:\s*(?<names>[^<]+)</remarks>\s*$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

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
                var candidate = Path.Combine(current, "Packages", "backends", "dev.terun.foxglove", "package.json");
                if (File.Exists(candidate))
                    return current;
                current = Path.GetDirectoryName(current);
            }

            current = Directory.GetCurrentDirectory();
            while (!string.IsNullOrEmpty(current))
            {
                var candidate = Path.Combine(current, "Packages", "backends", "dev.terun.foxglove", "package.json");
                if (File.Exists(candidate))
                    return current;
                current = Path.GetDirectoryName(current);
            }

            throw new DirectoryNotFoundException("Unable to locate repository root containing Packages/backends/dev.terun.foxglove/package.json.");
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
        /// Parses a repository C# file and all of its Phase192 <c>Decomposed/&lt;Stem&gt;/*.cs</c> sections
        /// across every reachable preprocessor combination, failing closed if the section manifest is missing,
        /// incomplete, or out of sync with disk.
        /// </summary>
        public static IReadOnlyList<CompilationUnitSyntax> ParseRepositoryFileWithDecomposedAcrossProfiles(
            string primaryRelativePath,
            IEnumerable<string[]> extraProfiles = null)
        {
            return ParseFileWithDecomposedAcrossProfiles(LocateRepositoryRoot(), primaryRelativePath, extraProfiles);
        }

        internal static IReadOnlyList<CompilationUnitSyntax> ParseFileWithDecomposedAcrossProfiles(
            string rootDir,
            string primaryRelativePath,
            IEnumerable<string[]> extraProfiles = null)
        {
            if (string.IsNullOrWhiteSpace(primaryRelativePath))
                throw new ArgumentException("Repository-relative path is required.", nameof(primaryRelativePath));

            var fullPath = Path.Combine(rootDir, primaryRelativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
                throw new FileNotFoundException("Expected repository file was not found: " + primaryRelativePath, fullPath);

            var primarySource = File.ReadAllText(fullPath);
            var trees = new List<CompilationUnitSyntax>();
            trees.AddRange(ParseSourceAcrossProfiles(primarySource, primaryRelativePath, extraProfiles));

            var marker = primarySource
                .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
                .Select(line => Phase192SectionsRegex.Match(line))
                .FirstOrDefault(match => match.Success);
            var sectionDir = Path.Combine(
                Path.GetDirectoryName(fullPath) ?? string.Empty,
                "Decomposed",
                Path.GetFileNameWithoutExtension(fullPath));

            if (marker != null && !Directory.Exists(sectionDir))
            {
                throw new DirectoryNotFoundException(
                    "Declared Phase192 source sections directory is missing for " + primaryRelativePath + ": "
                    + Path.GetRelativePath(rootDir, sectionDir).Replace('\\', '/'));
            }

            if (!Directory.Exists(sectionDir))
            {
                var facadeDir = Path.GetDirectoryName(fullPath) ?? string.Empty;
                var stem = Path.GetFileNameWithoutExtension(fullPath);
                foreach (var sibling in Directory.GetFiles(facadeDir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                    .OrderBy(file => file, StringComparer.OrdinalIgnoreCase))
                {
                    var siblingRel = Path.GetRelativePath(rootDir, sibling).Replace('\\', '/');
                    trees.AddRange(ParseSourceAcrossProfiles(File.ReadAllText(sibling), siblingRel, extraProfiles));
                }
                return trees;
            }

            var sectionFiles = Directory.GetFiles(sectionDir, "*.cs", SearchOption.TopDirectoryOnly);
            if (marker == null)
            {
                if (sectionFiles.Length == 0)
                    return trees;
                throw new InvalidDataException(
                    "Missing Phase192 source sections marker in " + primaryRelativePath + ".");
            }

            var declaredNames = marker.Groups["names"].Value
                .Split(',')
                .Select(name => name.Trim())
                .Where(name => name.Length > 0)
                .ToArray();
            var filesByName = sectionFiles.ToDictionary(
                file => Path.GetFileName(file),
                StringComparer.OrdinalIgnoreCase);
            if (declaredNames.Length == 0
                || declaredNames.Length != filesByName.Count
                || declaredNames.Distinct(StringComparer.OrdinalIgnoreCase).Count() != declaredNames.Length
                || declaredNames.Any(name => !filesByName.ContainsKey(name)))
            {
                throw new InvalidDataException(
                    "Phase192 source sections marker in " + primaryRelativePath
                    + " does not match files in " + Path.GetRelativePath(rootDir, sectionDir).Replace('\\', '/') + ".");
            }

            foreach (var name in declaredNames)
            {
                var sectionFull = filesByName[name];
                var sectionRel = Path.GetRelativePath(rootDir, sectionFull).Replace('\\', '/');
                trees.AddRange(ParseSourceAcrossProfiles(File.ReadAllText(sectionFull), sectionRel, extraProfiles));
            }

            return trees;
        }

        /// <summary>
        /// Parses raw C# source text across every reachable preprocessor combination discovered from its
        /// directive symbols and branch path conditions, failing closed if coverage cannot be guaranteed.
        /// </summary>
        public static IReadOnlyList<CompilationUnitSyntax> ParseSourceAcrossProfiles(
            string sourceText,
            string logicalPath = "<memory>",
            IEnumerable<string[]> extraProfiles = null)
        {
            return RoslynPreprocessorBranchSolver.ParseAndVerifyCoveringTrees(
                sourceText,
                logicalPath,
                StandardUnitySymbolProfiles,
                extraProfiles);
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
        /// Asserts that none of the provided syntax scopes construct <paramref name="typeName"/> with
        /// explicit <c>new T(...)</c> or C# 9 target-typed <c>new(...)</c>, failing closed on unresolved target types.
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

                foreach (var implicitCreation in scope.DescendantNodesAndSelf().OfType<ImplicitObjectCreationExpressionSyntax>())
                {
                    var inferredType = TryInferTargetTypeSyntax(implicitCreation);
                    if (inferredType == null)
                    {
                        Assert.Fail(FormatViolation(
                            "Unresolved target-typed new() cannot be proven distinct from",
                            typeName,
                            implicitCreation));
                    }

                    if (!MatchesTypeName(inferredType, typeName))
                        continue;

                    if (predicate != null)
                    {
                        var synthetic = SyntaxFactory.ObjectCreationExpression(
                            inferredType,
                            implicitCreation.ArgumentList,
                            implicitCreation.Initializer);
                        if (!predicate(synthetic))
                            continue;
                    }

                    Assert.Fail(FormatViolation("Forbidden target-typed object creation", typeName, implicitCreation));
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
        /// Asserts that none of the provided syntax scopes declare or reference an identifier named
        /// <paramref name="identifierName"/> (fields, locals, methods, properties, events, parameters, types, or references).
        /// </summary>
        public static void AssertNoIdentifierDeclarationOrReference(IEnumerable<SyntaxNode> scopes, string identifierName)
        {
            if (scopes == null)
                throw new ArgumentNullException(nameof(scopes));
            if (string.IsNullOrWhiteSpace(identifierName))
                throw new ArgumentException("Identifier name is required.", nameof(identifierName));

            foreach (var scope in scopes)
            {
                if (scope == null)
                    continue;
                foreach (var node in scope.DescendantNodesAndSelf())
                {
                    SyntaxToken? token = null;
                    if (node is SimpleNameSyntax simple)
                        token = simple.Identifier;
                    else if (node is VariableDeclaratorSyntax varDecl)
                        token = varDecl.Identifier;
                    else if (node is MethodDeclarationSyntax methodDecl)
                        token = methodDecl.Identifier;
                    else if (node is PropertyDeclarationSyntax propDecl)
                        token = propDecl.Identifier;
                    else if (node is EventDeclarationSyntax eventDecl)
                        token = eventDecl.Identifier;
                    else if (node is ParameterSyntax paramDecl)
                        token = paramDecl.Identifier;
                    else if (node is BaseTypeDeclarationSyntax typeDecl)
                        token = typeDecl.Identifier;
                    else if (node is EnumMemberDeclarationSyntax enumMember)
                        token = enumMember.Identifier;
                    else if (node is DelegateDeclarationSyntax delegateDecl)
                        token = delegateDecl.Identifier;
                    else if (node is LocalFunctionStatementSyntax localFn)
                        token = localFn.Identifier;

                    if (token.HasValue && string.Equals(token.Value.ValueText, identifierName, StringComparison.Ordinal))
                        Assert.Fail(FormatViolation("Forbidden identifier declaration or reference", identifierName, node));
                }
            }
        }

        /// <summary>
        /// Asserts that none of the provided compilation units import <paramref name="namespacePrefix"/>
        /// or any sub-namespace beneath it (including <c>global::</c>, aliases, <c>using static</c>, and verbatim identifiers).
        /// </summary>
        public static void AssertNoUsingDirective(IEnumerable<CompilationUnitSyntax> roots, string namespacePrefix)
        {
            if (roots == null)
                throw new ArgumentNullException(nameof(roots));
            if (string.IsNullOrWhiteSpace(namespacePrefix))
                throw new ArgumentException("Namespace prefix is required.", nameof(namespacePrefix));

            var normalizedPrefix = NormalizeNamespacePrefix(namespacePrefix);
            var dottedPrefix = normalizedPrefix + ".";
            foreach (var root in roots)
            {
                if (root == null)
                    continue;
                foreach (var directive in root.DescendantNodes().OfType<UsingDirectiveSyntax>())
                {
                    var nameText = ExtractNormalizedNamespaceName(directive.Name);
                    if (string.Equals(nameText, normalizedPrefix, StringComparison.Ordinal)
                        || nameText.StartsWith(dottedPrefix, StringComparison.Ordinal))
                    {
                        Assert.Fail(FormatViolation("Forbidden using directive", namespacePrefix, directive));
                    }
                }
            }
        }

        /// <summary>
        /// Asserts that a specific branch or scope never assigns, destructures, increments, decrements,
        /// aliases by <c>ref</c>, or passes <paramref name="identifierName"/> by <c>ref</c> or <c>out</c>.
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

            foreach (var refExpr in scope.DescendantNodesAndSelf().OfType<RefExpressionSyntax>())
            {
                if (IsTargetIdentifier(refExpr.Expression, identifierName))
                    Assert.Fail(FormatViolation("Forbidden ref alias mutation", identifierName, refExpr));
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
        /// Verifies that the specified methods are unconditionally invoked in strictly ascending order among the
        /// direct top-level statements of <paramref name="block"/>, excluding deferred lambdas/local functions,
        /// conditional/short-circuit branches, and rejecting earlier out-of-order calls.
        /// </summary>
        public static void AssertTopLevelCallOrder(BlockSyntax block, params string[] orderedMethodNames)
        {
            if (block == null)
                throw new ArgumentNullException(nameof(block));
            if (orderedMethodNames == null || orderedMethodNames.Length < 2)
                throw new ArgumentException("At least two method names are required to assert call order.", nameof(orderedMethodNames));

            var firstIndices = new int[orderedMethodNames.Length];
            for (var i = 0; i < orderedMethodNames.Length; i++)
            {
                var targetName = orderedMethodNames[i];
                var foundAt = -1;
                for (var stmtIndex = 0; stmtIndex < block.Statements.Count; stmtIndex++)
                {
                    if (DirectStatementCallsMethod(block.Statements[stmtIndex], targetName))
                    {
                        foundAt = stmtIndex;
                        break;
                    }
                }

                Assert.True(
                    foundAt >= 0,
                    "Expected unconditional top-level call to '" + targetName
                    + "' in block starting at line " + (block.GetLocation().GetLineSpan().StartLinePosition.Line + 1) + ".");
                firstIndices[i] = foundAt;
            }

            for (var i = 1; i < firstIndices.Length; i++)
            {
                Assert.True(
                    firstIndices[i] > firstIndices[i - 1],
                    "Expected unconditional top-level call to '" + orderedMethodNames[i]
                    + "' strictly after '" + orderedMethodNames[i - 1]
                    + "' (found at statement indices " + firstIndices[i] + " and " + firstIndices[i - 1] + ").");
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
            if (!(statement is ExpressionStatementSyntax
                  || statement is LocalDeclarationStatementSyntax
                  || statement is ReturnStatementSyntax))
            {
                return false;
            }

            return CollectUnconditionalInvocations(statement)
                .Any(inv => string.Equals(ExtractInvokedMethodName(inv), methodName, StringComparison.Ordinal));
        }

        private static IEnumerable<InvocationExpressionSyntax> CollectUnconditionalInvocations(SyntaxNode root)
        {
            var stack = new Stack<SyntaxNode>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                if (current is AnonymousFunctionExpressionSyntax
                    || current is LocalFunctionStatementSyntax
                    || current is QueryExpressionSyntax)
                {
                    continue;
                }

                if (current is InvocationExpressionSyntax inv)
                    yield return inv;

                if (current is ConditionalExpressionSyntax ternary)
                {
                    stack.Push(ternary.Condition);
                    continue;
                }

                if (current is BinaryExpressionSyntax binary
                    && (binary.IsKind(SyntaxKind.LogicalAndExpression)
                        || binary.IsKind(SyntaxKind.LogicalOrExpression)
                        || binary.IsKind(SyntaxKind.CoalesceExpression)))
                {
                    stack.Push(binary.Left);
                    continue;
                }

                if (current is AssignmentExpressionSyntax assign
                    && assign.IsKind(SyntaxKind.CoalesceAssignmentExpression))
                {
                    stack.Push(assign.Left);
                    continue;
                }

                if (current is ConditionalAccessExpressionSyntax condAccess)
                {
                    stack.Push(condAccess.Expression);
                    continue;
                }

                if (current is SwitchExpressionSyntax switchExpr)
                {
                    stack.Push(switchExpr.GoverningExpression);
                    continue;
                }

                foreach (var child in current.ChildNodes())
                    stack.Push(child);
            }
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
            if (typeSyntax == null || string.IsNullOrWhiteSpace(expectedTypeName))
                return false;

            var normalizedExpected = NormalizeSyntax(expectedTypeName);
            var normalizedActual = NormalizeSyntax(typeSyntax.ToString());
            if (string.Equals(normalizedActual, normalizedExpected, StringComparison.Ordinal))
                return true;

            var expectsGenericArgs = normalizedExpected.IndexOf('<') >= 0;
            if (typeSyntax is GenericNameSyntax generic)
            {
                return expectsGenericArgs
                    ? string.Equals(normalizedActual, normalizedExpected, StringComparison.Ordinal)
                    : string.Equals(generic.Identifier.ValueText, normalizedExpected, StringComparison.Ordinal);
            }

            if (typeSyntax is SimpleNameSyntax simple)
                return string.Equals(simple.Identifier.ValueText, normalizedExpected, StringComparison.Ordinal);

            if (typeSyntax is QualifiedNameSyntax qualified)
            {
                var rightNormalized = NormalizeSyntax(qualified.Right.ToString());
                if (string.Equals(rightNormalized, normalizedExpected, StringComparison.Ordinal))
                    return true;
                return !expectsGenericArgs
                    && string.Equals(qualified.Right.Identifier.ValueText, normalizedExpected, StringComparison.Ordinal);
            }

            if (typeSyntax is AliasQualifiedNameSyntax aliasQualified)
                return MatchesTypeName(aliasQualified.Name, normalizedExpected);

            return false;
        }

        private static TypeSyntax TryInferTargetTypeSyntax(ImplicitObjectCreationExpressionSyntax implicitCreation)
        {
            var parent = implicitCreation.Parent;
            while (parent is ParenthesizedExpressionSyntax)
                parent = parent.Parent;

            if (parent is EqualsValueClauseSyntax equals)
            {
                if (equals.Parent is VariableDeclaratorSyntax varDecl
                    && varDecl.Parent is VariableDeclarationSyntax declaration
                    && !declaration.Type.IsVar)
                {
                    return declaration.Type;
                }
                if (equals.Parent is PropertyDeclarationSyntax prop)
                    return prop.Type;
                if (equals.Parent is ParameterSyntax param)
                    return param.Type;
            }

            if (parent is CastExpressionSyntax cast)
                return cast.Type;

            if (parent is ArrowExpressionClauseSyntax arrow)
            {
                if (arrow.Parent is MethodDeclarationSyntax method)
                    return method.ReturnType;
                if (arrow.Parent is PropertyDeclarationSyntax prop)
                    return prop.Type;
                if (arrow.Parent is LocalFunctionStatementSyntax localFn)
                    return localFn.ReturnType;
            }

            if (parent is ReturnStatementSyntax)
            {
                var enclosing = parent.Ancestors().FirstOrDefault(a =>
                    a is MethodDeclarationSyntax
                    || a is PropertyDeclarationSyntax
                    || a is LocalFunctionStatementSyntax
                    || a is AnonymousFunctionExpressionSyntax);
                if (enclosing is MethodDeclarationSyntax method)
                    return method.ReturnType;
                if (enclosing is PropertyDeclarationSyntax prop)
                    return prop.Type;
                if (enclosing is LocalFunctionStatementSyntax localFn)
                    return localFn.ReturnType;
            }

            if (parent is AssignmentExpressionSyntax assign && assign.Right == implicitCreation)
                return TryResolveAssignedIdentifierType(assign.Left, assign);

            if (parent is InitializerExpressionSyntax initializer)
            {
                if (initializer.Parent is ArrayCreationExpressionSyntax arrayCreation)
                    return arrayCreation.Type.ElementType;
                if (initializer.Parent is ObjectCreationExpressionSyntax containerCreation)
                {
                    if (containerCreation.Type is GenericNameSyntax generic && generic.TypeArgumentList.Arguments.Count == 1)
                        return generic.TypeArgumentList.Arguments[0];
                    if (containerCreation.Type is QualifiedNameSyntax qualified
                        && qualified.Right is GenericNameSyntax qGeneric
                        && qGeneric.TypeArgumentList.Arguments.Count == 1)
                    {
                        return qGeneric.TypeArgumentList.Arguments[0];
                    }
                }
            }

            return null;
        }

        private static TypeSyntax TryResolveAssignedIdentifierType(ExpressionSyntax left, SyntaxNode site)
        {
            string targetName = null;
            if (left is IdentifierNameSyntax id)
                targetName = id.Identifier.ValueText;
            else if (left is MemberAccessExpressionSyntax ma && ma.Expression is ThisExpressionSyntax)
                targetName = ma.Name.Identifier.ValueText;

            if (string.IsNullOrEmpty(targetName))
                return null;

            foreach (var ancestor in site.Ancestors())
            {
                if (ancestor is BaseMethodDeclarationSyntax method)
                {
                    foreach (var local in method.DescendantNodes().OfType<VariableDeclarationSyntax>())
                    {
                        if (!local.Type.IsVar
                            && local.Variables.Any(v => string.Equals(v.Identifier.ValueText, targetName, StringComparison.Ordinal)))
                        {
                            return local.Type;
                        }
                    }
                    foreach (var param in method.ParameterList.Parameters)
                    {
                        if (string.Equals(param.Identifier.ValueText, targetName, StringComparison.Ordinal))
                            return param.Type;
                    }
                }
                else if (ancestor is TypeDeclarationSyntax typeDecl)
                {
                    foreach (var field in typeDecl.Members.OfType<FieldDeclarationSyntax>())
                    {
                        if (field.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, targetName, StringComparison.Ordinal)))
                            return field.Declaration.Type;
                    }
                    foreach (var prop in typeDecl.Members.OfType<PropertyDeclarationSyntax>())
                    {
                        if (string.Equals(prop.Identifier.ValueText, targetName, StringComparison.Ordinal))
                            return prop.Type;
                    }
                    break;
                }
            }

            return null;
        }

        private static bool IsTargetIdentifier(ExpressionSyntax expression, string identifierName)
        {
            if (expression == null)
                return false;
            if (expression is ParenthesizedExpressionSyntax paren)
                return IsTargetIdentifier(paren.Expression, identifierName);
            if (expression is RefExpressionSyntax refExpr)
                return IsTargetIdentifier(refExpr.Expression, identifierName);
            if (expression is TupleExpressionSyntax tuple)
                return tuple.Arguments.Any(arg => IsTargetIdentifier(arg.Expression, identifierName));
            if (expression is IdentifierNameSyntax id)
                return string.Equals(id.Identifier.ValueText, identifierName, StringComparison.Ordinal);
            if (expression is MemberAccessExpressionSyntax access)
                return string.Equals(access.Name.Identifier.ValueText, identifierName, StringComparison.Ordinal);
            return false;
        }

        private static string ExtractNormalizedNamespaceName(NameSyntax name)
        {
            if (name == null)
                return string.Empty;
            if (name is AliasQualifiedNameSyntax alias)
            {
                var aliasName = alias.Alias.Identifier.ValueText;
                var inner = ExtractNormalizedNamespaceName(alias.Name);
                return string.Equals(aliasName, "global", StringComparison.Ordinal)
                    ? inner
                    : aliasName + "::" + inner;
            }
            if (name is QualifiedNameSyntax qualified)
                return ExtractNormalizedNamespaceName(qualified.Left) + "." + ExtractNormalizedNamespaceName(qualified.Right);
            if (name is SimpleNameSyntax simple)
                return simple.Identifier.ValueText;
            return NormalizeSyntax(name.ToString());
        }

        private static string NormalizeNamespacePrefix(string namespacePrefix)
        {
            var trimmed = namespacePrefix.Trim();
            if (trimmed.StartsWith("global::", StringComparison.Ordinal))
                trimmed = trimmed.Substring("global::".Length);
            var segments = trimmed.Split('.');
            for (var i = 0; i < segments.Length; i++)
            {
                var seg = segments[i].Trim();
                if (seg.StartsWith("@", StringComparison.Ordinal))
                    seg = seg.Substring(1);
                segments[i] = seg;
            }
            return string.Join(".", segments);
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
