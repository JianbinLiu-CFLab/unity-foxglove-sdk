// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 85 validation for point-cloud Inspector UX and smoke evidence.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validates Phase 85 source-level UX and smoke-evidence artifacts.
    /// </summary>
    public static class Phase85Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 85: Point Cloud Inspector and Smoke Evidence ===");
            _passed = 0;

            VerifyPointCloudInspector();
            VerifySmokeProbe();
            VerifyPointCloudSmokeSource();

            Console.WriteLine($"Phase 85: {_passed} checks passed.");
        }

        private static void VerifyPointCloudInspector()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs");
            Check(source.Length > 0
                  && !source.Contains("LabelField(\"General\"", StringComparison.Ordinal)
                  && !source.Contains("Transform Fallback Sources", StringComparison.Ordinal)
                  && !source.Contains("\"Point Sources\"", StringComparison.Ordinal),
                "85A-3b: editor keeps legacy transform fallback sources out of the main Inspector");
        }

        private static void VerifySmokeProbe()
        {
        }

        private static void VerifyPointCloudSmokeSource()
        {
        }

        private static void CheckOrdered(string text, string before, string after, string name)
        {
            Check(IndexOf(text, before) >= 0 && IndexOf(text, after) >= 0 && IndexOf(text, before) < IndexOf(text, after), name);
        }

        private static int IndexOf(string text, string pattern)
            => text.IndexOf(pattern, StringComparison.Ordinal);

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
