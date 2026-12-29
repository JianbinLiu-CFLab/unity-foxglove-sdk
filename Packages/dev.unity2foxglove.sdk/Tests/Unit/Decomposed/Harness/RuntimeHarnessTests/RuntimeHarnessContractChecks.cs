// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Runtime validation harness behavior and Roslyn AST structure checks.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    public partial class RuntimeHarnessTests
    {
        [Fact]
        public async Task UnknownFlagFailsInsteadOfRunningDefaultSuite()
        {
            var result = await RunHarnessAsync(new[] { "--phase-typo" }, timeoutMilliseconds: 20_000);

            Assert.NotEqual(0, result.ExitCode);
            Assert.True(Regex.IsMatch(result.StandardError, "unknown", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), result.StandardError);
        }

        [Fact]
        public async Task ServeRejectsNonIntegerPortWithoutStartingServer()
        {
            var result = await RunHarnessAsync(new[] { "--serve", "--port", "not-a-number" }, timeoutMilliseconds: 10_000);

            Assert.NotEqual(0, result.ExitCode);
            Assert.True(Regex.IsMatch(result.StandardError, Regex.Escape("--port"), RegexOptions.CultureInvariant), result.StandardError);
            Assert.True(
                Regex.IsMatch(result.StandardError, "integer|cannot be combined", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
                result.StandardError);
        }

        [Fact]
        public async Task ServeIsDisabledInCiEnvironment()
        {
            var result = await RunHarnessAsync(
                new[] { "--serve" },
                timeoutMilliseconds: 10_000,
                environment: new Dictionary<string, string>
                {
                    ["CI"] = "true",
                    ["GITHUB_ACTIONS"] = "false",
                    ["TF_BUILD"] = "false",
                    ["BUILD_BUILDID"] = ""
                });

            Assert.NotEqual(0, result.ExitCode);
            Assert.True(Regex.IsMatch(result.StandardError, Regex.Escape("--serve"), RegexOptions.CultureInvariant), result.StandardError);
            Assert.True(Regex.IsMatch(result.StandardError, Regex.Escape("--serve is manual-only"), RegexOptions.CultureInvariant), result.StandardError);
        }

        [Fact]
        public async Task ServeRejectsMissingPortValue()
        {
            var result = await RunHarnessAsync(new[] { "--serve", "--port" }, timeoutMilliseconds: 20_000);

            Assert.NotEqual(0, result.ExitCode);
            Assert.True(Regex.IsMatch(result.StandardError, Regex.Escape("--port"), RegexOptions.CultureInvariant), result.StandardError);
        }

        [Fact]
        public async Task TimedOutHarnessReportsOutputAfterDrainingKilledProcess()
        {
            var environment = new Dictionary<string, string>
            {
                ["CI"] = "false",
                ["GITHUB_ACTIONS"] = "false",
                ["TF_BUILD"] = "false",
                ["BUILD_BUILDID"] = ""
            };

            var error = await Assert.ThrowsAsync<TimeoutException>(() =>
                RunHarnessAsync(
                    new[] { "--serve", "--port", "0" },
                    timeoutMilliseconds: 1_000,
                    environment: environment));

            Assert.True(Regex.IsMatch(error.Message, Regex.Escape("Standard output:"), RegexOptions.CultureInvariant), error.Message);
            Assert.True(Regex.IsMatch(error.Message, Regex.Escape("Standard error:"), RegexOptions.CultureInvariant), error.Message);
        }

        [Fact]
        public async Task DemoFlagsRequireServe()
        {
            foreach (var flag in new[] { "--demo", "--demo3d" })
            {
                var result = await RunHarnessAsync(new[] { flag }, timeoutMilliseconds: 20_000);
                Assert.NotEqual(0, result.ExitCode);
                Assert.True(Regex.IsMatch(result.StandardError, Regex.Escape("--demo and --demo3d require --serve."), RegexOptions.CultureInvariant), result.StandardError);
            }
        }

        [Fact]
        public async Task DemoAndDemo3dCannotRunTogether()
        {
            var result = await RunHarnessAsync(new[] { "--serve", "--demo", "--demo3d" }, timeoutMilliseconds: 10_000);

            Assert.NotEqual(0, result.ExitCode);
            Assert.True(Regex.IsMatch(result.StandardError, Regex.Escape("cannot be used together"), RegexOptions.CultureInvariant), result.StandardError);
        }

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
            var sessionRoot = Path.Combine(repoRoot, "Packages", "dev.unity2foxglove.sdk", "Runtime", "Core", "Session");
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
    }
}
