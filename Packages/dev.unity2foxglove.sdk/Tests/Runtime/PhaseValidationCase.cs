// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Describes one registry-driven validation entry for the runtime test runner.

using System;
using System.Collections.Generic;

namespace Unity.FoxgloveSDK.Tests
{
    internal sealed class PhaseValidationCase
    {
        public PhaseValidationCase(
            string flag,
            string name,
            ValidationCategory category,
            ValidationEvidence evidence,
            Action run,
            bool includeInDefault,
            params string[] aliases)
            : this(flag, name, category, evidence, run, includeInDefault, isMigrated: false, aliases)
        {
        }

        public PhaseValidationCase(
            string flag,
            string name,
            ValidationCategory category,
            ValidationEvidence evidence,
            Action run,
            bool includeInDefault,
            bool isMigrated,
            params string[] aliases)
        {
            ValidationEvidenceFormatter.Validate(evidence);
            Flag = flag;
            Name = name;
            Category = category;
            Evidence = evidence;
            Run = run;
            IncludeInDefault = includeInDefault;
            IsMigrated = isMigrated;
            Aliases = aliases ?? Array.Empty<string>();
        }

        public string Flag { get; }
        public string Name { get; }
        public ValidationCategory Category { get; }
        public ValidationEvidence Evidence { get; }
        public Action Run { get; }
        public bool IncludeInDefault { get; }
        public bool IsMigrated { get; }
        public IReadOnlyList<string> Aliases { get; }

        /// <summary>Splits completed validation counts into passed, migrated, and failed totals.</summary>
        public static (int Passed, int Migrated, int Failed) SummarizeOutcomes(
            IReadOnlyList<PhaseValidationCase> validations,
            IReadOnlyCollection<string> failedKeys,
            Func<PhaseValidationCase, string> keySelector)
        {
            if (validations == null)
                throw new ArgumentNullException(nameof(validations));
            if (failedKeys == null)
                throw new ArgumentNullException(nameof(failedKeys));
            if (keySelector == null)
                throw new ArgumentNullException(nameof(keySelector));

            var failedSet = new HashSet<string>(failedKeys, StringComparer.Ordinal);
            var passed = 0;
            var migrated = 0;
            var failed = 0;
            for (var i = 0; i < validations.Count; i++)
            {
                var validation = validations[i];
                if (failedSet.Contains(keySelector(validation)))
                    failed++;
                else if (validation.IsMigrated)
                    migrated++;
                else
                    passed++;
            }

            return (passed, migrated, failed);
        }

        public IEnumerable<string> AllFlags()
        {
            if (!string.IsNullOrEmpty(Flag))
                yield return Flag;

            foreach (var alias in Aliases)
                yield return alias;
        }

        public bool Matches(IReadOnlyCollection<string> args)
        {
            if (!string.IsNullOrEmpty(Flag) && ContainsFlag(args, Flag))
                return true;

            for (var i = 0; i < Aliases.Count; i++)
            {
                if (ContainsFlag(args, Aliases[i]))
                    return true;
            }

            return false;
        }

        private static bool ContainsFlag(IEnumerable<string> args, string value)
        {
            foreach (var arg in args)
            {
                if (string.Equals(arg, value, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }
    }
}
