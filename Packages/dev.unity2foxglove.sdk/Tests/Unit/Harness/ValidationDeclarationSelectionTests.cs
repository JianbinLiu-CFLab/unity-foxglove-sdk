// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class ValidationDeclarationSelectionTests
    {
        [Fact]
        public void OverloadsAndExpressionBodiesResolveOnlyTheirOwnDeclaration()
        {
            const string first = "public int Measure() => Measure(0);";
            const string second = "public int Measure(int n) { var closing = \"}\"; return n; }";
            const string property = "public int FeatureCount => 2;";
            const string code = "class Example { " + first + second + property + " }";
            Assert.Throws<InvalidOperationException>(() => PhaseValidationSourceHelpers.SourceMethod(code, "Measure"));
            Assert.Throws<InvalidOperationException>(() => PhaseValidationSourceHelpers.SourceMethod(code, "Missing"));
            Assert.Equal(first, PhaseValidationSourceHelpers.SourceMethod(code, "public int Measure()"));
            Assert.Equal(second, PhaseValidationSourceHelpers.SourceMethod(code, "public int Measure(int n)"));
            Assert.Equal(property, PhaseValidationSourceHelpers.SourceProperty(code, "FeatureCount"));
        }

        [Fact]
        public void SourceHelpersAnchorDeclarationsAndFailClosedOnUnbalancedBodies()
        {
            const string source = @"class Sample
{
    // Target is declared below.
    void Caller()
    {
        var methodName = ""Target"";
        Target();
    }

    void Target()
    {
        var text = ""{ not a block }"";
        var literal = @""still { not a block }"";
        // } comment close
        /* { comment open */
        Other();
    }

    void Other()
    {
        Dangerous();
    }
}";
            var method = PhaseValidationSourceHelpers.SourceMethod(source, "Target");
            Assert.StartsWith("void Target()", method.TrimStart(), StringComparison.Ordinal);
            Assert.Contains("Other();", method, StringComparison.Ordinal);
            Assert.DoesNotContain("Dangerous();", method, StringComparison.Ordinal);

            const string prefixedNames = @"class Sample
{
    void Target() { ExactName(); }
    void TargetExtended() { ExtendedName(); }
}";
            var exactPrefix = PhaseValidationSourceHelpers.SourceMethod(prefixedNames, "void Target");
            Assert.Contains("ExactName();", exactPrefix, StringComparison.Ordinal);
            Assert.DoesNotContain("ExtendedName();", exactPrefix, StringComparison.Ordinal);

            const string unbalanced = @"class Sample
{
    void Target()
    {
        var text = ""{"";

    void Other()
    {
        Dangerous();
    }";
            Assert.Throws<InvalidOperationException>(() =>
                PhaseValidationSourceHelpers.SourceMethodContains(unbalanced, "Target", "Dangerous();"));

            const string properties = @"class Sample
{
    int Target
    {
        get => _target;
        set { _target = value; InsideTarget(); }
    }

    int Other
    {
        set { Dangerous(); }
    }
}";
            var property = PhaseValidationSourceHelpers.SourceProperty(properties, "Target");
            Assert.Contains("InsideTarget();", property, StringComparison.Ordinal);
            Assert.DoesNotContain("Dangerous();", property, StringComparison.Ordinal);
        }

        [Fact]
        public void ConditionalDeclarationsUseOnlyTheRequestedSymbolSet()
        {
            const string active = "public int Measure() => 42;";
            const string other = "public int Measure() => 1;";
            var code = string.Join(Environment.NewLine, "class Example {", "#if UNITY_EDITOR && FEATURE",
                active, "#else", other, "#endif", "}");
            Assert.Equal(active, PhaseValidationSourceHelpers.SourceMethodWithPreprocessorSymbols(
                code, "Measure", "UNITY_EDITOR", "FEATURE"));
            Assert.Equal(other, PhaseValidationSourceHelpers.SourceMethodWithPreprocessorSymbols(
                code, "Measure", "UNITY_EDITOR"));
        }

        [Theory]
        [InlineData("third-party/open-h264/sample.meta", 0)]
        [InlineData("third-party-tools/open-h264/sample.meta", 1)]
        public void ThirdPartyWorkspaceIsIgnoredWithoutHidingSiblingSources(string file, int expected)
        {
            using var process = Process.Start(new ProcessStartInfo("git")
            {
                WorkingDirectory = TestSources.RepoRoot,
                UseShellExecute = false,
                CreateNoWindow = true,
                ArgumentList = { "-c", "core.excludesFile=", "check-ignore", "--no-index", "-q", "--", file }
            });
            Assert.True(process.WaitForExit(10000));
            Assert.Equal(expected, process.ExitCode);
        }
    }
}
