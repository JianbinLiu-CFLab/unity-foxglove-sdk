// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime/Unity.RerunSDK.Core.Tests
// Purpose: Verifies that the package refuses to compile next to the Foxglove SDK.

using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

/// <summary>
/// Regression tests for the package exclusivity guard.
/// </summary>
public class PackageExclusivityTests
{
    [Theory]
    [InlineData("dev.terun.foxglove")]
    [InlineData("dev.unity2foxglove.sdk")]
    public void Compilation_fails_with_both_package_names_when_the_foxglove_sdk_is_installed(string package)
    {
        var error = Assert.Single(CompileGuard(SymbolDefinedBy(package)));
        Assert.Equal("CS1029", error.Id);
        Assert.Equal(
            "#error: 'Unity2Foxglove SDK (dev.terun.foxglove) and Unity2Rerun SDK (dev.terun.rerun) " +
            "cannot be installed in the same project. Remove one of them in Window > Package Manager.'",
            error.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Compilation_succeeds_when_rerun_is_installed_alone() => Assert.Empty(CompileGuard());

    private static Diagnostic[] CompileGuard(params string[] symbols)
    {
        var path = Path.Combine(RuntimeRoot(), "PackageExclusivity.cs");
        var tree = CSharpSyntaxTree.ParseText(
            File.ReadAllText(path),
            new CSharpParseOptions(preprocessorSymbols: symbols));
        return CSharpCompilation.Create(
                "Guard",
                new[] { tree },
                options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .GetDiagnostics()
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToArray();
    }

    private static string SymbolDefinedBy(string package)
    {
        using var asmdef = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(RuntimeRoot(), "Unity.RerunSDK.asmdef")));
        var entry = Assert.Single(
            asmdef.RootElement.GetProperty("versionDefines").EnumerateArray(),
            item => item.GetProperty("name").GetString() == package);
        Assert.Equal("", entry.GetProperty("expression").GetString());
        return entry.GetProperty("define").GetString()!;
    }

    private static string RuntimeRoot([CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", "..", "Runtime"));
}
