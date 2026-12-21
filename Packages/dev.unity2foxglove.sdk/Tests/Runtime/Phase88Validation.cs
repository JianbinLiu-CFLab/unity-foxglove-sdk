// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 88 validation for Draco CompressedPointCloud evidence tooling.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validates the Phase 88 evidence-gate tooling around the Phase 87 Draco spike.
    /// </summary>
    public static class Phase88Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 88: CompressedPointCloud Draco Evidence Gate ===");
            _passed = 0;

            VerifyDualPublisherSmokeSource();
            VerifyEvidenceTemplate();
            VerifyNoBundledDracoArtifacts();

            Console.WriteLine($"Phase 88: {_passed} checks passed.");
        }

        private static void VerifyDualPublisherSmokeSource()
        {
            var source = ReadRepoText("Unity2Foxglove/Assets/Scripts/PointCloud/Phase88PointCloudFanoutSource.cs");
            Check(!string.IsNullOrEmpty(source),
                "88C-1: Phase88 fanout smoke source exists");
            Check(!source.Contains("Intensity =")
                  && !source.Contains("Ring ="),
                "88C-3: fanout source is deterministic 1000-point XYZ-only evidence input");
            Check(!source.Contains("GetComponent<FoxglovePointCloudPublisher>()"),
                "88C-4: fanout source avoids ambiguous inherited component lookup");
        }

        private static void VerifyEvidenceTemplate()
        {
            var source = ReadRepoText("Scripts/smoke/mcap/phase88_draco_evidence_template.md");
            Check(!string.IsNullOrEmpty(source),
                "88D-1: tracked Phase88 evidence template exists");
            Check(source.Contains("Final Verdict")
                  && source.Contains("GREEN")
                  && source.Contains("YELLOW")
                  && source.Contains("RED")
                  && source.Contains("BLOCKED"),
                "88D-2: evidence template records verdict states without requiring a private note path");
            Check(source.Contains("git status --short --branch")
                  && source.Contains("Draco Source")
                  && source.Contains("Raw Probe Output")
                  && source.Contains("Compressed Probe Output")
                  && source.Contains("MCAP Byte-Level Inspection")
                  && source.Contains("Synchronous Native Plugin Caveat"),
                "88D-3: evidence template covers required Phase88 evidence headings");
            Check(source.Contains("same generated PointCloudFrame")
                  && source.Contains("parameter-equivalent"),
                "88D-4: evidence template records same-frame versus parameter-equivalent input");
        }

        private static void VerifyNoBundledDracoArtifacts()
        {
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new InvalidOperationException("Could not find repository root.");

            var forbiddenBinaryExtensions = new HashSet<string>(
                new[] { ".exe", ".lib", ".a", ".so", ".dylib" },
                StringComparer.OrdinalIgnoreCase);
            var forbiddenSourceExtensions = new HashSet<string>(
                new[] { ".h", ".hpp", ".cc", ".cpp", ".c" },
                StringComparer.OrdinalIgnoreCase);
            var checkedRoots = new[]
            {
                Path.Combine(root, "Packages"),
                Path.Combine(root, "Unity2Foxglove", "Assets")
            };

            var forbidden = checkedRoots
                .Where(Directory.Exists)
                .SelectMany(checkedRoot => Directory.EnumerateFiles(checkedRoot, "*", SearchOption.AllDirectories))
                .Where(path => Path.GetFileName(path).IndexOf("draco", StringComparison.OrdinalIgnoreCase) >= 0)
                .Where(path => !path.EndsWith(
                    Path.Combine("Runtime", "Plugins", "Windows", "x86_64", "Unity2FoxgloveDracoNative.dll"),
                    StringComparison.OrdinalIgnoreCase))
                .Where(path => forbiddenBinaryExtensions.Contains(Path.GetExtension(path))
                               || forbiddenSourceExtensions.Contains(Path.GetExtension(path)))
                .ToArray();

            Check(forbidden.Length == 0,
                "88E-1: no Draco helper executables, import libraries, or vendored native source are bundled under Packages or Unity2Foxglove/Assets");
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
    }
}
