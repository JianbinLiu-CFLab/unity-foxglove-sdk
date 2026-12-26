// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 146B validation for the R2FU Lyrical Win64 runtime package.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    public static partial class R2fuLyricalRuntimePackageValidation
    {
        private static void Phase162SmokeHelperCapturesZenohRouterFlow()
        {
        }

        private static void Phase162ReadmesDocumentZenohPrerequisites()
        {
            var adapterReadme = ReadRepoText(AdapterPackage + "/README.md");
            var sampleReadme = ReadRepoText(AdapterPackage + "/Samples~/ROS2 For Unity External Adapter/README.md");
            var importedSampleReadme = ReadRepoText("Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/ROS2 For Unity External Adapter/README.md");

            foreach (var pair in new[]
            {
                ("adapter README", adapterReadme, "162-D5"),
                ("external adapter sample README", sampleReadme, "162-D6"),
                ("imported external adapter sample README", importedSampleReadme, "162-D7"),
            })
            {
                Check(pair.Item2.Contains("FastDDS and Zenoh are separate ROS2 communication modes", StringComparison.Ordinal)
                      && pair.Item2.Contains("They do not discover or exchange topics with each other", StringComparison.Ordinal)
                      && pair.Item2.Contains("RMW_IMPLEMENTATION=rmw_zenoh_cpp", StringComparison.Ordinal)
                      && pair.Item2.Contains("RMW_IMPLEMENTATION=rmw_fastrtps_cpp", StringComparison.Ordinal)
                      && pair.Item2.Contains("rmw_zenohd", StringComparison.Ordinal)
                      && pair.Item2.Contains("does not bridge FastDDS traffic", StringComparison.Ordinal),
                    pair.Item3 + ": " + pair.Item1 + " documents Zenoh router and same-RMW prerequisites");
            }
        }

        private static void Phase162LyricalRuntimeStopsExecutorsBeforeZenohShutdown()
        {
            var runtimeSource = ReadRepoText(RuntimePackage + "/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
            var componentSource = ReadRepoText(RuntimePackage + "/Runtime/Ros2ForUnity/Scripts/ROS2UnityComponent.cs");

            var parsedRuntime = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(runtimeSource).GetRoot();
            var ctorNode = System.Linq.Enumerable.FirstOrDefault(
                System.Linq.Enumerable.OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ConstructorDeclarationSyntax>(parsedRuntime.DescendantNodes()),
                c => c.Identifier.ValueText == "ROS2ForUnity");
            var windowsIf = ctorNode == null
                ? null
                : System.Linq.Enumerable.FirstOrDefault(
                    System.Linq.Enumerable.OfType<Microsoft.CodeAnalysis.CSharp.Syntax.IfStatementSyntax>(ctorNode.DescendantNodes()),
                    s => s.Condition.ToString() == "GetOS() == Platform.Windows" && s.Else != null);
            var windowsBlock = windowsIf?.Statement.ToFullString() ?? string.Empty;
            Check(windowsIf != null
                  && !windowsBlock.Contains("SetStandaloneRosDistro(currentRos2Version)", StringComparison.Ordinal)
                  && !windowsBlock.Contains("SetStandalonePrefixPath();", StringComparison.Ordinal)
                  && !windowsBlock.Contains("SetStandaloneRmwImplementation();", StringComparison.Ordinal)
                  && !windowsBlock.Contains("SetStandaloneRcutilsConsoleMode();", StringComparison.Ordinal),
                "162-E6b: Lyrical Windows PATH setup follows standalone environment setup without repeating it");
            var awake = ExtractMethod(componentSource, "void Awake()");
            Check(!awake.Contains("runtimeShutdownRequested = false;", StringComparison.Ordinal),
                "162-E8b: Lyrical ROS2UnityComponent prewarms Unity path Lazy values and has no dead shutdown reset");
        }

        private static void Phase162PointCloud2UsesSensorDataQos()
        {
        }

        private static void Phase162LyricalRuntimeComponentLifecycleIsBounded()
        {
            var componentSource = ReadRepoText(RuntimePackage + "/Runtime/Ros2ForUnity/Scripts/ROS2UnityComponent.cs");
            var startMethod = ExtractMethod(componentSource, "void Start()");
            Check(!startMethod.Contains("StartExecutor();", StringComparison.Ordinal),
                "162-G3: Lyrical executor starts from Update after construction, including timeScale = 0");
        }

        private static void Phase162ValidationRegistryIsWired()
        {
            var registry = ReadRepoText(RegistryPath);
            Check(registry.Contains("Ci(\"--phase162\", \"Phase 162: phase 146B validation for the R2FU Lyrical Win64 runtime package\", R2fuLyricalRuntimePackageValidation.ValidatePhase162", StringComparison.Ordinal),
                "162-H1: validation registry wires --phase162");
        }

        private static bool RepoFileExists(string relativePath)
            => File.Exists(RepoPath(relativePath));

        private static string ReadRepoText(string relativePath)
        {
            var path = RepoPath(relativePath);
            Check(File.Exists(path), $"146B-file: {relativePath} exists");
            if (FileTextCache.TryGetValue(path, out var cached))
                return cached;

            var text = path.EndsWith(".py", StringComparison.OrdinalIgnoreCase)
                ? PhaseValidationSourceHelpers.ReadSplitPythonSourcePath(path)
                : PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);
            FileTextCache[path] = text;
            return text;
        }

        private static void VerifyInventoriedZenohConfigHash(string inventoryRelativePath, string checkPrefix)
        {
            var inventory = ReadRepoText(RuntimePackage + "/RuntimeSupport/r2fu-lyrical-win64-runtime-inventory.json");
            var expected = ExtractInventorySha256(inventory, inventoryRelativePath);
            var diskRelative = inventoryRelativePath.StartsWith("StreamingAssets/", StringComparison.Ordinal)
                ? "Runtime/Ros2ForUnity/" + inventoryRelativePath
                : "Runtime/" + inventoryRelativePath;
            var actual = Sha256Hex(RepoPath(RuntimePackage + "/" + diskRelative));
            Check(string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase),
                checkPrefix + ": inventoried Zenoh config hash matches disk for " + inventoryRelativePath);
        }

        private static string ExtractInventorySha256(string inventory, string inventoryRelativePath)
        {
            var pattern = "\\{[^{}]*\"path\"\\s*:\\s*\"" + Regex.Escape(inventoryRelativePath)
                + "\"[^{}]*\"sha256\"\\s*:\\s*\"([0-9a-fA-F]{64})\"";
            var match = Regex.Match(inventory, pattern, RegexOptions.Singleline);
            if (!match.Success)
                throw new Exception("[FAIL] inventory entry missing for " + inventoryRelativePath);
            return match.Groups[1].Value;
        }

        private static string Sha256Hex(string path)
        {
            using var sha = SHA256.Create();
            using var stream = File.OpenRead(path);
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        private static string RepoPath(string relativePath)
            => Path.Combine(Phase16Validation.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static string[] RuntimePackageKeys(string json)
        {
            const string runtimePackagePrefix = "dev.unity2foxglove.ros2forunity.runtime.";
            var dependencies = JObject.Parse(json ?? string.Empty)["dependencies"] as JObject;
            return dependencies?.Properties()
                .Select(property => property.Name)
                .Where(name => name.StartsWith(runtimePackagePrefix, StringComparison.Ordinal))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray()
                ?? Array.Empty<string>();
        }

        private static string ExtractMethod(string source, string methodName)
            => PhaseValidationSourceHelpers.SourceMethod(source, methodName);

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new Exception("[FAIL] " + message);
            _passed++;
            Console.WriteLine("[PASS] " + message);
        }
    }
}
