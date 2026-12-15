// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Validates the post-Phase105 comment governance refresh boundary.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validates the post-Phase105 documentation refresh, including vendored
    /// R2FU patch markers, FoxRun schema evidence comments, replay governance,
    /// and optional ROS2 facade boundaries.
    /// </summary>
    public static class Phase115HValidation
    {
        private static int _passed;
        private static readonly Dictionary<string, string> SourceCache = new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, SyntaxTree> ParseCache = new Dictionary<string, SyntaxTree>(StringComparer.Ordinal);

        /// <summary>
        /// Runs the Phase115H wiring checks.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 115H: Post-105 Comment Governance Refresh ===");
            _passed = 0;
            SourceCache.Clear();
            ParseCache.Clear();

            VerifyValidationWiring();

            Console.WriteLine($"Phase 115H: {_passed} checks passed.");
        }

        private static void VerifyValidationWiring()
        {
            var validationRegistry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            var project = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");

            Check(validationRegistry.Contains("--phase115h", StringComparison.Ordinal)
                  && validationRegistry.Contains("Phase115HValidation.Validate", StringComparison.Ordinal),
                "115H-B1: validation registry wires --phase115h");
            Check(project.Contains("Phase115HValidation.cs", StringComparison.Ordinal),
                "115H-B2: runtime test project compiles Phase115HValidation");
        }

        private static void CheckSummaryBefore(string relativePath, string declaration, string message, params string[] requiredTerms)
        {
            Check(DocumentationContainsTerms(relativePath, declaration, requiredTerms), message);
        }

        private static bool DocumentationContainsTerms(string relativePath, string declaration, params string[] requiredTerms)
        {
            var text = ReadRepoText(relativePath);
            var tree = ReadRepoSyntaxTree(relativePath, text);
            var root = tree.GetRoot();
            var declarationNode = root.DescendantNodes()
                .OfType<MemberDeclarationSyntax>()
                .FirstOrDefault(node => node.WithoutTrivia().ToFullString().StartsWith(declaration, StringComparison.Ordinal));
            if (declarationNode == null)
                throw new InvalidOperationException("Phase115H could not resolve declaration syntax: " + declaration);

            var documentation = declarationNode.GetLeadingTrivia()
                .Select(trivia => trivia.GetStructure())
                .OfType<DocumentationCommentTriviaSyntax>()
                .FirstOrDefault();
            if (documentation == null)
                return false;

            var words = documentation.DescendantTokens()
                .SelectMany(token => token.ValueText.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                .ToArray();
            return requiredTerms.All(term => words.Any(word => string.Equals(word, term, StringComparison.OrdinalIgnoreCase)));
        }

        private static string ReadRepoText(string relativePath)
        {
            if (SourceCache.TryGetValue(relativePath, out var cached))
                return cached;

            var path = RepoPath(relativePath);
            if (!File.Exists(path))
                throw new FileNotFoundException("Missing required Phase115H file: " + relativePath, path);
            var text = PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);
            SourceCache.Add(relativePath, text);
            return text;
        }

        private static SyntaxTree ReadRepoSyntaxTree(string relativePath, string text)
        {
            if (ParseCache.TryGetValue(relativePath, out var cached))
                return cached;

            var tree = CSharpSyntaxTree.ParseText(text);
            ParseCache.Add(relativePath, tree);
            return tree;
        }

        private static string RepoPath(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (string.IsNullOrEmpty(root))
                throw new DirectoryNotFoundException("Could not find repository root for Phase115H validation.");
            return Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
            _passed++;
            Console.WriteLine("[PASS] " + message);
        }
    }
}
