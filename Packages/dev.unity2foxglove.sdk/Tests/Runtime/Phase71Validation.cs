// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 71 validation for global default publisher rate policy.

using System;
using System.IO;
using System.Reflection;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validates the Manager-level default publish rate policy for ordinary
    /// publishers while guarding FoxRun direction-specific rate resolution.
    /// </summary>
    public static class Phase71Validation
    {
        private static int _passed;

        /// <summary>
        /// Runs all Phase 71 validation checks.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 71: Global Default Publish Rate Policy ===");
            _passed = 0;

            VerifyPublisherRatePolicy();
            VerifyPublisherBaseRateResolution();

            Console.WriteLine($"Phase 71: {_passed} checks passed.");
        }

        private static void VerifyPublisherRatePolicy()
        {
            VerifyPolicyResolve("OverrideLocal", 30f, 5f, hasManager: true, expected: 5f,
                "71B-5: local override wins over manager default");
            VerifyPolicyResolve("UseManagerDefault", 30f, 5f, hasManager: true, expected: 30f,
                "71B-6: manager default applies when requested and manager exists");
            VerifyPolicyResolve("UseManagerDefault", 30f, 5f, hasManager: false, expected: 5f,
                "71B-7: missing manager falls back to local rate");
            VerifyPolicyResolve("OverrideLocal", 30f, 0f, hasManager: true, expected: 0f,
                "71B-8: local non-positive rate passes through");
            VerifyPolicyResolve("UseManagerDefault", 0f, 5f, hasManager: true, expected: 0f,
                "71B-9: manager non-positive rate passes through");
        }

        private static void VerifyPublisherBaseRateResolution()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            var shouldPublish = PhaseValidationSourceHelpers.SourceMethod(source, "protected bool ShouldPublishNow()");

            Check(!shouldPublish.Contains("1f / _publishRateHz"),
                "71C-7: ShouldPublishNow avoids direct uncached local rate division");
        }

        private static void VerifyPolicyResolve(
            string sourceName,
            float managerRateHz,
            float localRateHz,
            bool hasManager,
            float expected,
            string name)
        {
            var assembly = typeof(Phase71Validation).Assembly;
            var enumType = assembly.GetType("Unity.FoxgloveSDK.Components.PublisherRateSource");
            var policyType = assembly.GetType("Unity.FoxgloveSDK.Components.PublisherRatePolicy");
            Check(enumType != null && policyType != null,
                name + " (policy types are compiled)");

            var source = Enum.Parse(enumType, sourceName);
            var method = policyType.GetMethod(
                "Resolve",
                BindingFlags.Public | BindingFlags.Static,
                binder: null,
                types: new[] { enumType, typeof(float), typeof(float), typeof(bool) },
                modifiers: null);
            Check(method != null, name + " (Resolve method exists)");

            var actual = (float)method.Invoke(null, new[] { source, managerRateHz, localRateHz, hasManager });
            Check(Math.Abs(actual - expected) < 0.0001f, name);
        }

        private static void Check(bool condition, string name)
        {
            if (!condition)
                throw new Exception("[FAIL] " + name);

            _passed++;
            Console.WriteLine("[PASS] " + name);
        }

        private static string ReadRepoText(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static string FindRepoRoot()
        {
            var dir = Directory.GetCurrentDirectory();
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }

            return null;
        }
    }
}
