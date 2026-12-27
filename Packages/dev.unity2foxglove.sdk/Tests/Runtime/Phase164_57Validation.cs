// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 164-57 optimization guards for unit, conformance, and performance tests.

using System;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>Source-shape validation for Phase 164-57 test-harness optimizations.</summary>
    public static class Phase164_57Validation
    {
        private static int _passed;

        /// <summary>Runs Phase 164-57 validation checks.</summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("--- Phase 164-57 Tests ---");
            _passed = 0;

            VerifyPerformanceRunnerOptimizations();
            VerifyFoxRunAggregationReferencesAreCached();
            VerifyMcapConformanceSingleRecordSerialization();
            VerifyPhaseValidationCaseAvoidsLinqMatches();
            VerifyRegistryAndProjectWiring();

            Console.WriteLine($"Phase 164-57: {_passed} checks passed.");
        }

        private static void VerifyPerformanceRunnerOptimizations()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Performance/PerformanceRunner.cs");
            var timedScenario = ExtractMethodBody(source, "internal static PerformanceScenarioResult TimedScenario(");

            Check(!InvokesForcedCollection(timedScenario),
                "164-57A-1: performance scenarios avoid forced GC before warmup");
            // 164-57A-2..4 and comment check migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests and ProfilerFoxRunEmitterAndHarnessHygieneContractsTests.
        }

        private static void VerifyFoxRunAggregationReferencesAreCached()
        {
            // 164-57B-1 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests and ProfilerFoxRunEmitterAndHarnessHygieneContractsTests.
        }

        private static void VerifyMcapConformanceSingleRecordSerialization()
        {
            // 164-57C-1 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests and ProfilerFoxRunEmitterAndHarnessHygieneContractsTests.
        }

        private static void VerifyPhaseValidationCaseAvoidsLinqMatches()
        {
            // 164-57D-1 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests and ProfilerFoxRunEmitterAndHarnessHygieneContractsTests.
        }

        private static void VerifyRegistryAndProjectWiring()
        {
            var entry = PhaseValidationRegistry.Find(new[] { "--phase164-57" });

            // Csproj compile include migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests.TestHarnessOptimizationAndClosedSetContractsHold.
            Check(entry != null
                  && entry.Name == "Phase 164-57: optimization guards for unit, conformance, and performance tests"
                  && entry.Category == ValidationCategory.CiSafe
                  && entry.Evidence == (ValidationEvidence.Structural | ValidationEvidence.Conformance | ValidationEvidence.Performance)
                  && !entry.IncludeInDefault
                  && entry.Run == (Action)Validate,
                "164-57E-1: validation registry and project compile Phase164-57");
        }

        private static string ExtractMethodBody(string source, string signature)
        {
            var declaration = PhaseValidationSourceHelpers.SourceMethod(source, signature);
            var method = SyntaxFactory.ParseMemberDeclaration(declaration)
                as MethodDeclarationSyntax;
            return method?.Body?.ToString() ?? throw new InvalidOperationException("Expected a block body: " + signature);
        }

        private static bool InvokesForcedCollection(string body)
        {
            var block = SyntaxFactory.ParseStatement(body);
            foreach (var node in block.DescendantNodes())
            {
                if (node is InvocationExpressionSyntax call
                    && SyntaxFactory.AreEquivalent(call.Expression,
                        SyntaxFactory.ParseExpression("GC.Collect")))
                    return true;
            }
            return false;
        }

        private static string ReadRepoText(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);

            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
