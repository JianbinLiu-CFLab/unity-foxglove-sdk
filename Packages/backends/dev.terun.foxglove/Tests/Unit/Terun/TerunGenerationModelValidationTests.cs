// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunGenerationModelValidationTests
    {
        /// <summary>Shared validator and Roslyn generator reject invalid topics, missing/invalid identifiers, binary buffers, and malformed descriptor/manifest entries.</summary>
        [Fact]
        public void GenerationModelValidatorDescriptorComparerAndManifestRejectInvalidContracts()
        {
            Assert.Contains(TerunGenerationModelValidator.Validate(ModelWithTopic("relative")), d => d.Id == "TERUN008" && d.Severity == "Error");
            Assert.Contains(TerunGenerationModelValidator.Validate(ModelWithTopic(string.Empty)), d => d.Id == "TERUN008" && d.Severity == "Error");
            Assert.Contains(RunTopicGeneratorDiagnostics("relative"), d => d.Id == "TERUN008" && d.Severity == DiagnosticSeverity.Error);
            Assert.Contains(RunTopicGeneratorDiagnostics(string.Empty), d => d.Id == "TERUN008" && d.Severity == DiagnosticSeverity.Error);

            Assert.Equal(
                "System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<int>>",
                TerunEmissionTypeNameFormatter.NormalizeCSharpTypeName("System.Collections.Generic.Dictionary`2[[System.String, mscorlib],[System.Collections.Generic.List`1[[System.Int32, mscorlib]], mscorlib]]"));
            Assert.Equal("int[,]", TerunEmissionTypeNameFormatter.FromReflectionType(typeof(int[,])));
            Assert.Equal("int32", TerunCanonicalTypeNormalizer.NormalizeTypeName("Nullable<int>"));
            Assert.Equal("int32", TerunCanonicalTypeNormalizer.NormalizeTypeName("System.Nullable`1[[System.Int32]]"));
            Assert.DoesNotContain(", >", TerunEmissionTypeNameFormatter.NormalizeCSharpTypeName("System.Tuple`2[[System.Int32, mscorlib],[]]"), StringComparison.Ordinal);

            var emptyTypeDiags = TerunGenerationModelValidator.Validate(new TerunGenerationModel(new[]
            {
                new TerunGenerationType("Demo", "EmptyTypeProbe", new[]
                {
                    new TerunGenerationMember("Demo", "EmptyTypeProbe", "value", "field", string.Empty, true, false, string.Empty, "/demo/empty", 1f, string.Empty, (int)TerunPolicy.FixedRate, 0f, "Test", 0, string.Empty)
                })
            }));
            Assert.Contains(emptyTypeDiags, d => d.Id == "TERUN006" && d.Message.Contains("empty type", StringComparison.OrdinalIgnoreCase));

            var invalidDiags = TerunGenerationModelValidator.Validate(new TerunGenerationModel(new[]
            {
                new TerunGenerationType("Demo", string.Empty, new[]
                {
                    new TerunGenerationMember("Demo", string.Empty, string.Empty, "field", "float", true, false, string.Empty, "/demo/value", 1f, string.Empty, 99, 0f, "Test", 0, string.Empty)
                })
            }));
            Assert.Contains(invalidDiags, d => d.Id == "TERUN011" && d.Severity == "Error");
            Assert.Contains(invalidDiags, d => d.Id == "TERUN012" && d.Severity == "Error");
            Assert.Contains(invalidDiags, d => d.Id == "TERUN013" && d.Severity == "Error");

            var binaryDiags = TerunGenerationModelValidator.Validate(new TerunGenerationModel(new[]
            {
                new TerunGenerationType("Demo", "BinaryProbe", new[]
                {
                    GenMember("Demo", "BinaryProbe", "memory", "/demo/memory", "Memory<byte>"),
                    GenMember("Demo", "BinaryProbe", "readOnlyMemory", "/demo/readonlymemory", "ReadOnlyMemory<byte>"),
                    GenMember("Demo", "BinaryProbe", "span", "/demo/span", "Span<byte>"),
                    GenMember("Demo", "BinaryProbe", "readOnlySpan", "/demo/readonlyspan", "ReadOnlySpan<byte>")
                })
            }));
            Assert.All(new[] { "memory", "readOnlyMemory", "span", "readOnlySpan" }, name => Assert.Contains(binaryDiags, d => d.Id == "TERUN010" && d.MemberName == name));

            var invalidKindDiags = TerunGenerationModelValidator.Validate(new TerunGenerationModel(new[]
            {
                new TerunGenerationType("Demo", "MemberKindProbe", new[]
                {
                    new TerunGenerationMember("Demo", "MemberKindProbe", "value", "event", "float", true, false, string.Empty, "/demo/value", 1f, string.Empty, (int)TerunPolicy.FixedRate, 0f, "Test", 0, string.Empty)
                })
            }));
            Assert.Contains(invalidKindDiags, d => d.Id == "TERUN014" && d.Severity == "Error");

            var model = new TerunGenerationModel(new[]
            {
                new TerunGenerationType("Demo", "DescriptorProbe", new[]
                {
                    new TerunGenerationMember("Demo", "DescriptorProbe", "values", "field", "System.Single[]", "float[]", null, true, true, "System.Single", "/demo/values", float.NaN, string.Empty, (int)TerunPolicy.Change, float.PositiveInfinity, "Test", 0, string.Empty, onlyIf: "isReady", isAggregateMember: true, jsonFieldName: "values", typeShape: TerunTypeShape.Collection(TerunCollectionKind.Array, TerunTypeShape.Canonical("float32")))
                })
            });
            var json = TerunGenerationDescriptorJsonWriter.Write(model);
            var memberJson = (JObject)JObject.Parse(json)["types"][0]["members"][0];
            Assert.True(memberJson.Value<bool>("isArray"));
            Assert.Equal("float", memberJson.Value<string>("elementTypeName"));
            Assert.Equal(10f, memberJson.Value<float>("hz"));
            Assert.Equal(0f, memberJson.Value<float>("tolerance"));
            Assert.Equal(10f, GenMember("Demo", "RateProbe", "zero", "/rate/zero", "float", 0f).Hz);
            Assert.Equal(25f, GenMember("Demo", "RateProbe", "positive", "/rate/positive", "float", 25f).Hz);

            var reread = TerunGenerationDescriptorJsonReader.Read(json);
            var cmp = TerunGenerationDescriptorComparer.Compare(model, reread);
            Assert.True(cmp.IsSemanticEqual && cmp.IsProvenanceEqual);
            Assert.Equal("isReady", reread.Types[0].Members[0].OnlyIf);
            Assert.True(reread.Types[0].Members[0].IsAggregateMember);

            var flowSub = new TerunGenerationModel(new[] { new TerunGenerationType("Demo", "Flow", new[] { new TerunGenerationMember("Demo", "Flow", "_cmd", "field", "float", true, false, string.Empty, "/demo/cmd", 1f, string.Empty, (int)TerunPolicy.FixedRate, 0f, "Test", 0, string.Empty, mode: (int)TerunFlow.Subscribe, typeShape: TerunTypeShape.Canonical("float32")) }) });
            var flowPub = new TerunGenerationModel(new[] { new TerunGenerationType("Demo", "Flow", new[] { new TerunGenerationMember("Demo", "Flow", "_cmd", "field", "float", true, false, string.Empty, "/demo/cmd", 1f, string.Empty, (int)TerunPolicy.FixedRate, 0f, "Test", 0, string.Empty, mode: (int)TerunFlow.Publish) }) });
            Assert.False(TerunGenerationDescriptorComparer.Compare(flowPub, flowSub).IsSemanticEqual);

            var typeFloat = new TerunGenerationModel(new[] { new TerunGenerationType("Demo", "Drift", new[] { GenMember("Demo", "Drift", "_value", "/demo/value", "float") }) });
            var typeDouble = new TerunGenerationModel(new[] { new TerunGenerationType("Demo", "Drift", new[] { GenMember("Demo", "Drift", "_value", "/demo/value", "double") }) });
            Assert.False(TerunGenerationDescriptorComparer.Compare(typeFloat, typeDouble).IsSemanticEqual);

            var versionCmp = TerunGenerationDescriptorComparer.Compare(
                new TerunGenerationModel(Array.Empty<TerunGenerationType>(), descriptorVersion: 1, generatorVersion: "1.0.0"),
                new TerunGenerationModel(Array.Empty<TerunGenerationType>(), descriptorVersion: 2, generatorVersion: "1.0.0"));
            Assert.False(versionCmp.IsProvenanceEqual);
            Assert.Contains(versionCmp.ProvenanceDifferences, d => d.Contains("descriptorVersion", StringComparison.Ordinal));

            var arrayField = TerunManifestBuilder.Build(new[] { new TerunManifestMember("Demo", "Probe", "values", "field", "float[]", false, true, string.Empty, "/demo/values", 1f, string.Empty, (int)TerunPolicy.FixedRate, 0f) }).Sections.Terun.Types[0].Contracts[0].Fields[0];
            Assert.Equal("float32", arrayField.Type);
            Assert.True(arrayField.Array);

            var v1 = TerunManifestBuilder.Build(Array.Empty<TerunManifestMember>(), manifestVersion: 1);
            var v2 = TerunManifestBuilder.Build(Array.Empty<TerunManifestMember>(), manifestVersion: 2);
            Assert.Equal(v1.Sections.Terun.ManifestHash, v2.Sections.Terun.ManifestHash);
            Assert.NotEqual(v1.GlobalManifestHash, v2.GlobalManifestHash);

            Assert.Throws<InvalidOperationException>(() => TerunManifestBuilder.Build(new[] { Member("Demo", "Collision", "_", "field", "float", true, false, "", "/demo/a", 1f, "", (int)TerunPolicy.FixedRate, 0f) }));
            Assert.Throws<InvalidOperationException>(() => TerunManifestBuilder.Build(new[]
            {
                Member("Demo", "Collision", "__value", "field", "float", true, false, "", "/demo/a", 1f, "", (int)TerunPolicy.FixedRate, 0f),
                Member("Demo", "Collision", "value", "field", "float", true, false, "", "/demo/a", 1f, "", (int)TerunPolicy.FixedRate, 0f)
            }));
            Assert.Throws<ArgumentException>(() => new Unity2FoxgloveProtobufRegistrySection("protobuf", "hash", "descriptor", 2, new[] { new Unity2FoxgloveProtobufRegistryEntry("foxglove.Log", "T", "debug", true, string.Empty) }));
            Assert.Throws<ArgumentException>(() => new Unity2FoxgloveSdkTypedPublishersSection(2, new[] { new Unity2FoxgloveSdkTypedPublisherEntry("Publisher", "typed", "family", "/topic", "foxglove.Log", true, true, false, false, string.Empty) }));
        }

        private static TerunManifestMember Member(string ns, string className, string memberName, string memberKind, string typeName, bool isValueType, bool isArray, string elementTypeName, string topic, float hz, string schemaName, int policy, float tolerance)
            => new TerunManifestMember(ns, className, memberName, memberKind, typeName, isValueType, isArray, elementTypeName, topic, hz, schemaName, policy, tolerance);

        private static TerunGenerationModel ModelWithTopic(string topic)
            => new TerunGenerationModel(new[] { new TerunGenerationType("Demo", "TopicProbe", new[] { GenMember("Demo", "TopicProbe", "value", topic, "float", 10f) }) });

        private static TerunGenerationMember GenMember(string ns, string className, string memberName, string topic, string typeName, float hz = 1f)
            => new TerunGenerationMember(ns, className, memberName, "field", typeName, true, false, string.Empty, topic, hz, string.Empty, (int)TerunPolicy.FixedRate, 0f, "Test", 0, string.Empty);

        private static Diagnostic[] RunTopicGeneratorDiagnostics(string topic)
        {
            var source = "using Terun; using Unity.FoxgloveSDK.Components; public partial class InvalidTopicProbe { [Terun(\"" + topic + "\")] public float value; }";
            var syntaxTree = CSharpSyntaxTree.ParseText(source, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9));
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p)).Concat(new[] { MetadataReference.CreateFromFile(typeof(TerunAttribute).Assembly.Location) }).ToArray();
            var compilation = CSharpCompilation.Create("TerunTopicProbe", new[] { syntaxTree }, references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            GeneratorDriver driver = CSharpGeneratorDriver.Create(new ISourceGenerator[] { new FoxgloveLogSourceGenerator().AsSourceGenerator() }, parseOptions: CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9));
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var driverDiags);
            return driverDiags.Concat(output.GetDiagnostics()).ToArray();
        }
    }
}
