// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 134-17 validation for Terun invalid-topic fail-fast behavior.

using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase134_17Validation.
    /// </summary>
    public static partial class Phase134_17Validation
    {
        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            _passed = 0;

            VerifySharedValidatorRejectsInvalidTopics();
            VerifyRoslynGeneratorReportsInvalidTopicErrors();
            VerifyTypeNormalizationHardening();
            VerifyDescriptorRoundTripAndComparisonHardening();
            VerifyModelAndManifestValidationHardening();
            VerifySchemaManifestHardening();
            VerifySourceWiring();

            Console.WriteLine($"Phase134_17Validation: PASS ({_passed} checks)");
        }

        private static void VerifySharedValidatorRejectsInvalidTopics()
        {
            var relativeDiagnostics = TerunGenerationModelValidator.Validate(ModelWithTopic("relative"));
            Check(relativeDiagnostics.Any(diagnostic => diagnostic.Id == "TERUN008" && diagnostic.Severity == "Error"),
                "134-17-A1: shared validator reports TERUN008 Error for relative topics");

            var blankDiagnostics = TerunGenerationModelValidator.Validate(ModelWithTopic(string.Empty));
            Check(blankDiagnostics.Any(diagnostic => diagnostic.Id == "TERUN008" && diagnostic.Severity == "Error"),
                "134-17-A2: shared validator reports TERUN008 Error for blank topics");
        }

        private static void VerifyRoslynGeneratorReportsInvalidTopicErrors()
        {
            var relativeDiagnostics = RunGeneratorDiagnostics(InvalidTopicSource("relative"), "TerunRelativeTopic13417");
            Check(relativeDiagnostics.Any(diagnostic => diagnostic.Id == "TERUN008" && diagnostic.Severity == DiagnosticSeverity.Error),
                "134-17-B1: Roslyn generator reports TERUN008 Error for relative topics");

            var blankDiagnostics = RunGeneratorDiagnostics(InvalidTopicSource(string.Empty), "TerunBlankTopic13417");
            Check(blankDiagnostics.Any(diagnostic => diagnostic.Id == "TERUN008" && diagnostic.Severity == DiagnosticSeverity.Error),
                "134-17-B2: Roslyn generator reports TERUN008 Error for blank topics");
        }

        private static void VerifySourceWiring()
        {
            var validator = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Shared/TerunDescriptor/TerunGenerationModelValidator.cs");
            Check(!validator.Contains("AddError(diagnostics, \"TERUN001\", member", StringComparison.Ordinal),
                "134-17-D1: blank and relative topic diagnostics use the mapped TERUN008 error");

            // 134-17-D2 and 134-17-D3 are covered behaviorally by TerunGeneratorDiagnosticsAndChunkingTests.

            Check(!validator.Contains("foreach (var prefix in new[]", StringComparison.Ordinal),
                "134-17-D4: native container validation reuses a static prefix table");

            var writer = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Shared/TerunDescriptor/TerunGenerationDescriptorJsonWriter.cs");
            Check(!writer.Contains("throw new ArgumentOutOfRangeException(", StringComparison.Ordinal),
                "134-17-D5: descriptor writer reports invalid model floats as invalid state");

            var identifiers = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/IdentifierUtils.cs");
            Check(!identifiers.Contains("sb.Length == 0 ? \"TerunSource\"", StringComparison.Ordinal),
                "134-17-D7: file-stem sanitization documents leading-digit behavior and has no dead fallback");
        }

        private static void VerifyTypeNormalizationHardening()
        {
            var clrNested = "System.Collections.Generic.Dictionary`2[[System.String, mscorlib],[System.Collections.Generic.List`1[[System.Int32, mscorlib]], mscorlib]]";
            Check(
                TerunEmissionTypeNameFormatter.NormalizeCSharpTypeName(clrNested) ==
                "System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<int>>",
                "134-17-E1: CLR nested generic normalization is bracket-depth aware");

            Check(TerunEmissionTypeNameFormatter.FromReflectionType(typeof(int[,])) == "int[,]",
                "134-17-E2: multi-dimensional reflection arrays keep alias-normalized element names");

            Check(TerunCanonicalTypeNormalizer.NormalizeTypeName("Nullable<int>") == "int32",
                "134-17-E3: short Nullable<T> syntax unwraps to canonical type");

            Check(TerunCanonicalTypeNormalizer.NormalizeTypeName("System.Nullable`1[[System.Int32]]") == "int32",
                "134-17-E3B: CLR Nullable<T> syntax without assembly qualification unwraps to canonical type");

            var modelSource = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Shared/TerunDescriptor/TerunGenerationModel.cs");
            Check(!modelSource.Contains("TerunEmissionTypeNameFormatter.NormalizeCSharpTypeName(rawTypeName),", StringComparison.Ordinal),
                "134-17-E4: generation member constructor chain normalizes emission type once");

            var emptyDiagnostics = TerunGenerationModelValidator.Validate(new TerunGenerationModel(new[]
            {
                new TerunGenerationType("Demo", "EmptyTypeProbe", new[]
                {
                    new TerunGenerationMember(
                        "Demo",
                        "EmptyTypeProbe",
                        "value",
                        "field",
                        string.Empty,
                        true,
                        false,
                        string.Empty,
                        "/demo/empty",
                        1f,
                        string.Empty,
                        (int)TerunPolicy.FixedRate,
                        0f,
                        "Test",
                        0,
                        string.Empty)
                })
            }));
            Check(emptyDiagnostics.Any(d => d.Id == "TERUN006"
                                            && d.Message.Contains("empty type", StringComparison.OrdinalIgnoreCase)),
                "134-17-E5: empty observed type reports an explicit empty-type diagnostic");

            Check(!TerunEmissionTypeNameFormatter.NormalizeCSharpTypeName("System.Tuple`2[[System.Int32, mscorlib],[]]").Contains(", >", StringComparison.Ordinal),
                "134-17-E6: malformed CLR generic tails do not append empty type arguments");
        }

        private static void VerifyDescriptorRoundTripAndComparisonHardening()
        {
            var model = new TerunGenerationModel(new[]
            {
                new TerunGenerationType("Demo", "DescriptorProbe", new[]
                {
                    new TerunGenerationMember(
                        "Demo",
                        "DescriptorProbe",
                        "values",
                        "field",
                        "System.Single[]",
                        "float[]",
                        null,
                        true,
                        true,
                        "System.Single",
                        "/demo/values",
                        float.NaN,
                        string.Empty,
                        (int)TerunPolicy.Change,
                        float.PositiveInfinity,
                        "Test",
                        0,
                        string.Empty,
                        onlyIf: "isReady",
                        isAggregateMember: true,
                        jsonFieldName: "values",
                        typeShape: TerunTypeShape.Collection(
                            TerunCollectionKind.Array,
                            TerunTypeShape.Canonical("float32")))
                })
            });

            var json = TerunGenerationDescriptorJsonWriter.Write(model);
            var root = JObject.Parse(json);
            var member = (JObject)root["types"][0]["members"][0];
            Check(member.Value<bool>("isArray") && member.Value<string>("elementTypeName") == "float",
                "134-17-F1: descriptor JSON preserves array metadata");
            Check(member.Value<float>("hz") == 10f
                  && member.Value<float>("tolerance") == 0f,
                "134-17-F2: descriptor JSON writes finite values and resolves the default publish rate");
            Check(Member("Demo", "RateProbe", "zero", "/rate/zero", "float", 0f).Hz == 10f
                  && Member("Demo", "RateProbe", "negative", "/rate/negative", "float", -2f).Hz == 10f
                  && Member("Demo", "RateProbe", "nonFinite", "/rate/nonfinite", "float", float.NegativeInfinity).Hz == 10f
                  && Member("Demo", "RateProbe", "positive", "/rate/positive", "float", 25f).Hz == 25f,
                "134-17-F2B: generation model preserves default cadence fallback for non-positive and non-finite rates");

            var reread = TerunGenerationDescriptorJsonReader.Read(json);
            var comparison = TerunGenerationDescriptorComparer.Compare(model, reread);
            var rereadMember = reread.Types[0].Members[0];
            Check(comparison.IsSemanticEqual
                  && rereadMember.OnlyIf == "isReady"
                  && rereadMember.IsAggregateMember
                  && rereadMember.JsonFieldName == "values",
                "134-17-F3: descriptor reader round-trips array, condition, aggregate, and JSON field metadata");

            var canonicalDriftLeft = new TerunGenerationModel(new[]
            {
                new TerunGenerationType("Demo", "DuplicateProbe", new[]
                {
                    Member("Demo", "DuplicateProbe", "value", "/same", "float")
                })
            });
            var canonicalDriftRight = new TerunGenerationModel(new[]
            {
                new TerunGenerationType("Demo", "DuplicateProbe", new[]
                {
                    Member("Demo", "DuplicateProbe", "value", "/same", "double")
                })
            });
            Check(!TerunGenerationDescriptorComparer.Compare(canonicalDriftLeft, canonicalDriftRight).IsSemanticEqual,
                "134-17-F4: descriptor comparer reports same-member canonical type drift");
            Check(comparison.IsProvenanceEqual,
                "134-17-F5: descriptor comparison exposes provenance equality");

            var inboundModel = new TerunGenerationModel(new[]
            {
                new TerunGenerationType("Demo", "InboundProbe", new[]
                {
                    new TerunGenerationMember(
                        "Demo", "InboundProbe", "_command", "field", "float",
                        true, false, string.Empty, "/demo/command", 1f, string.Empty,
                        (int)TerunPolicy.FixedRate, 0f, "Test", 0, string.Empty,
                        mode: (int)TerunFlow.Subscribe,
                        typeShape: TerunTypeShape.Canonical("float32"))
                })
            });
            var inboundJson = TerunGenerationDescriptorJsonWriter.Write(inboundModel);
            var inboundReread = TerunGenerationDescriptorJsonReader.Read(inboundJson);
            Check(TerunGenerationDescriptorComparer.Compare(inboundModel, inboundReread).IsSemanticEqual,
                "134-17-F6: descriptor reader round-trips Terun flow mode");
            var outboundModel = new TerunGenerationModel(new[]
            {
                new TerunGenerationType("Demo", "InboundProbe", new[]
                {
                    new TerunGenerationMember(
                        "Demo", "InboundProbe", "_command", "field", "float",
                        true, false, string.Empty, "/demo/command", 1f, string.Empty,
                        (int)TerunPolicy.FixedRate, 0f, "Test", 0, string.Empty,
                        mode: (int)TerunFlow.Publish)
                })
            });
            Check(!TerunGenerationDescriptorComparer.Compare(outboundModel, inboundModel).IsSemanticEqual,
                "134-17-F7: descriptor comparer treats Terun flow mode as semantic state");

            var versionLeft = new TerunGenerationModel(Array.Empty<TerunGenerationType>(), descriptorVersion: 1, generatorVersion: "1.0.0");
            var versionRight = new TerunGenerationModel(Array.Empty<TerunGenerationType>(), descriptorVersion: 2, generatorVersion: "1.0.0");
            var versionComparison = TerunGenerationDescriptorComparer.Compare(versionLeft, versionRight);
            Check(!versionComparison.IsProvenanceEqual
                  && versionComparison.ProvenanceDifferences.Any(diff => diff.Contains("descriptorVersion", StringComparison.Ordinal)),
                "134-17-F8: descriptor comparer reports descriptor version drift as provenance");
        }

        private static void VerifyModelAndManifestValidationHardening()
        {
            var explicitCanonical = new TerunGenerationMember(
                "Demo",
                "CanonicalProbe",
                "value",
                "field",
                "float",
                "float",
                "System.Single",
                true,
                false,
                string.Empty,
                "/demo/value",
                1f,
                string.Empty,
                (int)TerunPolicy.FixedRate,
                0f,
                "Test",
                0,
                string.Empty);
            Check(explicitCanonical.CanonicalType == "float32",
                "134-17-G1: explicit canonical type constructor input is normalized");

            var invalidDiagnostics = TerunGenerationModelValidator.Validate(new TerunGenerationModel(new[]
            {
                new TerunGenerationType("Demo", string.Empty, new[]
                {
                    new TerunGenerationMember(
                        "Demo",
                        string.Empty,
                        string.Empty,
                        "field",
                        "float",
                        true,
                        false,
                        string.Empty,
                        "/demo/value",
                        1f,
                        string.Empty,
                        99,
                        0f,
                        "Test",
                        0,
                        string.Empty)
                })
            }));
            Check(invalidDiagnostics.Any(d => d.Id == "TERUN011" && d.Severity == "Error")
                  && invalidDiagnostics.Any(d => d.Id == "TERUN012" && d.Severity == "Error")
                  && invalidDiagnostics.Any(d => d.Id == "TERUN013" && d.Severity == "Error"),
                "134-17-G2: validator rejects missing identifiers and out-of-range policy values");

            var binaryDiagnostics = TerunGenerationModelValidator.Validate(new TerunGenerationModel(new[]
            {
                new TerunGenerationType("Demo", "BinaryProbe", new[]
                {
                    Member("Demo", "BinaryProbe", "memory", "/demo/memory", "Memory<byte>"),
                    Member("Demo", "BinaryProbe", "readOnlyMemory", "/demo/readonlymemory", "ReadOnlyMemory<byte>"),
                    Member("Demo", "BinaryProbe", "span", "/demo/span", "Span<byte>"),
                    Member("Demo", "BinaryProbe", "readOnlySpan", "/demo/readonlyspan", "ReadOnlySpan<byte>")
                })
            }));
            Check(new[] { "memory", "readOnlyMemory", "span", "readOnlySpan" }
                    .All(memberName => binaryDiagnostics.Any(d => d.Id == "TERUN010" && d.MemberName == memberName)),
                "134-17-G3: validator reports TERUN010 for C# alias binary buffer types");

            var invalidKindDiagnostics = TerunGenerationModelValidator.Validate(new TerunGenerationModel(new[]
            {
                new TerunGenerationType("Demo", "MemberKindProbe", new[]
                {
                    new TerunGenerationMember(
                        "Demo",
                        "MemberKindProbe",
                        "value",
                        "event",
                        "float",
                        true,
                        false,
                        string.Empty,
                        "/demo/value",
                        1f,
                        string.Empty,
                        (int)TerunPolicy.FixedRate,
                        0f,
                        "Test",
                        0,
                        string.Empty)
                })
            }));
            Check(invalidKindDiagnostics.Any(d => d.Id == "TERUN014" && d.Severity == "Error"),
                "134-17-G4: validator rejects unrecognized member kinds");

            var arrayManifest = TerunManifestBuilder.Build(new[]
            {
                new TerunManifestMember(
                    "Demo",
                    "ManifestProbe",
                    "values",
                    "field",
                    "float[]",
                    false,
                    true,
                    string.Empty,
                    "/demo/values",
                    1f,
                    string.Empty,
                    (int)TerunPolicy.FixedRate,
                    0f)
            });
            var arrayField = arrayManifest.Sections.Terun.Types[0].Contracts[0].Fields[0];
            Check(arrayField.Type == "float32" && arrayField.Array,
                "134-17-G5: manifest array fallback strips array suffix before canonical normalization");

            var metadataHashA = TerunManifestBuilder.Build(Array.Empty<TerunManifestMember>(), manifestVersion: 1);
            var metadataHashB = TerunManifestBuilder.Build(Array.Empty<TerunManifestMember>(), manifestVersion: 2);
            Check(metadataHashA.Sections.Terun.ManifestHash == metadataHashB.Sections.Terun.ManifestHash
                  && metadataHashA.GlobalManifestHash != metadataHashB.GlobalManifestHash,
                "134-17-G6: Terun global hash includes manifest metadata while section hash stays contract-scoped");

            CheckThrows<InvalidOperationException>(() => TerunManifestBuilder.Build(new[]
                {
                    new TerunManifestMember("Demo", "CollisionProbe", "_", "field", "float", true, false, string.Empty, "/demo/a", 1f, string.Empty, (int)TerunPolicy.FixedRate, 0f)
                }),
                "134-17-G7: manifest builder rejects empty JSON field names");

            CheckThrows<InvalidOperationException>(() => TerunManifestBuilder.Build(new[]
                {
                    new TerunManifestMember("Demo", "CollisionProbe", "__value", "field", "float", true, false, string.Empty, "/demo/a", 1f, string.Empty, (int)TerunPolicy.FixedRate, 0f),
                    new TerunManifestMember("Demo", "CollisionProbe", "value", "field", "float", true, false, string.Empty, "/demo/a", 1f, string.Empty, (int)TerunPolicy.FixedRate, 0f)
                }),
                "134-17-G8: manifest builder rejects colliding JSON field names");
        }
    }
}
