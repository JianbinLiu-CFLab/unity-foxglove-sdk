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
            // 162-D5..D7 migrated to R2fuActiveSelectorLyricalAndDemoSceneClosureContractsTests.
        }

        private static void Phase162LyricalRuntimeStopsExecutorsBeforeZenohShutdown()
        {
            // 162-E6b and 162-E8b migrated to R2fuActiveSelectorLyricalAndDemoSceneClosureContractsTests.
        }

        private static void Phase162PointCloud2UsesSensorDataQos()
        {
        }

        private static void Phase162LyricalRuntimeComponentLifecycleIsBounded()
        {
            // 162-G3 migrated to R2fuActiveSelectorLyricalAndDemoSceneClosureContractsTests.
        }

        private static void Phase162ValidationRegistryIsWired()
        {
            var entry = PhaseValidationRegistry.Find(new[] { "--phase162" });
            Check(entry != null
                  && entry.Category == ValidationCategory.CiSafe
                  && entry.Run?.Method.DeclaringType == typeof(R2fuLyricalRuntimePackageValidation)
                  && string.Equals(entry.Run.Method.Name, nameof(ValidatePhase162), StringComparison.Ordinal),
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
