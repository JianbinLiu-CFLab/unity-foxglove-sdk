// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Locks validation evidence metadata and classified console output behavior.

using System;
using System.IO;
using System.Text.RegularExpressions;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class ValidationEvidenceOutputTests
    {
        [Fact]
        public void FormatterUsesStableEvidenceOrder()
        {
            var evidence = ValidationEvidence.ManualEvidence
                | ValidationEvidence.Performance
                | ValidationEvidence.FaultInjection
                | ValidationEvidence.Conformance
                | ValidationEvidence.Structural
                | ValidationEvidence.Behavior;

            Assert.Equal(
                "[BEHAVIOR] [STRUCTURAL] [CONFORMANCE] [FAULT_INJECTION] [PERFORMANCE] [MANUAL_EVIDENCE]",
                ValidationEvidenceFormatter.Format(evidence));
        }

        [Fact]
        public void WriterPrefixesEveryNonEmptyLogicalLineAndPreservesBlankLines()
        {
            using var target = new StringWriter();
            using var writer = new ValidationEvidenceTextWriter(
                target,
                ValidationEvidence.Conformance | ValidationEvidence.FaultInjection);

            writer.Write("first");
            writer.WriteLine();
            writer.WriteLine();
            writer.Write("second\r\nthird");
            writer.Flush();

            var prefix = "[CONFORMANCE] [FAULT_INJECTION] ";
            Assert.Equal(
                prefix + "first" + Environment.NewLine
                + Environment.NewLine
                + prefix + "second\r\n"
                + prefix + "third",
                target.ToString());
        }

        [Fact]
        public void ValidationCaseRejectsMissingEvidenceClassification()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new PhaseValidationCase(
                "--missing-evidence",
                "Missing evidence",
                ValidationCategory.CiSafe,
                ValidationEvidence.None,
                () => { },
                includeInDefault: false));
        }

        [Fact]
        public void ValidationCaseDefaultsIsMigratedToFalseAndPreservesExplicitFlag()
        {
            var regular = new PhaseValidationCase(
                "--regular",
                "Regular check",
                ValidationCategory.CiSafe,
                ValidationEvidence.Behavior,
                () => { },
                includeInDefault: true);
            var migrated = new PhaseValidationCase(
                "--migrated",
                "Migrated check",
                ValidationCategory.CiSafe,
                ValidationEvidence.Structural,
                () => { },
                includeInDefault: false,
                isMigrated: true);

            Assert.False(regular.IsMigrated);
            Assert.True(migrated.IsMigrated);
        }

        [Fact]
        public void ValidationOutcomeSummarySeparatesMigratedFromPassedAndCountsMigratedFailures()
        {
            var cases = new[]
            {
                new PhaseValidationCase("--a", "Active pass", ValidationCategory.CiSafe, ValidationEvidence.Behavior, () => { }, true),
                new PhaseValidationCase("--b", "Active fail", ValidationCategory.CiSafe, ValidationEvidence.Behavior, () => { }, true),
                new PhaseValidationCase("--c", "Migrated pass", ValidationCategory.CiSafe, ValidationEvidence.Structural, () => { }, false, isMigrated: true),
                new PhaseValidationCase("--d", "Migrated fail", ValidationCategory.CiSafe, ValidationEvidence.Structural, () => { }, false, isMigrated: true),
            };

            var (passed, migrated, failed) = PhaseValidationCase.SummarizeOutcomes(
                cases,
                new[] { "Active fail", "Migrated fail" },
                c => c.Name);

            Assert.Equal(1, passed);
            Assert.Equal(1, migrated);
            Assert.Equal(2, failed);
            Assert.Equal(cases.Length, passed + migrated + failed);
        }

        [Fact]
        public void RegistryEntriesRequireExplicitEvidenceClassification()
            => new UnitPublisherTimelineEvidenceAndClosureContractsTests().RegistryEvidenceAndSourceGeneratorDecompositionContractsHold();

        [Fact]
        public void McapStrictAndFaultMatrixTestsExposeEvidenceTraits()
        {
            Assert.True(HasEvidenceTrait(typeof(McapSpecComplianceTests), "Conformance"));

            var faultMethod = typeof(McapSpecComplianceTests)
                .GetMethod(nameof(McapSpecComplianceTests.MiddleChunkFailurePreservesOnlyDurableEarlierChunks));
            Assert.True(HasEvidenceTrait(faultMethod, "FaultInjection"));
        }

        private static bool HasEvidenceTrait(System.Reflection.MemberInfo member, string value)
        {
            foreach (var attribute in member.CustomAttributes)
            {
                if (attribute.AttributeType != typeof(TraitAttribute)
                    || attribute.ConstructorArguments.Count != 2)
                    continue;

                if ((string)attribute.ConstructorArguments[0].Value == "Evidence"
                    && (string)attribute.ConstructorArguments[1].Value == value)
                    return true;
            }

            return false;
        }
    }
}
