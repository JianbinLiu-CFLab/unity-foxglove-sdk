// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-52 review closure for real-project and R2FU smoke validations.

using System;
using System.IO;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_52Validation
    {
        private static int _passed;

        public static void Validate()
        {
            _passed = 0;

            VerifyPhase127RuntimeRootAndCleanup();
            VerifyCameraInfoDistortionContract();
            VerifyR2fuTypedBindingThreadSafety();
            VerifyValidationRegistered();

            Console.WriteLine($"Phase 163-52: {_passed} real-project/R2FU smoke checks passed.");
        }

        private static void VerifyPhase127RuntimeRootAndCleanup()
        {
            // 163-52A-1 and 163-52A-2 migrated to SmokeReflectionPerfAndTimelineOptimizationStructuralContractTests and ProfilerFoxRunEmitterAndHarnessHygieneContractsTests.
        }

        private static void VerifyCameraInfoDistortionContract()
        {
            // 163-52C-1 migrated to SmokeReflectionPerfAndTimelineOptimizationStructuralContractTests and ProfilerFoxRunEmitterAndHarnessHygieneContractsTests.
        }

        private static void VerifyR2fuTypedBindingThreadSafety()
        {
            var binding = Read(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/FoxRunRos2CustomPublisherBinding.cs");
            var callback = (MethodDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration(
                PhaseValidationSourceHelpers.SourceMethodWithPreprocessorSymbols(
                    binding, "private bool OnBusEnvelope", "UNITY2FOXGLOVE_ROS2_FOR_UNITY"));

            // 163-52D-1 and 163-52D-2 negative registration check migrated to SmokeReflectionPerfAndTimelineOptimizationStructuralContractTests and ProfilerFoxRunEmitterAndHarnessHygieneContractsTests.
            Check(SyntaxFactory.AreEquivalent(callback.ExpressionBody?.Expression,
                      SyntaxFactory.ParseExpression("PublishPayload(envelope.Payload, envelope.Origin, envelope.Sequence, envelope.TimestampNs)")),
                "163-52D-2: the typed R2FU hot path reuses its registered publisher token without registration work");
        }

        private static void VerifyValidationRegistered()
        {
            // 163-52E-1 migrated to RuntimeValidationSurfaceAndRegistryWiringContractsTests.
        }

        private static string Read(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidDataException("[FAIL] " + label);
            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
