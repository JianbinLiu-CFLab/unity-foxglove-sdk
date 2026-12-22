// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-54 review follow-up guard for Phase 138 sensor validations.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Source-shape validation for Phase 163-54 review fixes.
    /// </summary>
    public static class Phase163_54Validation
    {
        private static int _passed;

        /// <summary>
        /// Validates that Phase 138 sensor validation hardening remains in place.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-54: Phase 138 Sensor Validation Robustness ===");
            _passed = 0;

            VerifyRayValidationCounters();
            VerifyRepoRootAnchoredSourceReads();
            VerifyFloatingPointAndYamlTolerance();
            VerifyImuPropertyExtractionIsBounded();
            VerifySmokeCleanupWarnings();
            VerifyPointCloud2SmokeBuilderExists();
            VerifyRegistryAndProjectWiring();

            Console.WriteLine($"Phase 163-54: {_passed} checks passed.");
        }

        private static void VerifyRayValidationCounters()
        {
            // 163-54A-1 and 163-54A-2 migrated to SmokeReflectionPerfAndTimelineOptimizationStructuralContractTests.SensorValidationHardeningContractsHold.
        }

        private static void VerifyRepoRootAnchoredSourceReads()
        {
            foreach (var relativePath in new[]
            {
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138JValidation.cs",
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138KValidation.cs",
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138LValidation.cs",
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138MValidation.cs",
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138QValidation.cs",
            })
            {
                var root = CSharpSyntaxTree.ParseText(ReadRepoText(relativePath)).GetRoot();
                var callsFindRepoRoot = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("Phase16Validation.FindRepoRoot()")));
                var normalizesSlashes = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("relativePath.Replace('/', Path.DirectorySeparatorChar)")));
                Check(callsFindRepoRoot && normalizesSlashes,
                    "163-54B-1: source reads are repository-root anchored in " + Path.GetFileName(relativePath));
            }

            var phase138m = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138MValidation.cs");
            // Positive 163-54B-2 migrated to SmokeReflectionPerfAndTimelineOptimizationStructuralContractTests.SensorValidationHardeningContractsHold.
            Check(!phase138m.Contains("Type.GetType(typeName + \", FoxgloveSdk.Tests\")", StringComparison.Ordinal),
                "163-54B-2: Phase138M no longer hardcodes the test assembly name for reflection");
        }

        private static void VerifyFloatingPointAndYamlTolerance()
        {
            var phase138i = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase138IValidation.cs");
            // Positive 163-54C-2 and 163-54C-3 migrated to SmokeReflectionPerfAndTimelineOptimizationStructuralContractTests.SensorValidationHardeningContractsHold.
            Check(!phase138i.Contains(@"m_Layer:\s*2\s+m_Name:\s*Vehicle", StringComparison.Ordinal),
                "163-54C-2: Phase138I does not depend on Unity YAML field order for vehicle layer checks");
        }

        private static void VerifyImuPropertyExtractionIsBounded()
        {
            // 163-54D-1 migrated to SmokeReflectionPerfAndTimelineOptimizationStructuralContractTests.SensorValidationHardeningContractsHold.
        }

        private static void VerifySmokeCleanupWarnings()
        {
            foreach (var relativePath in new[]
            {
                "Packages/dev.unity2foxglove.ros2forunity/Samples~/Virtual LiDAR PointCloud2 Digital Twin/Phase138VirtualLidarPointCloud2Smoke.cs",
                "Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/Virtual LiDAR PointCloud2 Digital Twin/Phase138VirtualLidarPointCloud2Smoke.cs",
            })
            {
                var r2fuOptions = CSharpParseOptions.Default.WithPreprocessorSymbols(
                    "UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY_5_3_OR_NEWER");
                var root = CSharpSyntaxTree.ParseText(ReadRepoText(relativePath), r2fuOptions).GetRoot();
                var calls = root.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
                var tokens = root.DescendantTokens().ToArray();
                var hasEmptyExceptionCatch = root.DescendantNodes().OfType<CatchClauseSyntax>()
                    .Any(c => c.Declaration?.Type.ToString() == "Exception" && c.Block.Statements.Count == 0);
                Check(calls.Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("RecordCleanupFailure(\"removing PointCloud2 publisher\", ex)")))
                      && calls.Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("RecordCleanupFailure(\"removing ROS2 node\", ex)")))
                      && !calls.Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("RecordCleanupFailure(\"removing TF publisher\", ex)")))
                      && !tokens.Any(t => t.IsKind(SyntaxKind.IdentifierToken) && (t.ValueText == "tf2_msgs" || t.ValueText == "TransformStamped"))
                      && !tokens.Any(t => t.IsKind(SyntaxKind.StringLiteralToken) && t.ValueText.IndexOf("TF publisher", StringComparison.Ordinal) >= 0)
                      && calls.Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("Debug.LogWarning(LogPrefix + \" \" + message)")))
                      && !hasEmptyExceptionCatch,
                    "163-54E-1: ROS2 sample cleanup failures are logged in " + Path.GetFileName(relativePath));
            }
        }

        private static void VerifyPointCloud2SmokeBuilderExists()
        {
            foreach (var relativePath in new[]
            {
                "Packages/dev.unity2foxglove.ros2forunity/Samples~/Virtual LiDAR PointCloud2 Digital Twin/Phase138CPointCloud2MessageBuilder.cs",
                "Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/Virtual LiDAR PointCloud2 Digital Twin/Phase138CPointCloud2MessageBuilder.cs",
            })
            {
                var r2fuOptions = CSharpParseOptions.Default.WithPreprocessorSymbols(
                    "UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY_5_3_OR_NEWER");
                var root = CSharpSyntaxTree.ParseText(ReadRepoText(relativePath), r2fuOptions).GetRoot();
                var builderClass = root.DescendantNodes().OfType<ClassDeclarationSyntax>()
                    .FirstOrDefault(c => c.Identifier.ValueText == "Phase138CPointCloud2MessageBuilder"
                        && c.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                        && c.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));
                var hasBuildMethod = builderClass != null && builderClass.Members.OfType<MethodDeclarationSyntax>()
                    .Any(m => m.Identifier.ValueText == "Build"
                        && m.ParameterList.Parameters.Count > 0
                        && m.ParameterList.Parameters[0].Type?.ToString() == "PackedPointCloudFrame"
                        && m.ParameterList.Parameters[0].Identifier.ValueText == "frame");
                Check(builderClass != null && hasBuildMethod,
                    "163-54F-1: Phase138C PointCloud2 smoke builder exists: " + Path.GetFileName(relativePath));
            }
        }

        private static void VerifyRegistryAndProjectWiring()
        {
            var project = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(project.Contains("Phase163_54Validation.cs", StringComparison.Ordinal)
                  && registry.Contains("Ci(\"--phase163-54\"", StringComparison.Ordinal)
                  && registry.Contains("Phase163_54Validation.Validate", StringComparison.Ordinal)
                  && registry.Contains("includeInDefault: false", StringComparison.Ordinal),
                "163-54G-1: Phase163-54 validation is compiled and registered");
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot()
                ?? throw new InvalidOperationException("Could not find repository root.");
            var path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            return PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);

            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
