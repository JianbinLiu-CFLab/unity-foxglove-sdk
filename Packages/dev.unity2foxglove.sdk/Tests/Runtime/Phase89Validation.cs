// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 89 validation for Draco CompressedPointCloud productization.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validates the Phase 89 Raw/Draco point-cloud output-mode productization.
    /// </summary>
    /// <summary>Validation entry for the Phase 89 automated smoke checks.</summary>
    public static class Phase89Validation
    {
        private static int _passed;

        /// <summary>
        /// Run all Phase 89 checks and print validation progress to the console.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 89: CompressedPointCloud Draco Productization ===");
            _passed = 0;

            VerifyPointCloudOutputMode();
            VerifyUnifiedPointCloudPublisher();
            VerifyLegacySpikePublisher();
            VerifyDracoNativeCheck();
            VerifyDocumentation();
            VerifyBundledWindowsDracoNativePlugin();

            Console.WriteLine($"Phase 89: {_passed} checks passed.");
        }

        private static void VerifyPointCloudOutputMode()
        {
            // 89A-5 migrated to RuntimePhase76To89VideoOpenH264AndDracoDocsContractsTests.
            var modeType = FindType("Unity.FoxgloveSDK.Components.PointCloudOutputMode");
            Check(modeType != null && modeType.IsEnum,
                "89A-6: PointCloudOutputMode type is loadable");
            Check((int)Enum.Parse(modeType, "Raw") == 0 && (int)Enum.Parse(modeType, "Draco") == 1,
                "89A-7: PointCloudOutputMode enum values are stable");
        }

        private static void VerifyUnifiedPointCloudPublisher()
        {
            // 89B-1 and 89B-8 migrated to RuntimePhase76To89VideoOpenH264AndDracoDocsContractsTests.
        }

        private static void VerifyLegacySpikePublisher()
        {
            // 89D-2 and 89D-3 migrated to RuntimePhase76To89VideoOpenH264AndDracoDocsContractsTests.
        }

        private static void VerifyDracoNativeCheck()
        {
            // 89F-4 migrated to RuntimePhase76To89VideoOpenH264AndDracoDocsContractsTests.
        }

        private static void VerifyDocumentation()
        {
            // 89G-1..89G-3 migrated to RuntimePhase76To89VideoOpenH264AndDracoDocsContractsTests.
        }

        private static void VerifyBundledWindowsDracoNativePlugin()
        {
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new InvalidOperationException("Could not find repository root.");

            var plugin = Path.Combine(
                root,
                "Packages",
                "dev.unity2foxglove.sdk",
                "Runtime",
                "Plugins",
                "Windows",
                "x86_64",
                "Unity2FoxgloveDracoNative.dll");
            Check(File.Exists(plugin) && new FileInfo(plugin).Length > 0,
                "89H-1: Windows Draco native plugin DLL is bundled in the SDK package");
            Check(File.Exists(plugin + ".meta"),
                "89H-2: Windows Draco native plugin has Unity metadata");

            var forbiddenBinaryExtensions = new HashSet<string>(
                new[] { ".exe", ".lib", ".a", ".so", ".dylib" },
                StringComparer.OrdinalIgnoreCase);
            var forbiddenNativeSourceExtensions = new HashSet<string>(
                new[] { ".h", ".hpp", ".cc", ".cpp", ".c" },
                StringComparer.OrdinalIgnoreCase);
            var checkedRoots = new[]
            {
                Path.Combine(root, "Packages", "dev.unity2foxglove.sdk"),
                Path.Combine(root, "Unity2Foxglove", "Assets")
            };

            var forbidden = checkedRoots
                .Where(Directory.Exists)
                .SelectMany(checkedRoot => Directory.EnumerateFiles(checkedRoot, "*", SearchOption.AllDirectories))
                .Where(path => Path.GetFileName(path).IndexOf("draco", StringComparison.OrdinalIgnoreCase) >= 0)
                .Where(path => forbiddenBinaryExtensions.Contains(Path.GetExtension(path))
                               || forbiddenNativeSourceExtensions.Contains(Path.GetExtension(path)))
                .ToArray();

            Check(forbidden.Length == 0,
                "89H-3: no Draco helper executables, import libraries, or vendored native source are bundled under package/assets");
        }

        private static void Check(bool condition, string name)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + name);

            _passed++;
            Console.WriteLine("[PASS] " + name);
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new InvalidOperationException("Could not find repository root.");

            var path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
                throw new FileNotFoundException("Required repository file is missing.", path);
            return File.ReadAllText(path);
        }

        private static Type FindType(string fullName)
            => PhaseValidationReflectionHelpers.FindType(fullName);
    }
}
