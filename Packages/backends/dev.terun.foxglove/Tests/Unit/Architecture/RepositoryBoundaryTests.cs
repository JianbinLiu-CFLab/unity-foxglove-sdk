// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{
    [Trait("Domain", "Architecture")]
    public sealed class RepositoryBoundaryTests
    {
        [Fact]
        public void RepositoryGitIgnoreIgnoresGeneratedTerunArtifactsWithoutGlobalExcludesPollution()
        {
            var repoRoot = LocateBoundaryRepoRoot();

            Assert.Equal(0, RunIsolatedGitCheckIgnore(repoRoot, "Unity2Foxglove/Assets/Generated/Terun/probe.cs"));
            Assert.Equal(0, RunIsolatedGitCheckIgnore(repoRoot, "Unity2Foxglove/Assets/Generated.meta"));
            // Negative control: tracked SDK package manifest must NOT be ignored by repository .gitignore.
            Assert.Equal(1, RunIsolatedGitCheckIgnore(repoRoot, "Packages/backends/dev.terun.foxglove/package.json"));
        }

        [Fact]
        public void CoreTerunContractSourcesCarryNoSymbolReferencesToDebugOverlayOrSchemaInfoRegistry()
        {
            var repoRoot = LocateBoundaryRepoRoot();
            var contractFiles = new[]
            {
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Attributes/TerunAttribute.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveLogHub/FoxgloveLogHub.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/FoxgloveSourceEmitter.cs",
            };

            foreach (var relPath in contractFiles)
            {
                var fullPath = Path.Combine(repoRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert.True(File.Exists(fullPath), "Missing contract file: " + relPath);
                var root = CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath)).GetRoot();
                var identifiers = root.DescendantNodes()
                    .OfType<IdentifierNameSyntax>()
                    .Select(id => id.Identifier.ValueText)
                    .ToHashSet(StringComparer.Ordinal);

                Assert.DoesNotContain("FoxgloveDebugOverlay", identifiers);
                Assert.DoesNotContain("TerunSchemaInfoRegistry", identifiers);
            }
        }

        private static int RunIsolatedGitCheckIgnore(string repoRoot, string relativePath)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "git",
                Arguments = $"-c core.excludesFile= check-ignore --no-index -q \"{relativePath}\"",
                WorkingDirectory = repoRoot,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            using var process = Process.Start(startInfo);
            Assert.NotNull(process);
            Assert.True(process.WaitForExit(10_000), "git check-ignore timed out.");
            return process.ExitCode;
        }

        private static string LocateBoundaryRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
