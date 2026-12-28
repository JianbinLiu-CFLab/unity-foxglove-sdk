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
        public async Task MultipleValidationFlagsFailInsteadOfRunningFirstMatch()
        {
            var result = await RunHarnessAsync(new[] { "--phase16", "--phase163-57" }, timeoutMilliseconds: 20_000);

            Assert.NotEqual(0, result.ExitCode);
            Assert.True(Regex.IsMatch(result.StandardError, Regex.Escape("Multiple validation flags"), RegexOptions.CultureInvariant), result.StandardError);
            Assert.True(Regex.IsMatch(result.StandardError, Regex.Escape("--phase16"), RegexOptions.CultureInvariant), result.StandardError);
            Assert.True(Regex.IsMatch(result.StandardError, Regex.Escape("--phase163-57"), RegexOptions.CultureInvariant), result.StandardError);
        }

        [Fact]
        public async Task RegisteredValidationRejectsUnknownTokenBeforeDelegate()
        {
            var result = await RunHarnessAsync(new[] { "--phase163-57", "--phase-typo" }, timeoutMilliseconds: 20_000);

            Assert.NotEqual(0, result.ExitCode);
            Assert.True(Regex.IsMatch(result.StandardError, Regex.Escape("Unexpected validation argument"), RegexOptions.CultureInvariant), result.StandardError);
            Assert.False(Regex.IsMatch(result.StandardOutput, "checks passed", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), result.StandardOutput);
        }

        [Fact]
        public async Task RegisteredValidationRejectsDuplicateSelector()
        {
            var result = await RunHarnessAsync(new[] { "--phase163-57", "--phase163-57" }, timeoutMilliseconds: 20_000);

            Assert.NotEqual(0, result.ExitCode);
            Assert.True(Regex.IsMatch(result.StandardError, "exactly once", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), result.StandardError);
        }

        [Fact]
        public async Task ListValidationsRejectsConflictingArguments()
        {
            var result = await RunHarnessAsync(new[] { "--list-validations", "--phase163-57" }, timeoutMilliseconds: 20_000);

            Assert.NotEqual(0, result.ExitCode);
            Assert.True(Regex.IsMatch(result.StandardError, "cannot be combined", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), result.StandardError);
        }

        [Fact]
        public async Task ServeRejectsConflictingValidationSelector()
        {
            var result = await RunHarnessAsync(new[] { "--serve", "--phase163-57" }, timeoutMilliseconds: 20_000);

            Assert.NotEqual(0, result.ExitCode);
            Assert.True(Regex.IsMatch(result.StandardError, "cannot be combined", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), result.StandardError);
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
        public async Task Phase91GenerationFailuresWriteFailLineToStderr()
        {
            var tempDir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "phase140_35_" + Guid.NewGuid().ToString("N")));
            try
            {
                var result = await RunHarnessAsync(new[] { "--phase91-ros2-cdr-mcap", tempDir.FullName }, timeoutMilliseconds: 20_000);

                Assert.NotEqual(0, result.ExitCode);
                Assert.True(Regex.IsMatch(result.StandardError, Regex.Escape("[FAIL]"), RegexOptions.CultureInvariant), result.StandardError);
                Assert.False(Regex.IsMatch(result.StandardOutput, Regex.Escape("[FAIL]"), RegexOptions.CultureInvariant), result.StandardOutput);
            }
            finally
            {
                tempDir.Delete(recursive: true);
            }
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

        [Fact]
        public async Task ListValidationsIncludesLegacyManualToolFlags()
        {
            var result = await RunHarnessAsync(new[] { "--list-validations" }, timeoutMilliseconds: 20_000);

            Assert.Equal(0, result.ExitCode);
            foreach (var flag in new[]
            {
                "--phase97-health",
                "--phase98-sample-send-all",
                "--phase98-live",
                "--phase99-live",
                "--phase94-bridge-send",
                "--phase91-ros2-cdr-mcap",
                "--phase92-ros2-product-mcap",
                "--phase93-ros2-full-mcap",
                "--phase93-inspect-mcap",
                "--phase68-indexed-reader-smoke",
                "--phase44-all-schemas-mcap",
                "--phase139b-remote-data-loader-server",
            })
            {
                Assert.True(Regex.IsMatch(result.StandardOutput, Regex.Escape(flag), RegexOptions.CultureInvariant), flag);
            }
        }

        private static async Task VerifyFoxgloveSessionCompositionHasValidSyntaxAndContainsAllMethodsAsync()
        {
            var repoRoot = FindRepoRoot();
            var project = Path.Combine(repoRoot, "Packages", "dev.unity2foxglove.sdk", "Tests", "Runtime", "FoxgloveSdk.Tests.csproj");
            await EnsureHarnessBuiltAsync(repoRoot, project);
            var assembly = Assembly.LoadFrom(Path.Combine(
                repoRoot, "build", "Tests", "default", "Debug", "net10.0", "FoxgloveSdk.Tests.dll"));
            var helper = assembly.GetType("Unity.FoxgloveSDK.Tests.PhaseValidationSourceHelpers", throwOnError: true);
            var source = (string)helper.GetMethod("ReadFoxgloveSessionSources").Invoke(null, null);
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
        }
    }
}
