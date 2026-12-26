// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 154 validation for Terun message aggregation and schema inference.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase154Validation
    {
        private static int _passCount;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 154 Tests ---");
            _passCount = 0;

            VerifyGeneratedAggregationPublishPath();
            VerifySchemaInferenceRegistrationBoundary();
            VerifyValidationRegistryEntry();

            Console.WriteLine("Phase 154: " + _passCount + " checks passed.\n");
        }

        private static void VerifyGeneratedAggregationPublishPath()
        {
            var generator = PhaseValidationSourceHelpers.ReadFoxgloveLogSourceGeneratorSources();
            var generatorTopic = PhaseValidationSourceHelpers.SourceMethod(
                generator,
                "ReadTopic");
            var roslynLowerer = ReadRepoText(
                "Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/src/TerunRoslynGenerationModelLowerer.cs");
            var lower = PhaseValidationSourceHelpers.SourceMethod(
                roslynLowerer,
                "Lower");
            var publish = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/PublishDispatchEmitter.cs");

            Check(Regex.IsMatch(
                      lower,
                      @"isAggregateMember\s*:\s*member\.IsAggregateMember",
                      RegexOptions.CultureInvariant),
                "Roslyn lowering preserves aggregate-member semantics");
            Check(Regex.IsMatch(
                      generatorTopic,
                      @"schemaName\s*=\s*DeclaringTypeName\s*\(\s*containingType\s*\)",
                      RegexOptions.CultureInvariant),
                "Source generator derives an aggregate schema name from its declaring type");

            // Invalid aggregate message shape diagnostics (TERUN018/019/020/022) are covered behaviorally by TerunGeneratorDiagnosticsAndChunkingTests.
            // Positive attribute, PublishTerunJsonBytes, Manager cadence, and Aggregate metadata checks migrated to R2fuFacadeSmokeNamingPanelAndSessionHardeningStructuralContractTests.TerunAggregateAttributeAndSchemaInfoContractsHold.
            Check(!publish.Contains("JsonConvert.SerializeObject", StringComparison.Ordinal),
                "Aggregate publish path emits explicit JSON bytes without runtime reflection serialization");
        }

        private static void VerifySchemaInferenceRegistrationBoundary()
        {
            var builder = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Terun/TerunJsonSchemaBuilder.cs");

            Check(!builder.Contains("default:\r\n                    sb.Append(\"{\\\"type\\\":\\\"string\\\"}\");", StringComparison.Ordinal),
                "Terun JSON schema builder emits inline Unity shapes and rejects unsupported aggregate field types");

            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                var registry = new DefaultSchemaRegistry();
                TerunSchemaInfoRegistry.RegisterGenerated(CreateSchemaInfo(aggregate: true, schemaName: "Demo.VehicleTelemetry"));
                TerunSchemaInfoRegistry.RegisterGeneratedSchemas(registry);
                Check(registry.TryGetSchema("Demo.VehicleTelemetry", FoxgloveSchemaDefinitions.JsonSchemaEncoding, out var entry)
                      && entry.Content.Contains("\"speed\":{\"anyOf\":[{\"type\":\"number\"},{\"type\":\"null\"}]}", StringComparison.Ordinal)
                      && entry.Content.Contains("\"enabled\":{\"type\":\"boolean\"}", StringComparison.Ordinal)
                      && entry.Content.Contains("\"position\":{\"type\":\"object\"", StringComparison.Ordinal)
                      && entry.Content.Contains("\"x\":{\"anyOf\":[{\"type\":\"number\"},{\"type\":\"null\"}]}", StringComparison.Ordinal),
                    "Aggregate Terun schema info registers inferred canonical JSON schema content");
            }
            finally
            {
                TerunSchemaInfoRegistry.ClearForTests();
            }

            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                var registry = new DefaultSchemaRegistry();
                TerunSchemaInfoRegistry.RegisterGenerated(CreateSchemaInfo(aggregate: false, schemaName: "foxglove.Log"));
                TerunSchemaInfoRegistry.RegisterGeneratedSchemas(registry);
                Check(!registry.TryGetSchema("foxglove.Log", FoxgloveSchemaDefinitions.JsonSchemaEncoding, out _),
                    "Legacy single-field Terun schema names are not auto-registered as aggregate schemas");
            }
            finally
            {
                TerunSchemaInfoRegistry.ClearForTests();
            }
        }

        private static void VerifyValidationRegistryEntry()
        {
            Check(PhaseValidationRegistry.DefaultValidations(false)
                      .Any(item => item.Flag == "--phase154"),
                "Validation registry executes Phase154 in the default lane");
        }

        private static TerunSchemaManifestInfo CreateSchemaInfo(bool aggregate, string schemaName)
        {
            return new TerunSchemaManifestInfo(
                1,
                "Unity2Foxglove",
                "Terun",
                1,
                "global",
                "terun",
                new[]
                {
                    new TerunSchemaTypeInfo(
                        "Demo.VehicleTelemetry",
                        new[]
                        {
                            new TerunSchemaContractInfo(
                                "Demo.VehicleTelemetry",
                                "/phase154/vehicle",
                                schemaName,
                                "json",
                                "contract",
                                "binding",
                                "policy",
                                "FixedRate",
                                10f,
                                0f,
                                new[]
                                {
                                    new TerunSchemaFieldInfo("speed", "_speed", "field", "float32", false, false, aggregate),
                                    new TerunSchemaFieldInfo("enabled", "_enabled", "field", "bool", false, false, aggregate),
                                    new TerunSchemaFieldInfo("position", "_position", "field", "unity.vector3.float32", false, false, aggregate)
                                })
                        })
                });
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new DirectoryNotFoundException("Could not find repository root.");

            return PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);

            Console.WriteLine("[PASS] " + label);
            _passCount++;
        }
    }
}
