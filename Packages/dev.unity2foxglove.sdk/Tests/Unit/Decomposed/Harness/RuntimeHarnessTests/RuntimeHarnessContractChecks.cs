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
        public void RunValidationRejectsEmptyDelegateBodies()
        {
            var root = LoadProgramTree().GetRoot();

            Assert.True(
                root.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(lit =>
                    lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && Regex.IsMatch(lit.Token.ValueText, Regex.Escape("validation delegate has no executable body"), RegexOptions.CultureInvariant))
                || root.DescendantNodes().OfType<InterpolatedStringTextSyntax>().Any(txt =>
                    Regex.IsMatch(txt.TextToken.ValueText, Regex.Escape("validation delegate has no executable body"), RegexOptions.CultureInvariant)));
            Assert.True(
                root.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma =>
                    string.Equals(ma.Name.Identifier.ValueText, "GetILAsByteArray", StringComparison.Ordinal))
                || root.DescendantNodes().OfType<MemberBindingExpressionSyntax>().Any(mb =>
                    string.Equals(mb.Name.Identifier.ValueText, "GetILAsByteArray", StringComparison.Ordinal)));
        }

        [Fact]
        public void RunValidationRestoresConsoleStateWithIndependentCleanup()
        {
            var root = LoadProgramTree().GetRoot();
            var invocations = root.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
            var assignments = root.DescendantNodes().OfType<AssignmentExpressionSyntax>().ToArray();

            Assert.True(invocations.Any(inv =>
                inv.Expression is IdentifierNameSyntax id
                && string.Equals(id.Identifier.ValueText, "TryCleanup", StringComparison.Ordinal)
                && inv.ArgumentList.Arguments.Count >= 1
                && SyntaxFactory.AreEquivalent(inv.ArgumentList.Arguments[0].Expression, SyntaxFactory.ParseExpression("() => classifiedOut.Flush()"))));
            Assert.True(invocations.Any(inv =>
                inv.Expression is IdentifierNameSyntax id
                && string.Equals(id.Identifier.ValueText, "TryCleanup", StringComparison.Ordinal)
                && inv.ArgumentList.Arguments.Count >= 1
                && SyntaxFactory.AreEquivalent(inv.ArgumentList.Arguments[0].Expression, SyntaxFactory.ParseExpression("() => classifiedError.Flush()"))));
            Assert.True(assignments.Any(a =>
                SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("originalOut.NewLine = originalOutNewLine"))));
            Assert.True(assignments.Any(a =>
                SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("originalError.NewLine = originalErrorNewLine"))));
        }

        [Fact]
        public void ValidationRegistryPublishesReadOnlyBackingStorage()
        {
            var root = LoadRuntimeSyntax("PhaseValidationRegistry.cs").GetRoot();

            Assert.True(root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv.Expression, SyntaxFactory.ParseExpression("Array.AsReadOnly"))
                && inv.ArgumentList.Arguments.Count == 1
                && inv.ArgumentList.Arguments[0].Expression is ImplicitArrayCreationExpressionSyntax or ArrayCreationExpressionSyntax));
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

        private static void VerifyRunTestsDoesNotOwnTempMcapHelperCleanup()
        {
            var method = LoadProgramTree()
                .GetRoot()
                .DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single(node => node.Identifier.ValueText == "RunTests");

            Assert.False(method.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("TempMcapHelper.Cleanup()"))));
        }

        private static void VerifyMainCleansTempMcapHelperInFinallyForAllEntrypoints()
        {
            var method = LoadProgramTree()
                .GetRoot()
                .DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single(node => node.Identifier.ValueText == "Main");

            var tryStatement = method.DescendantNodes().OfType<TryStatementSyntax>().SingleOrDefault();
            Assert.NotNull(tryStatement);
            Assert.True((tryStatement!.Finally?.Block.DescendantNodes().OfType<InvocationExpressionSyntax>() ?? Enumerable.Empty<InvocationExpressionSyntax>())
                .Any(inv => SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("TempMcapHelper.Cleanup()"))));
        }

        [Fact]
        public void RuntimeServerDisposesTimersWithCallbackDrain()
        {
            var root = LoadProgramTree().GetRoot();
            var invocations = root.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();

            Assert.True(invocations.Any(inv => SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("Interlocked.Exchange(ref stopping, 1)"))));
            Assert.True(invocations.Any(inv => SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("DisposeTimerAndWait(heartbeat)"))));
            Assert.True(invocations.Any(inv => SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("timer.Dispose(disposed)"))));
            Assert.True(invocations.Any(inv => SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("Volatile.Read(ref stopping)"))));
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

        private static void VerifyRuntimeGitLsFilesDrainsPipesBeforeTimedWait()
        {
            var root = LoadRuntimeSyntax("PhaseRos2ForUnityValidationHelpers.cs").GetRoot();
            var invocations = root.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();

            Assert.True(invocations.Any(inv =>
                inv.Expression is MemberAccessExpressionSyntax ma
                && string.Equals(ma.Name.Identifier.ValueText, "ReadToEndAsync", StringComparison.Ordinal)
                && inv.ArgumentList.Arguments.Count == 0));
            Assert.True(root.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v =>
                string.Equals(v.Identifier.ValueText, "GitLsFilesTimeoutMilliseconds", StringComparison.Ordinal))
                || root.DescendantNodes().OfType<IdentifierNameSyntax>().Any(id =>
                    string.Equals(id.Identifier.ValueText, "GitLsFilesTimeoutMilliseconds", StringComparison.Ordinal)));
            Assert.True(invocations.Any(inv =>
                SyntaxFactory.AreEquivalent(inv, SyntaxFactory.ParseExpression("process.Kill(entireProcessTree: true)"))));
        }

        [Fact]
        public void RuntimeSourceMethodScannerFailsClosedOnAmbiguousDeclarations()
        {
            var root = LoadRuntimeSyntax("PhaseValidationSourceHelpers.cs").GetRoot();
            var methods = root.DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
            var tryMethod = methods.Single(node => node.Identifier.ValueText == "TrySourceMethod");
            var invocation = Assert.IsType<InvocationExpressionSyntax>(tryMethod.ExpressionBody?.Expression);
            Assert.Equal("SourceDeclaration", invocation.Expression.ToString());
            Assert.Collection(
                invocation.ArgumentList.Arguments,
                argument => Assert.Equal("source", argument.Expression.ToString()),
                argument => Assert.Equal("methodName", argument.Expression.ToString()),
                argument => Assert.Equal("IsSourceMethodDeclaration", argument.Expression.ToString()),
                argument => Assert.Equal("CSharpParseOptions.Default", argument.Expression.ToString()));

            var requiredMethod = methods.Single(node => node.Identifier.ValueText == "SourceMethod");
            Assert.True(requiredMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(node => node.Expression.ToString() == "TrySourceMethod"));
            Assert.True(requiredMethod.DescendantNodes().OfType<ThrowStatementSyntax>()
                .Any(node => node.Expression?.ToString().StartsWith("new InvalidOperationException(", StringComparison.Ordinal) == true));

            Assert.True(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(ma =>
                SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("declaration.ContainsDiagnostics"))));
            Assert.True(root.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(b =>
                SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("matches.Length != 1"))));
            Assert.False(root.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                SyntaxFactory.AreEquivalent(inv.Expression, SyntaxFactory.ParseExpression("source.IndexOf"))
                && inv.ArgumentList.Arguments.Count >= 1
                && SyntaxFactory.AreEquivalent(inv.ArgumentList.Arguments[0].Expression, SyntaxFactory.ParseExpression("methodName"))));
        }

        [Fact]
        public void RegistryChecksDuplicateValidationNames()
        {
            var constructor = LoadRuntimeSyntax("PhaseValidationRegistry.cs")
                .GetRoot()
                .DescendantNodes()
                .OfType<ConstructorDeclarationSyntax>()
                .Single(node => node.Modifiers.Any(SyntaxKind.StaticKeyword));

            Assert.True(constructor.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(access => access.Name.Identifier.ValueText == "Name"));
        }

        [Fact]
        public void Phase32UsesNamespaceAndValidateEntryPoint()
        {
            var root = LoadRuntimeSyntax("Phase32Validation.cs").GetRoot();
            var declaration = root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(node => node.Identifier.ValueText == "Phase32Validation");

            Assert.True(root.DescendantNodes().OfType<NamespaceDeclarationSyntax>().Any(ns => ns.Name.ToString() == "Unity.FoxgloveSDK.Tests"));
            Assert.True(declaration.Modifiers.Any(token => token.IsKind(SyntaxKind.InternalKeyword)));
            Assert.True(declaration.Modifiers.Any(token => token.IsKind(SyntaxKind.StaticKeyword)));
            Assert.True(declaration.Members.OfType<MethodDeclarationSyntax>().Any(method => method.Identifier.ValueText == "Validate"));
        }

        [Fact]
        public void ServerCancelKeyPressHandlersAreUnregistered()
        {
            var root = LoadProgramTree().GetRoot();
            var unregisterCount = root.DescendantNodes().OfType<AssignmentExpressionSyntax>().Count(a =>
                a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                && SyntaxFactory.AreEquivalent(a.Left, SyntaxFactory.ParseExpression("Console.CancelKeyPress")));
            Assert.True(
                unregisterCount >= 2,
                "Server paths should unregister their CancelKeyPress handlers before returning.");
        }

        [Fact]
        public void RuntimeHarnessBuildRestoresBeforeNoRestoreBuild()
        {
            var source = File.ReadAllText(Path.Combine(
                FindRepoRoot(),
                "Packages",
                "dev.unity2foxglove.sdk",
                "Tests",
                "Unit",
                "Harness",
                "RuntimeHarnessTests.cs"));
            var root = CSharpSyntaxTree.ParseText(source).GetRoot();
            var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => string.Equals(m.Identifier.ValueText, "EnsureHarnessBuiltAsync", StringComparison.Ordinal));
            var literals = method.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(lit => lit.IsKind(SyntaxKind.StringLiteralExpression))
                .ToArray();
            var restoreLit = literals.FirstOrDefault(lit => string.Equals(lit.Token.ValueText, "restore", StringComparison.Ordinal));
            var buildLit = literals.FirstOrDefault(lit => string.Equals(lit.Token.ValueText, "build", StringComparison.Ordinal));

            Assert.NotNull(restoreLit);
            Assert.NotNull(buildLit);
            Assert.True(buildLit!.SpanStart > restoreLit!.SpanStart);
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
