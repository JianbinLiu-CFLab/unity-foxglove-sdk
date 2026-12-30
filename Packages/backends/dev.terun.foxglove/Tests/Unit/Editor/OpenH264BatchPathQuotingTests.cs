// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Editor
{
    public sealed class OpenH264BatchPathQuotingTests
    {
        [Fact]
        public void QuoteBatchPathEscapesPercentAndDoubleQuotes()
        {
            var quote = CompileQuoteBatchPath();

            Assert.Equal("\"\"", quote(null));
            Assert.Equal("\"\"", quote(string.Empty));
            Assert.Equal("\"C:\\dir%%1\\tool%%.exe\"", quote("C:\\dir%1\\tool%.exe"));
            Assert.Equal("\"a\"\"b%%c\"", quote("a\"b%c"));
        }

        private static Func<string, string> CompileQuoteBatchPath()
        {
            var repoRoot = FindRepoRoot();
            var path = Path.Combine(
                repoRoot,
                "Packages", "backends", "dev.terun.foxglove",
                "Editor", "Publishers", "Decomposed", "OpenH264OfficialBinaryInstaller", "Helper.cs");
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(path));
            Assert.DoesNotContain(tree.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
            var method = tree.GetCompilationUnitRoot()
                .DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "QuoteBatchPath");
            var source = "public static class BatchPathProbe {\n"
                + "public static string Run(string value) => QuoteBatchPath(value);\n"
                + method.ToFullString()
                + "\n}";
            var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator);
            var compilation = CSharpCompilation.Create(
                "OpenH264BatchPathProbe",
                new[] { CSharpSyntaxTree.ParseText(source) },
                platform.Select(p => MetadataReference.CreateFromFile(p)),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var image = new MemoryStream();
            var emitted = compilation.Emit(image);
            Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
            return Assembly.Load(image.ToArray())
                .GetType("BatchPathProbe", throwOnError: true)
                .GetMethod("Run")
                .CreateDelegate<Func<string, string>>();
        }

        private static string FindRepoRoot()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return dir.FullName;
            }

            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
