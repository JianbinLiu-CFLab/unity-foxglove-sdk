// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Roslyn AST check verifying FoxgloveSession partial composition integrity.

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    public partial class FoxgloveSessionCompositionTests
    {
        private static Task VerifyFoxgloveSessionCompositionHasValidSyntaxAndContainsAllMethodsAsync()
        {
            var repoRoot = FindRepoRoot();
            var source = Unity.FoxgloveSDK.Tests.PhaseValidationSourceHelpers.ReadFoxgloveSessionSources();
            var syntax = CSharpSyntaxTree.ParseText(source);

            Assert.False(syntax.GetDiagnostics().Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
            var session = Assert.Single(
                syntax.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>(),
                declaration => declaration.Identifier.ValueText == "FoxgloveSession");
            var actual = session.Members.OfType<MethodDeclarationSyntax>()
                .Select(method => method.WithoutTrivia().NormalizeWhitespace().ToFullString()).ToArray();
            var sessionRoot = Path.Combine(repoRoot, "Packages", "backends", "dev.terun.foxglove", "Runtime", "Core", "Session");
            var expected = new[] { Path.Combine(sessionRoot, "FoxgloveSession.cs") }
                .Concat(Directory.GetFiles(Path.Combine(sessionRoot, "Decomposed", "FoxgloveSession"), "*.cs"))
                .SelectMany(path => CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot()
                    .DescendantNodes().OfType<ClassDeclarationSyntax>()
                    .Where(declaration => declaration.Identifier.ValueText == "FoxgloveSession")
                    .SelectMany(declaration => declaration.Members.OfType<MethodDeclarationSyntax>()))
                .Select(method => method.WithoutTrivia().NormalizeWhitespace().ToFullString()).ToArray();
            Assert.Equal(expected.OrderBy(method => method, StringComparer.Ordinal),
                actual.OrderBy(method => method, StringComparer.Ordinal));
            Assert.True(session.Members.OfType<MethodDeclarationSyntax>()
                .Any(method => method.Identifier.ValueText == "OnClientBinary"));
            return Task.CompletedTask;
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git"))
                    || File.Exists(Path.Combine(dir.FullName, ".git")))
                    return dir.FullName;
                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }
    }
}
