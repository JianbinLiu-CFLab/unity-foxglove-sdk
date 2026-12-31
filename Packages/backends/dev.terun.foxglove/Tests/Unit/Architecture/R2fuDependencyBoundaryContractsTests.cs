// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Tests;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{
    [Trait("Domain", "Architecture")]
    public sealed class R2fuDependencyBoundaryContractsTests
    {
        private static readonly HashSet<string> NonCSharpTextExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".asmdef", ".json", ".md", ".txt", ".yml", ".yaml", ".xml", ".props", ".csproj", ".uxml", ".uss"
        };

        [Fact]
        public void CoreSdkNonCSharpAssetsHaveNoHardR2fuDependency()
        {
            var sdkRoot = Path.Combine(TestSources.RepoRoot, "Packages/backends/dev.terun.foxglove");
            var scanTargets = new[]
            {
                Path.Combine(sdkRoot, "Runtime"),
                Path.Combine(sdkRoot, "Editor"),
                Path.Combine(sdkRoot, "Samples~"),
                Path.Combine(sdkRoot, "package.json")
            };
            var forbidden = new Regex(
                @"(?:using\s+ROS2;|namespace\s+ROS2\b|\bROS2UnityComponent\b|\bROS2Node\b|\bstd_msgs\.msg\b|\bRos2ForUnity\b)",
                RegexOptions.CultureInvariant);

            var files = new List<string>();
            foreach (var target in scanTargets)
            {
                if (File.Exists(target))
                    files.Add(target);
                else if (Directory.Exists(target))
                    files.AddRange(Directory.GetFiles(target, "*.*", SearchOption.AllDirectories)
                        .Where(path => NonCSharpTextExtensions.Contains(Path.GetExtension(path))));
            }

            Assert.NotEmpty(files);
            foreach (var file in files)
            {
                var match = forbidden.Match(File.ReadAllText(file));
                Assert.False(match.Success,
                    $"Unexpected hard R2FU reference '{match.Value}' in {Path.GetRelativePath(TestSources.RepoRoot, file)}");
            }
        }

        [Fact]
        public void OptionalRos2RuntimeIsolatesUnityAndUpstreamRos2References()
        {
            var optionalRuntime = Path.Combine(TestSources.RepoRoot,
                "Packages/ros2/dev.terun.ros2.native/Runtime");
            var nativePrefix = Path.Combine(optionalRuntime, "Native") + Path.DirectorySeparatorChar;
            var forbiddenIdentifiers = new HashSet<string>(StringComparer.Ordinal)
            {
                "GameObject", "ROS2", "ROS2UnityComponent", "ROS2Node", "std_msgs", "ros2cs"
            };
            var csFiles = Directory.GetFiles(optionalRuntime, "*.cs", SearchOption.AllDirectories)
                .Where(path => !path.StartsWith(nativePrefix, StringComparison.OrdinalIgnoreCase))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            Assert.NotEmpty(csFiles);

            var emptySymbols = CSharpParseOptions.Default.WithPreprocessorSymbols(Array.Empty<string>());
            var unitySymbols = CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_5_3_OR_NEWER");

            foreach (var file in csFiles)
            {
                var rel = Path.GetRelativePath(TestSources.RepoRoot, file).Replace('\\', '/');
                var text = File.ReadAllText(file);
                var withoutUnity = CSharpSyntaxTree.ParseText(text, emptySymbols, file).GetRoot();
                var withUnity = CSharpSyntaxTree.ParseText(text, unitySymbols, file).GetRoot();

                foreach (var root in new[] { withoutUnity, withUnity })
                {
                    Assert.DoesNotContain(root.DescendantTokens(),
                        token => forbiddenIdentifiers.Contains(token.ValueText));
                }

                // UnityEngine is forbidden everywhere outside Runtime/Native, except TerunRos2Qos.cs
                // where it must be strictly guarded behind #if UNITY_5_3_OR_NEWER.
                Assert.DoesNotContain(withoutUnity.DescendantTokens(),
                    token => token.ValueText == "UnityEngine");

                if (string.Equals(rel, "Packages/ros2/dev.terun.ros2.native/Runtime/TerunRos2Qos.cs", StringComparison.Ordinal))
                {
                    var directives = withUnity.DescendantTrivia()
                        .Where(t => t.IsKind(SyntaxKind.IfDirectiveTrivia))
                        .Select(t => t.GetStructure())
                        .OfType<IfDirectiveTriviaSyntax>()
                        .ToArray();
                    Assert.Contains(directives, directive =>
                        SyntaxFactory.AreEquivalent(directive.Condition, SyntaxFactory.ParseExpression("UNITY_5_3_OR_NEWER")));
                }
                else
                {
                    Assert.DoesNotContain(withUnity.DescendantTokens(),
                        token => token.ValueText == "UnityEngine");
                }
            }

            var jsonFiles = Directory.GetFiles(optionalRuntime, "*.asmdef", SearchOption.AllDirectories)
                .Where(path => !path.StartsWith(nativePrefix, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            foreach (var jsonFile in jsonFiles)
            {
                using var doc = JsonDocument.Parse(File.ReadAllBytes(jsonFile));
                if (doc.RootElement.TryGetProperty("references", out var refs) && refs.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in refs.EnumerateArray())
                    {
                        var val = item.GetString() ?? string.Empty;
                        Assert.DoesNotMatch(@"(?:UnityEngine|\bROS2\b|ros2cs)", val);
                    }
                }
            }
        }

        [Fact]
        public void FindCompanionPackageRootsDiscoversNestedPackagesWithoutDescendingIntoPackages()
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "u2f-nested-companion-pkgs-" + Guid.NewGuid().ToString("N"));
            try
            {
                var packagesRoot = Path.Combine(tempRoot, "Packages");
                var backendPkg = Path.Combine(packagesRoot, "backends", "dev.example.pkg");
                var innerFakeCompanion = Path.Combine(backendPkg, "Tests", "Fixtures", "dev.terun.ros2.fake");
                var ros2Adapter = Path.Combine(packagesRoot, "ros2", "dev.terun.ros2.native");
                var ros2Runtime = Path.Combine(packagesRoot, "ros2", "runtimes", "dev.terun.ros2.runtime.jazzy.win64");
                var unrelatedRuntime = Path.Combine(packagesRoot, "ros2", "runtimes", "dev.example.pkg");

                foreach (var pkg in new[] { backendPkg, innerFakeCompanion, ros2Adapter, ros2Runtime, unrelatedRuntime })
                {
                    Directory.CreateDirectory(pkg);
                    File.WriteAllText(Path.Combine(pkg, "package.json"), "{}");
                }

                var discovered = FindCompanionPackageRoots(packagesRoot, "dev.terun.ros2.")
                    .Select(path => Path.GetRelativePath(packagesRoot, path).Replace('\\', '/'))
                    .OrderBy(path => path, StringComparer.Ordinal)
                    .ToArray();

                Assert.Equal(
                    new[]
                    {
                        "ros2/dev.terun.ros2.native",
                        "ros2/runtimes/dev.terun.ros2.runtime.jazzy.win64",
                    },
                    discovered);
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
        }

        [Fact]
        public void OptionalRos2GuardHelperEnforcesPreprocessorBranchRules()
        {
            const string define = "UNITY2FOXGLOVE_ROS2_FOR_UNITY";
            var tokens = PhaseRos2ForUnityValidationHelpers.R2fuGuardTokens;

            const string editorOnly = "#if UNITY_EDITOR\nusing ROS2;\n#endif";
            Assert.False(PhaseRos2ForUnityValidationHelpers.AllR2fuReferencesAreGuarded(editorOnly, define, tokens, out _));
            Assert.NotNull(FindUnguardedR2fuReferenceInCSharp(editorOnly));

            const string r2fuOnly = "#if UNITY2FOXGLOVE_ROS2_FOR_UNITY\nusing ROS2;\n#endif";
            Assert.True(PhaseRos2ForUnityValidationHelpers.AllR2fuReferencesAreGuarded(r2fuOnly, define, tokens, out var okErr1), okErr1);
            Assert.Null(FindUnguardedR2fuReferenceInCSharp(r2fuOnly));

            const string editorAndR2fu = "#if UNITY_EDITOR && UNITY2FOXGLOVE_ROS2_FOR_UNITY\nusing ROS2;\n#endif";
            Assert.True(PhaseRos2ForUnityValidationHelpers.AllR2fuReferencesAreGuarded(editorAndR2fu, define, tokens, out var okErr2), okErr2);
            Assert.Null(FindUnguardedR2fuReferenceInCSharp(editorAndR2fu));

            const string editorOrR2fu = "#if UNITY_EDITOR || UNITY2FOXGLOVE_ROS2_FOR_UNITY\nusing ROS2;\n#endif";
            Assert.False(PhaseRos2ForUnityValidationHelpers.AllR2fuReferencesAreGuarded(editorOrR2fu, define, tokens, out _));
            Assert.NotNull(FindUnguardedR2fuReferenceInCSharp(editorOrR2fu));
        }

        private static string[] FindCompanionPackageRoots(string packagesRoot, string prefix)
        {
            var results = new List<string>();
            CollectPackageRoots(packagesRoot, prefix, results);
            results.Sort(StringComparer.Ordinal);
            return results.ToArray();
        }

        private static void CollectPackageRoots(string directory, string prefix, List<string> results)
        {
            foreach (var subDir in Directory.EnumerateDirectories(directory).OrderBy(path => path, StringComparer.Ordinal))
            {
                if (File.Exists(Path.Combine(subDir, "package.json")))
                {
                    if (Path.GetFileName(subDir).StartsWith(prefix, StringComparison.Ordinal))
                        results.Add(subDir);
                }
                else
                {
                    CollectPackageRoots(subDir, prefix, results);
                }
            }
        }

        private static string FindUnguardedR2fuReferenceInCSharp(string content)
        {
            const string r2fuDefine = "UNITY2FOXGLOVE_ROS2_FOR_UNITY";
            var baselineRoot = CSharpSyntaxTree.ParseText(content).GetRoot();
            var otherSymbols = baselineRoot.DescendantTrivia(descendIntoTrivia: true)
                .Select(trivia => trivia.GetStructure())
                .Where(structure => structure is IfDirectiveTriviaSyntax || structure is ElifDirectiveTriviaSyntax)
                .SelectMany(directive => directive.DescendantNodes().OfType<IdentifierNameSyntax>())
                .Select(id => id.Identifier.ValueText)
                .Where(name => !string.Equals(name, r2fuDefine, StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();

            // Fail closed if a single file ever introduces more than 10 distinct non-R2FU preprocessor symbols.
            Assert.True(
                otherSymbols.Length <= 10,
                $"Too many distinct non-R2FU preprocessor symbols ({otherSymbols.Length}) for exhaustive truth-table check.");

            var combinations = 1 << otherSymbols.Length;
            var activeSymbols = new List<string>(otherSymbols.Length);
            var guardIdentifiers = PhaseRos2ForUnityValidationHelpers.R2fuGuardTokens
                .Select(token => token.Replace("using ", string.Empty).Replace("namespace ", string.Empty).TrimEnd(';', '<'))
                .ToHashSet(StringComparer.Ordinal);
            for (var mask = 0; mask < combinations; mask++)
            {
                activeSymbols.Clear();
                for (var bit = 0; bit < otherSymbols.Length; bit++)
                {
                    if ((mask & (1 << bit)) != 0)
                        activeSymbols.Add(otherSymbols[bit]);
                }

                var root = CSharpSyntaxTree.ParseText(
                    content,
                    CSharpParseOptions.Default.WithPreprocessorSymbols(activeSymbols)).GetRoot();
                var badUsing = root.DescendantNodes()
                    .OfType<UsingDirectiveSyntax>()
                    .Any(u => string.Equals(u.Name?.ToString(), "ROS2", StringComparison.Ordinal));
                var badNamespace = root.DescendantNodes()
                    .OfType<NamespaceDeclarationSyntax>()
                    .Any(ns => string.Equals(ns.Name?.ToString(), "ROS2", StringComparison.Ordinal));
                var badId = root.DescendantNodes()
                    .OfType<SimpleNameSyntax>()
                    .FirstOrDefault(id => guardIdentifiers.Contains(id.Identifier.ValueText));
                if (badUsing || badNamespace || badId != null)
                {
                    var label = badUsing ? "using ROS2;" : badNamespace ? "namespace ROS2" : badId.Identifier.ValueText;
                    var config = activeSymbols.Count == 0 ? "<none>" : string.Join(",", activeSymbols);
                    return $"{label} (active when symbols=[{config}], {r2fuDefine}=false)";
                }
            }

            return null;
        }
    }
}
