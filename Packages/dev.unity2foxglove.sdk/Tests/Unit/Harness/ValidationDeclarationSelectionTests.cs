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
