// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Architecture
// Purpose: Behavioral and structured-parser contract tests for gitignore, Roslyn isolation boundaries, docs, RViz config, and Unity scene GUIDs.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{
    public sealed class RepositoryBoundaryAndAssetGovernanceContractTests
    {
        private const string ReplayAdapterGuid = "745c54bef9ea4071a9b783828520c63d";
        private const string PlaceholderReplayAdapterGuid = "b3d0f1e2a4b5c6d7e8f9a0b1c2d3e4f5";
        private const string OptionalRos2Package = "Packages/dev.unity2foxglove.ros2forunity";

        [Fact]
        public void RepositoryGitIgnoreIgnoresGeneratedTerunArtifactsWithoutGlobalExcludesPollution()
        {
            var repoRoot = LocateBoundaryRepoRoot();

            Assert.Equal(0, RunIsolatedGitCheckIgnore(repoRoot, "Unity2Foxglove/Assets/Generated/Terun/probe.cs"));
            Assert.Equal(0, RunIsolatedGitCheckIgnore(repoRoot, "Unity2Foxglove/Assets/Generated.meta"));
            // Negative control: tracked SDK package manifest must NOT be ignored by repository .gitignore.
            Assert.Equal(1, RunIsolatedGitCheckIgnore(repoRoot, "Packages/dev.unity2foxglove.sdk/package.json"));
        }

        [Fact]
        public void CoreTerunContractSourcesCarryNoSymbolReferencesToDebugOverlayOrSchemaInfoRegistry()
        {
            var repoRoot = LocateBoundaryRepoRoot();
            var contractFiles = new[]
            {
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Attributes/TerunAttribute.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Terun/FoxgloveLogHub.cs",
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/FoxgloveSourceEmitter.cs",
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

        [Fact]
        public void SchemaEvidenceAndRuntimeSchemaInfoDocsDocumentRequiredModesAndBoundaries()
        {
            var repoRoot = LocateBoundaryRepoRoot();

            // 115B-E1: Schema evidence docs
            var phase115bDocs = new[]
            {
                "Packages/dev.unity2foxglove.sdk/Documentation~/en/08_MCAP_Recording_and_Replay.md",
                "Packages/dev.unity2foxglove.sdk/Documentation~/en/13_Schema_Coverage.md",
                "Packages/dev.unity2foxglove.sdk/Documentation~/zh/08_MCAP录制回放.md",
                "docs/research-shared-emitter-architecture.md",
            };
            var phase115bTerms = new[] { "Schema Evidence", "Off", "Warn", "Strict", ".schema", "Unity2Foxglove" };
            foreach (var relPath in phase115bDocs)
            {
                var content = LoadUtf8Text(repoRoot, relPath);
                AssertMarkdownDocumentsAllTerms(content, relPath, phase115bTerms, ignoreCase: false);
            }

            // 113-E1: Runtime schema info docs
            var phase113Docs = new[]
            {
                "Packages/dev.unity2foxglove.sdk/Documentation~/en/07_Terun_Zero_Code_Publishing.md",
                "Packages/dev.unity2foxglove.sdk/Documentation~/zh/07_Terun自动发布.md",
                "docs/research-shared-emitter-architecture.md",
            };
            var phase113Terms = new[] { "runtime schema info", "manifest hash", "Editor Play Mode", "MCAP" };
            foreach (var relPath in phase113Docs)
            {
                var content = LoadUtf8Text(repoRoot, relPath);
                AssertMarkdownDocumentsAllTerms(content, relPath, phase113Terms, ignoreCase: true);
            }
        }

        [Fact]
        public void Phase131RvizStandardVisualizationKitMetadataConfigDocsAndRosBoundariesHold()
        {
            var repoRoot = LocateBoundaryRepoRoot();

            // 131A-4: package.json sample description names all v1 topics
            using (var doc = JsonDocument.Parse(LoadUtf8Text(repoRoot, OptionalRos2Package + "/package.json")))
            {
                var samples = doc.RootElement.GetProperty("samples");
                var v1Entry = samples.EnumerateArray()
                    .Single(e => e.TryGetProperty("displayName", out var name)
                                 && string.Equals(name.GetString(), "RViz2 Standard Visualization v1", StringComparison.Ordinal));
                var desc = v1Entry.GetProperty("description").GetString() ?? string.Empty;
                AssertMarkdownDocumentsAllTerms(desc, "package.json sample description", new[] { "/tf", "/scan", "/points", "/markers" }, ignoreCase: false);
            }

            // 131C-1 / 131C-2: RViz config references map + v1 displays and avoids deferred message families
            var rvizPath = OptionalRos2Package + "/Samples~/RViz2 Standard Visualization v1/rviz2_standard_visualization.rviz";
            var rvizText = LoadUtf8Text(repoRoot, rvizPath);
            AssertMarkdownDocumentsAllTerms(
                rvizText,
                rvizPath,
                new[]
                {
                    "Fixed Frame: map",
                    "/tf", "/scan", "/points", "/markers",
                    "rviz_default_plugins/TF",
                    "rviz_default_plugins/LaserScan",
                    "rviz_default_plugins/PointCloud2",
                    "rviz_default_plugins/MarkerArray",
                },
                ignoreCase: false);
            AssertMarkdownExcludesAllTerms(
                rvizText,
                rvizPath,
                new[]
                {
                    "CameraInfo", "CompressedImage", "NavSatFix", "Odometry", "PoseStamped",
                    "rviz_default_plugins/Image", "sensor_msgs/msg/Image", "MCAP", "rosbag2",
                });

            // 131E-1, 131E-2, 131E-4, 131E-7, 131E-8, 131E-9: Docs & evidence template
            var optionalReadme = LoadUtf8Text(repoRoot, OptionalRos2Package + "/README.md");
            var sampleReadme = LoadUtf8Text(repoRoot, OptionalRos2Package + "/Samples~/RViz2 Standard Visualization v1/README.md");
            var evidence = LoadUtf8Text(repoRoot, "Scripts/smoke/ros2/evidence_templates/rviz2_standard_visualization_evidence_template.md");
            var pcReadme = LoadUtf8Text(repoRoot, OptionalRos2Package + "/Samples~/RViz2 PointCloud2 Acceptance/README.md");

            AssertMarkdownDocumentsAllTerms(
                optionalReadme,
                "optional package README",
                new[] { "RViz2 Standard Visualization v1", "/tf", "/scan", "/points", "/markers" },
                ignoreCase: false);
            AssertMarkdownDocumentsAllTerms(optionalReadme, "optional package README", new[] { "core SDK remains ROS-free" }, ignoreCase: true);

            AssertMarkdownDocumentsAllTerms(
                sampleReadme,
                "sample README",
                new[]
                {
                    "not a publisher sample by itself",
                    "Import the three publisher samples",
                    "RViz2 Standard Visualization Acceptance",
                    "RViz2 PointCloud2 Acceptance",
                    "RViz2 MarkerArray Acceptance",
                    "Use bare ROS2 commands only after",
                    "ros2 topic info /tf",
                    "ros2 topic info /scan",
                    "ros2 topic info /points",
                    "ros2 topic info /markers",
                    "ros2 topic echo --once /tf",
                    "ros2 topic echo --once /scan",
                    "ros2 topic echo --once /points",
                    "ros2 topic echo --once /markers",
                },
                ignoreCase: false);

            AssertMarkdownDocumentsAllTerms(
                evidence,
                "evidence template",
                new[]
                {
                    "Commit hash", "Package version", "Unity version", "ROS2 distro", "RMW implementation",
                    "RViz2 version", "/tf", "/scan", "/points", "/markers", "Screenshot", "Verdict",
                    "PASS", "PASS WITH NOTED LIMITATIONS", "BLOCKED", "SKIPPED",
                },
                ignoreCase: false);

            var combinedDocs = string.Join("\n", optionalReadme, sampleReadme, evidence, pcReadme);
            AssertMarkdownExcludesAllTerms(
                combinedDocs,
                "Phase131 combined docs",
                new[]
                {
                    "CameraInfo is supported",
                    "raw Image is supported",
                    "CompressedImage is supported",
                    "IMU is supported",
                    "Odometry is supported",
                    "NavSatFix is supported",
                    "MCAP replay fanout is supported",
                    "rosbag2 interop is supported",
                    "all marker types are supported",
                });

            // 131H-1: Core SDK production files have zero hard R2FU or standard ROS2 references in C#, and no
            // assembly or package manifest depends on a ROS2 companion package.
            // Parse C# under both empty and UNITY2FOXGLOVE_ROS2_FOR_UNITY preprocessor symbols so guarded dead code cannot hide violations.
            var coreForbiddenIdentifiers = new HashSet<string>(StringComparer.Ordinal)
            {
                "ROS2UnityComponent",
                "ROS2Node",
                "tf2_msgs",
                "sensor_msgs",
                "visualization_msgs",
            };
            var companionRoots = FindCompanionPackageRoots(Path.Combine(repoRoot, "Packages"), "dev.unity2foxglove.ros2", "dev.terun.ros2.");
            var companionAssemblies = new HashSet<string>(StringComparer.Ordinal);
            foreach (var path in companionRoots.SelectMany(
                         directory => Directory.EnumerateFiles(directory, "*.asmdef", SearchOption.AllDirectories)))
            {
                using var companion = StructuredConfigContract.LoadJsonDocument(Path.GetRelativePath(repoRoot, path));
                companionAssemblies.Add(companion.RootElement.GetProperty("name").GetString());
            }
            var companionPackages = companionRoots.Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
            Assert.Contains("Unity2Foxglove.Ros2ForUnity", companionAssemblies);
            var coreParseConfigs = new[]
            {
                CSharpParseOptions.Default.WithPreprocessorSymbols(Array.Empty<string>()),
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY2FOXGLOVE_ROS2_FOR_UNITY"),
            };
            var coreRoots = new[]
            {
                Path.Combine(repoRoot, "Packages", "dev.unity2foxglove.sdk", "Runtime"),
                Path.Combine(repoRoot, "Packages", "dev.unity2foxglove.sdk", "Editor"),
                Path.Combine(repoRoot, "Packages", "dev.unity2foxglove.sdk", "Samples~"),
            };
            var coreViolations = new List<string>();
            foreach (var dir in coreRoots.Where(d => Directory.Exists(d)))
            {
                foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    var ext = Path.GetExtension(file);
                    if (string.Equals(ext, ".asmdef", StringComparison.OrdinalIgnoreCase))
                    {
                        using var assembly = StructuredConfigContract.LoadJsonDocument(Path.GetRelativePath(repoRoot, file));
                        foreach (var reference in JsonStrings(assembly, "references"))
                        {
                            if (reference.StartsWith("GUID:", StringComparison.Ordinal) || companionAssemblies.Contains(reference))
                                coreViolations.Add(Path.GetRelativePath(repoRoot, file) + " -> " + reference);
                        }
                        continue;
                    }
                    if (!string.Equals(ext, ".cs", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var content = File.ReadAllText(file);
                    foreach (var parseOptions in coreParseConfigs)
                    {
                        var root = CSharpSyntaxTree.ParseText(content, parseOptions).GetRoot();
                        var badUsing = root.DescendantNodes()
                            .OfType<UsingDirectiveSyntax>()
                            .Any(u => string.Equals(u.Name?.ToString(), "ROS2", StringComparison.Ordinal));
                        var badId = root.DescendantNodes()
                            .OfType<IdentifierNameSyntax>()
                            .FirstOrDefault(id => coreForbiddenIdentifiers.Contains(id.Identifier.ValueText));
                        if (badUsing || badId != null)
                        {
                            coreViolations.Add(Path.GetRelativePath(repoRoot, file) + " -> " + (badUsing ? "using ROS2;" : badId.Identifier.ValueText));
                            break;
                        }
                    }
                }
            }
            using (var manifest = StructuredConfigContract.LoadJsonDocument("Packages/dev.unity2foxglove.sdk/package.json"))
            {
                coreViolations.AddRange(manifest.RootElement.GetProperty("dependencies").EnumerateObject()
                    .Select(dependency => dependency.Name)
                    .Where(companionPackages.Contains));
            }
            Assert.Empty(coreViolations);

            // 131H-2: Optional ros2forunity Runtime keeps every ROS2/R2FU reference behind
            // #if UNITY2FOXGLOVE_ROS2_FOR_UNITY, or the matching asmdef define constraint, using the shared PhaseRos2ForUnityValidationHelpers guard analyzer
            // plus Roslyn AST verification over all non-R2FU preprocessor combinations.
            var optionalRuntimeDir = Path.Combine(repoRoot, OptionalRos2Package.Replace('/', Path.DirectorySeparatorChar), "Runtime");
            var unguardedViolations = new List<string>();
            foreach (var file in Directory.EnumerateFiles(optionalRuntimeDir, "*", SearchOption.AllDirectories))
            {
                var ext = Path.GetExtension(file);
                if (string.Equals(ext, ".asmdef", StringComparison.OrdinalIgnoreCase))
                {
                    using var assembly = StructuredConfigContract.LoadJsonDocument(Path.GetRelativePath(repoRoot, file));
                    if (JsonStrings(assembly, "references").Contains("Unity2Foxglove.Ros2ForUnity.Runtime", StringComparer.Ordinal)
                        && !JsonStrings(assembly, "defineConstraints").Contains("UNITY2FOXGLOVE_ROS2_FOR_UNITY", StringComparer.Ordinal))
                        unguardedViolations.Add(Path.GetRelativePath(repoRoot, file) + " -> missing define constraint");
                    continue;
                }
                if (!string.Equals(ext, ".cs", StringComparison.OrdinalIgnoreCase))
                    continue;

                var content = File.ReadAllText(file);
                if (!PhaseRos2ForUnityValidationHelpers.AllR2fuReferencesAreGuarded(
                        content,
                        "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                        PhaseRos2ForUnityValidationHelpers.R2fuGuardTokens,
                        out var error))
                {
                    unguardedViolations.Add(Path.GetRelativePath(repoRoot, file) + error);
                }

                var astViolation = FindUnguardedR2fuReferenceInCSharp(content);
                if (astViolation != null)
                    unguardedViolations.Add(Path.GetRelativePath(repoRoot, file) + " -> " + astViolation);
            }
            Assert.Empty(unguardedViolations);
        }

        [Fact]
        public void FindCompanionPackageRootsDiscoversNestedPackagesWithoutDescendingIntoPackages()
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "u2f-nested-companion-pkgs-" + Guid.NewGuid().ToString("N"));
            try
            {
                var packagesRoot = Path.Combine(tempRoot, "Packages");
                var backendPkg = Path.Combine(packagesRoot, "backends", "dev.example.pkg");
                var innerFakeCompanion = Path.Combine(backendPkg, "Tests", "Fixtures", "dev.unity2foxglove.ros2fake");
                var ros2Adapter = Path.Combine(packagesRoot, "ros2", "dev.unity2foxglove.ros2forunity");
                var ros2Runtime = Path.Combine(packagesRoot, "ros2", "runtimes", "dev.terun.ros2.runtime.jazzy.win64");
                var unrelatedRuntime = Path.Combine(packagesRoot, "ros2", "runtimes", "dev.example.pkg");

                foreach (var pkg in new[] { backendPkg, innerFakeCompanion, ros2Adapter, ros2Runtime, unrelatedRuntime })
                {
                    Directory.CreateDirectory(pkg);
                    File.WriteAllText(Path.Combine(pkg, "package.json"), "{}");
                }

                var discovered = FindCompanionPackageRoots(packagesRoot, "dev.unity2foxglove.ros2", "dev.terun.ros2.")
                    .Select(path => Path.GetRelativePath(packagesRoot, path).Replace('\\', '/'))
                    .OrderBy(path => path, StringComparer.Ordinal)
                    .ToArray();

                Assert.Equal(
                    new[]
                    {
                        "ros2/dev.unity2foxglove.ros2forunity",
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

        private static string[] FindCompanionPackageRoots(string packagesRoot, params string[] prefixes)
        {
            var results = new List<string>();
            CollectPackageRoots(packagesRoot, prefixes, results);
            results.Sort(StringComparer.Ordinal);
            return results.ToArray();
        }

        private static void CollectPackageRoots(string directory, string[] prefixes, List<string> results)
        {
            foreach (var subDir in Directory.EnumerateDirectories(directory).OrderBy(path => path, StringComparer.Ordinal))
            {
                if (File.Exists(Path.Combine(subDir, "package.json")))
                {
                    if (prefixes.Any(prefix => Path.GetFileName(subDir).StartsWith(prefix, StringComparison.Ordinal)))
                        results.Add(subDir);
                }
                else
                {
                    CollectPackageRoots(subDir, prefixes, results);
                }
            }
        }

        private static string[] JsonStrings(JsonDocument document, string property)
            => document.RootElement.TryGetProperty(property, out var values)
                ? values.EnumerateArray().Select(value => value.GetString()).ToArray()
                : Array.Empty<string>();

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

        [Fact]
        public void UnityDemoScenesReferenceCurrentReplayAdapterScriptGuidInMonoBehaviourYamlRecords()
        {
            var repoRoot = LocateBoundaryRepoRoot();
            var scenePaths = new[]
            {
                "Unity2Foxglove/Assets/Scenes/SampleScene.unity",
                "Unity2Foxglove/Assets/Scenes/Phase138_Foxglove_MCAP_Smoke.unity",
            };

            var scriptGuidRegex = new Regex(@"^\s*m_Script:\s*\{[^}]*guid:\s*([0-9a-f]{32})\b", RegexOptions.Multiline | RegexOptions.CultureInvariant);
            foreach (var relPath in scenePaths)
            {
                var yaml = LoadUtf8Text(repoRoot, relPath);
                var documents = Regex.Split(yaml, @"(?m)^--- !u!");
                var monoBehaviourGuids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var doc in documents)
                {
                    if (!Regex.IsMatch(doc, @"(?m)^MonoBehaviour:\s*$"))
                        continue;
                    var match = scriptGuidRegex.Match(doc);
                    if (match.Success)
                        monoBehaviourGuids.Add(match.Groups[1].Value);
                }

                Assert.Contains(ReplayAdapterGuid, monoBehaviourGuids);
                Assert.DoesNotContain(PlaceholderReplayAdapterGuid, monoBehaviourGuids);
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

        private static void AssertMarkdownDocumentsAllTerms(
            string content,
            string label,
            IEnumerable<string> requiredTerms,
            bool ignoreCase)
        {
            var options = RegexOptions.CultureInvariant | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None);
            foreach (var term in requiredTerms)
            {
                Assert.True(
                    Regex.IsMatch(content, Regex.Escape(term), options),
                    $"Expected '{term}' in {label}.");
            }
        }

        private static void AssertMarkdownExcludesAllTerms(
            string content,
            string label,
            IEnumerable<string> forbiddenTerms)
        {
            foreach (var term in forbiddenTerms)
            {
                Assert.False(
                    Regex.IsMatch(content, Regex.Escape(term), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
                    $"Unexpected forbidden claim '{term}' in {label}.");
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

        private static string LoadUtf8Text(string repoRoot, string relativePath)
        {
            var fullPath = Path.Combine(repoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected file: " + relativePath);
            return File.ReadAllText(fullPath);
        }

        private static string LocateBoundaryRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                    return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
