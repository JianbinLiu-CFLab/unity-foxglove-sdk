// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Tests;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    [Trait("Domain", "Ros2ForUnity")]
    public sealed class RvizVisualizationKitTests
    {
        private const string OptionalRos2Package = "Packages/ros2/dev.terun.ros2.native";

        [Fact]
        public void RvizStandardVisualizationKitMetadataConfigDocsAndRosBoundariesHold()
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
            var companionRoots = FindCompanionPackageRoots(Path.Combine(repoRoot, "Packages"), "dev.terun.ros2.");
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
                Path.Combine(repoRoot, "Packages", "backends", "dev.terun.foxglove", "Runtime"),
                Path.Combine(repoRoot, "Packages", "backends", "dev.terun.foxglove", "Editor"),
                Path.Combine(repoRoot, "Packages", "backends", "dev.terun.foxglove", "Samples~"),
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
            using (var manifest = StructuredConfigContract.LoadJsonDocument("Packages/backends/dev.terun.foxglove/package.json"))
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

        private static string[] JsonStrings(JsonDocument document, string property)
            => document.RootElement.TryGetProperty(property, out var values)
                ? values.EnumerateArray().Select(value => value.GetString()).ToArray()
                : Array.Empty<string>();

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
                if (File.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
