// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Central registry for CI-safe, local-evidence, and explicit phase validations.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Build-time registry of all phase-level validation entry points used by the
    /// local validation harness and CI pipeline.
    /// </summary>
    /// <remarks>Phase192 source sections: DefaultValidations.cs</remarks>
    internal static partial class PhaseValidationRegistry
    {
        /// <summary>
        /// All validation definitions, including CI-safe and local evidence suites.
        /// </summary>
        public static IReadOnlyList<PhaseValidationCase> All { get; } = Array.AsReadOnly(new[]
        {
            DefaultOnly("Skeleton", SkeletonValidation.Validate, evidence: ValidationEvidence.Behavior),
            // Phase 15 had no standalone validation file in the historical
            // sequence; package/repository hygiene coverage continues in Phase 16.
            Ci("--phase16", "Phase 16: validates package metadata (package.json, LICENSE), .gitignore build artifact coverage, CI workflows, and asmdef consistency", Phase16Validation.Validate, evidence: ValidationEvidence.Structural),
            Ci("--phase82", "Phase 82: validation for the experimental Windows native H.264 camera backend", Phase82Validation.Validate, evidence: ValidationEvidence.Behavior),
            Manual("--phase82-native-smoke", "Phase 82 native smoke", Phase82Validation.RunNativeSmoke,
                evidence: ValidationEvidence.ManualEvidence),
        });
        static PhaseValidationRegistry()
        {
            var flagIndex = new Dictionary<string, PhaseValidationCase>(StringComparer.Ordinal);
            foreach (var item in All)
            {
                foreach (var flag in item.AllFlags())
                {
                    if (!flagIndex.TryAdd(flag, item))
                        throw new InvalidOperationException("Duplicate validation flag registered: " + flag);
                }
            }
            FlagIndex = flagIndex;
            var duplicateName = All
                .GroupBy(item => item.Name, StringComparer.Ordinal)
                .FirstOrDefault(group => group.Count() > 1);
            if (duplicateName != null)
                throw new InvalidOperationException("Duplicate validation name registered: " + duplicateName.Key);
            var phaseOnlyName = All.FirstOrDefault(item =>
                PhaseOnlyNamePattern.IsMatch(item.Name)
                && !LegacyPhaseOnlyNames.Contains(item.Name));
            if (phaseOnlyName != null)
                throw new InvalidOperationException(
                    "Validation name must be descriptive, not just a phase number: " + phaseOnlyName.Name);

            var unclassified = All.FirstOrDefault(item => item.Evidence == ValidationEvidence.None);
            if (unclassified != null)
                throw new InvalidOperationException("Validation evidence classification is required: " + unclassified.Name);
        }

        /// <summary>
        /// Returns the default validation set for the current runtime.
        /// </summary>
}
}
