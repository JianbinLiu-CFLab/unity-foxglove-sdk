// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Behavioral tests for Terun canonical manifest, debug overlay, schema info registry/writer, validator, descriptor round-trip, and reconciler.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.SourceGenerators;
using Unity.FoxgloveSDK.Tests;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    /// <summary>Covers Terun manifest fingerprinting, debug overlay validation, schema info registry/writer, generation model validation, and stale fallback cleanup.</summary>
    [Trait("Domain", "Terun")]
    public sealed class TerunManifestAndSchemaInfoTests
    {
        private const string ExpectedGlobalFixtureHash = "d4b1d5be368cc422c55cae737d4960f478c0a1e7d76d970ac0ba21d8b7cd19e0";
        private const string ExpectedTerunFixtureHash = "b35e6b56c8dd0da65b5d32b0835f130ae577bba655eefca8eef4fb66ddfec116";

        /// <summary>Canonical manifest JSON, hashes, change boundaries, ordering, normalization, and sidecar LF output stay deterministic.</summary>
        [Fact]
        public void CanonicalManifestHashesBoundariesOrderingAndEmptySidecarAreDeterministic()
        {
            var baseline = TerunManifestBuilder.Build(FixtureMembers());
            var json = TerunManifestJsonWriter.WriteCanonical(baseline);
            const string expectedJson = "{\"manifestVersion\":1,\"package\":\"Unity2Foxglove\",\"generator\":{\"name\":\"Terun\",\"majorVersion\":1},\"sections\":{\"terun\":{\"manifestHash\":\"262502c3999d4140c8b809fc0110ea5ea2fa4898702a117743140e672502fcef\",\"types\":[{\"declaringType\":\"Demo.RobotState\",\"contracts\":[{\"topic\":\"/phase112/battery\",\"schemaName\":\"\",\"wireSchemaName\":\"\",\"logicalSchemaName\":\"Demo.RobotState\",\"encoding\":\"json\",\"availability\":{\"publishAvailable\":true,\"subscribeAvailable\":false,\"unavailableDiagnosticId\":\"\",\"unavailableReason\":\"\"},\"contractHash\":\"3a171385ef84247fd8fc3fd37a49619155bec770691804c04d879f7e70cf5207\",\"bindingHash\":\"dd4037ff4397dca2231b374e9972cce8838883482d0ace1d422132193fdf9f52\",\"policyHash\":\"86bde8645ea3d1246bb10dc5a648b52c2da83848b7c63e30931e30a9cdd4f20d\",\"fields\":[{\"jsonName\":\"batteryLevel\",\"memberName\":\"_batteryLevel\",\"memberKind\":\"field\",\"type\":\"float32\",\"nullable\":false,\"array\":false,\"normalizedSchedule\":{\"policy\":2,\"hasExplicitHz\":true,\"hz\":10,\"tolerance\":0.00100000005,\"onlyIf\":\"\",\"conditionMemberKind\":\"None\"}}],\"policy\":{\"mode\":\"Change\",\"hz\":10,\"tolerance\":0.00100000005}}]}]}},\"globalManifestHash\":\"334930c7d8c46fb0db26af7a26e808b3b48628b2ada0db499b8b6e637bca707a\"}";
            var baselineContract = baseline.Sections.Terun.Types[0].Contracts[0];

            Assert.Equal(expectedJson, json);
            Assert.Equal("3a171385ef84247fd8fc3fd37a49619155bec770691804c04d879f7e70cf5207", baselineContract.ContractHash);
            Assert.Equal("dd4037ff4397dca2231b374e9972cce8838883482d0ace1d422132193fdf9f52", baselineContract.BindingHash);
            Assert.Equal("86bde8645ea3d1246bb10dc5a648b52c2da83848b7c63e30931e30a9cdd4f20d", baselineContract.PolicyHash);
            Assert.Equal("262502c3999d4140c8b809fc0110ea5ea2fa4898702a117743140e672502fcef", baseline.Sections.Terun.ManifestHash);
            Assert.Equal("334930c7d8c46fb0db26af7a26e808b3b48628b2ada0db499b8b6e637bca707a", baseline.GlobalManifestHash);
            Assert.True(TerunManifestHasher.IsLowercaseSha256Hex(baseline.GlobalManifestHash));

            var rateManifest = TerunManifestBuilder.Build(FixtureMembers(hz: 5f));
            var rateContract = rateManifest.Sections.Terun.Types[0].Contracts[0];
            Assert.NotEqual(baselineContract.PolicyHash, rateContract.PolicyHash);
            Assert.NotEqual(baselineContract.ContractHash, rateContract.ContractHash);
            Assert.Equal(baselineContract.BindingHash, rateContract.BindingHash);
            Assert.NotEqual(baseline.Sections.Terun.ManifestHash, rateManifest.Sections.Terun.ManifestHash);

            var typeManifest = TerunManifestBuilder.Build(FixtureMembers(typeName: "System.Double"));
            var typeContract = typeManifest.Sections.Terun.Types[0].Contracts[0];
            Assert.NotEqual(baselineContract.ContractHash, typeContract.ContractHash);
            Assert.NotEqual(baseline.Sections.Terun.ManifestHash, typeManifest.Sections.Terun.ManifestHash);

            var topicManifest = TerunManifestBuilder.Build(FixtureMembers(topic: "/phase112/renamed"));
            var topicContract = topicManifest.Sections.Terun.Types[0].Contracts[0];
            Assert.NotEqual(baselineContract.BindingHash, topicContract.BindingHash);
            Assert.NotEqual(baseline.Sections.Terun.ManifestHash, topicManifest.Sections.Terun.ManifestHash);

            var shuffled = new List<TerunManifestMember>
            {
                Member("Demo", "RobotState", "_temperatures", "field", "System.Collections.Generic.List`1[[System.Single]]", true, true, "System.Single", "/phase112/temperature", 1f, "", (int)TerunPolicy.FixedRate, 0f),
                Member("Demo", "RobotState", "_name", "field", "System.String", false, false, "", "/phase112/name", 1f, "", (int)TerunPolicy.FixedRate, 0f),
                Member("Demo", "RobotState", "_batteryLevel", "field", "System.Single", true, false, "", "/phase112/battery", -10f, "", (int)TerunPolicy.Change, -1f)
            };
            var sorted = shuffled.OrderBy(m => m.Topic, StringComparer.Ordinal).ToList();
            Assert.Equal(
                TerunManifestJsonWriter.WriteCanonical(TerunManifestBuilder.Build(sorted)),
                TerunManifestJsonWriter.WriteCanonical(TerunManifestBuilder.Build(shuffled)));

            var contracts = TerunManifestBuilder.Build(shuffled).Sections.Terun.Types[0].Contracts;
            var battery = contracts.First(c => c.Topic == "/phase112/battery");
            var name = contracts.First(c => c.Topic == "/phase112/name");
            var temps = contracts.First(c => c.Topic == "/phase112/temperature");
            Assert.Equal("float32", battery.Fields[0].Type);
            Assert.False(battery.Fields[0].Nullable);
            Assert.False(battery.Fields[0].Array);
            Assert.Equal(10f, battery.Policy.Hz);
            Assert.Equal(0f, battery.Policy.Tolerance);
            Assert.Equal("string", name.Fields[0].Type);
            Assert.True(name.Fields[0].Nullable);
            Assert.True(temps.Fields[0].Array);
            Assert.True(temps.Fields[0].Nullable);

            var empty = TerunManifestBuilder.Build(Array.Empty<TerunManifestMember>(), manifestVersion: TerunManifestWriter.CurrentManifestVersion);
            var emptyJson = TerunManifestJsonWriter.WriteCanonical(empty);
            var report = TerunManifestJsonWriter.WriteReport(empty, "2026-05-20T00:00:00.0000000Z", new[] { "report-only warning" });
            Assert.DoesNotContain("generatedAtUtc", emptyJson, StringComparison.Ordinal);
            Assert.Contains("generatedAtUtc", report, StringComparison.Ordinal);
            Assert.Contains("report-only warning", report, StringComparison.Ordinal);
            Assert.Equal(4, TerunManifestWriter.CurrentManifestVersion);

            var tempRoot = CreateTempDirectory("manifest");
            try
            {
                var manifestPath = Path.Combine(tempRoot, "terun.manifest.json");
                var hashPath = Path.Combine(tempRoot, "terun.manifest.hash");
                File.WriteAllText(manifestPath, "{\"stale\":true}");
                TerunManifestWriter.WriteManifestFiles(tempRoot, Array.Empty<TerunManifestMember>(), "2026-05-20T00:00:00.0000000Z");
                Assert.Equal(emptyJson, File.ReadAllText(manifestPath));
                var hashBytes = File.ReadAllBytes(hashPath);
                Assert.Equal(Encoding.ASCII.GetBytes(empty.GlobalManifestHash + "\n"), hashBytes);
            }
            finally { TryDeleteDirectory(tempRoot); }
        }

        /// <summary>Debug overlay envelope deep-copies nested dictionaries, enforces /debug/ topics, rejects binary values, and caps depth at eight.</summary>
        [Fact]
        public void DebugOverlayEnvelopeDeepCopiesRejectsInvalidInputsAndCapsDepth()
        {
            var nested = new Dictionary<string, object> { ["value"] = 1 };
            Assert.True(FoxgloveDebugOverlayEnvelope.TryCreate("/debug/overlay", "Planner", new Dictionary<string, object> { ["iteration"] = 12, ["nested"] = nested }, "short", out var env));
            nested["value"] = 2;
            var json = JObject.FromObject(env);
            Assert.Equal(1, (int)json["version"]);
            Assert.Equal("debugOverlay", (string)json["kind"]);
            Assert.Equal("Planner", (string)json["source"]);
            Assert.Equal("short", (string)json["label"]);
            Assert.Equal(1, (int)json["values"]["nested"]["value"]);

            Assert.True(FoxgloveDebugOverlayEnvelope.TryCreateValue("/debug/overlay", "Planner", "frame", 42, null, out var single));
            var singleJson = JObject.FromObject(single);
            Assert.Equal(42, (int)singleJson["values"]["frame"]);
            Assert.False(singleJson.ContainsKey("label"));

            Assert.True(FoxgloveDebugOverlayEnvelope.IsValidTopic("/debug/overlay"));
            Assert.False(FoxgloveDebugOverlayEnvelope.IsValidTopic(""));
            Assert.False(FoxgloveDebugOverlayEnvelope.IsValidTopic("debug/overlay"));
            Assert.False(FoxgloveDebugOverlayEnvelope.IsValidTopic("/robot/state"));
            Assert.False(FoxgloveDebugOverlayEnvelope.IsValidTopic("   "));
            Assert.False(FoxgloveDebugOverlayEnvelope.TryCreate("/debug/overlay", "", new Dictionary<string, object> { ["ok"] = 1 }, null, out _));
            Assert.False(FoxgloveDebugOverlayEnvelope.TryCreate("/debug/overlay", "Planner", null, null, out _));
            Assert.False(FoxgloveDebugOverlayEnvelope.TryCreate("/debug/overlay", "Planner", new Dictionary<string, object>(), null, out _));
            Assert.False(FoxgloveDebugOverlayEnvelope.TryCreate("/debug/overlay", "Planner", new Dictionary<string, object> { [""] = 1 }, null, out _));

            Assert.False(FoxgloveDebugOverlayEnvelope.TryCreateValue("/debug/overlay", "Planner", "bytes", new byte[] { 1 }, null, out _));
            Assert.False(FoxgloveDebugOverlayEnvelope.TryCreateValue("/debug/overlay", "Planner", "bytes", new List<byte> { 1 }, null, out _));
            Assert.False(FoxgloveDebugOverlayEnvelope.TryCreateValue("/debug/overlay", "Planner", "bytes", new ReadOnlyMemory<byte>(new byte[] { 1 }), null, out _));
            Assert.False(FoxgloveDebugOverlayEnvelope.TryCreateValue("/debug/overlay", "Planner", "bytes", new ArraySegment<byte>(new byte[] { 1 }), null, out _));
            Assert.False(FoxgloveDebugOverlayEnvelope.TryCreateValue("/debug/overlay", "Planner", "stream", new MemoryStream(new byte[] { 1 }), null, out _));
            Assert.True(FoxgloveDebugOverlayEnvelope.TryCreateValue("/debug/overlay", "Planner", "nested", BuildNestedDictionary(7), null, out _));
            Assert.False(FoxgloveDebugOverlayEnvelope.TryCreateValue("/debug/overlay", "Planner", "nested", BuildNestedDictionary(8), null, out _));

            var fixedRate = TerunManifestBuilder.Build(new[] { Member("Demo", "RobotState", "_batteryLevel", "field", "System.Single", true, false, "", "/phase112/battery", 10f, "", (int)TerunPolicy.FixedRate, 0.001f) });
            Assert.Equal(ExpectedTerunFixtureHash, fixedRate.Sections.Terun.ManifestHash);
            Assert.Equal(ExpectedGlobalFixtureHash, fixedRate.GlobalManifestHash);
        }

        /// <summary>Schema info writer emits deterministic BOM-free source, preserves existing meta files, handles escaped constants, rejects non-finite rates, and replaces read-only files atomically.</summary>
        [Fact]
        public void SchemaInfoWriterAndRegistryEnforceHashesConflictsMetaPreservationAndAtomicWrites()
        {
            var manifest = CreateFixedRateFixtureManifest();
            var source = TerunSchemaInfoWriter.GenerateSource(manifest);
            var verification = TerunSchemaInfoWriter.VerifyGeneratedInfo(manifest, source);
            Assert.True(verification.IsValid);
            Assert.Equal(ExpectedGlobalFixtureHash, verification.ActualGlobalManifestHash);
            Assert.Equal(ExpectedTerunFixtureHash, verification.ActualTerunManifestHash);
            Assert.Contains("public const int TypeCount = 1;", source, StringComparison.Ordinal);
            Assert.Contains("TerunSchemaInfoRegistry.RegisterGenerated", source, StringComparison.Ordinal);
            Assert.Contains("RuntimeInitializeOnLoadMethod", source, StringComparison.Ordinal);
            Assert.DoesNotContain("#if !UNITY_EDITOR", source, StringComparison.Ordinal);

            var escapedManifest = new TerunCanonicalManifest(
                1,
                "package",
                new TerunManifestGenerator("generator", 1),
                new TerunManifestSections(new TerunManifestTerunSection("fox\\\"hash", Array.Empty<TerunManifestType>())),
                "global\\\"hash");
            Assert.True(TerunSchemaInfoWriter.VerifyGeneratedInfo(escapedManifest, TerunSchemaInfoWriter.GenerateSource(escapedManifest)).IsValid);
            Assert.Throws<ArgumentOutOfRangeException>(() => TerunSchemaInfoWriter.GenerateSource(BuildManifestWithRate("BadFloat", "/bad_float", float.NaN)));

            var first = ToRuntimeInfo(manifest);
            var conflicting = new TerunSchemaManifestInfo(first.ManifestVersion, first.PackageName, first.GeneratorName, first.GeneratorMajorVersion, new string('0', 64), first.TerunManifestHash, first.Types);
            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                Assert.False(TerunSchemaInfoRegistry.HasGeneratedSchemaInfo);
                TerunSchemaInfoRegistry.RegisterGenerated(first);
                Assert.True(TerunSchemaInfoRegistry.HasGeneratedSchemaInfo);
                Assert.Same(first, TerunSchemaInfoRegistry.Current);
                TerunSchemaInfoRegistry.RegisterGenerated(ToRuntimeInfo(manifest));
                Assert.False(TerunSchemaInfoRegistry.HasConflict);
                TerunSchemaInfoRegistry.RegisterGenerated(conflicting);
                Assert.True(TerunSchemaInfoRegistry.HasConflict);
                Assert.Same(first, TerunSchemaInfoRegistry.Current);
                Assert.Equal(conflicting.GlobalManifestHash, TerunSchemaInfoRegistry.ConflictingHash);
                Assert.Contains("different manifest hash", TerunSchemaInfoRegistry.ConflictMessage, StringComparison.Ordinal);
            }
            finally { TerunSchemaInfoRegistry.ClearForTests(); }

            var tempRoot = CreateTempDirectory("schema-info");
            try
            {
                var written = TerunSchemaInfoWriter.WriteGeneratedInfoFiles(tempRoot, manifest);
                var sourcePath = Path.Combine(tempRoot, TerunSchemaInfoWriter.SchemaInfoFileName);
                var metaPath = Path.Combine(tempRoot, TerunSchemaInfoWriter.SchemaInfoMetaFileName);
                Assert.True(written.IsValid);
                var initialSource = File.ReadAllText(sourcePath);
                Assert.False(File.ReadAllBytes(sourcePath).Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }));
                var metaLines = File.ReadAllLines(metaPath);
                Assert.True(metaLines.Any(l => l == "fileFormatVersion: 2"));
                Assert.True(metaLines.Any(l => l.StartsWith("guid:", StringComparison.Ordinal)));
                const string customMeta = "fileFormatVersion: 2\nguid: 11111111111111111111111111111111\n";
                File.WriteAllText(metaPath, customMeta);
                File.SetAttributes(sourcePath, File.GetAttributes(sourcePath) | FileAttributes.ReadOnly);
                var probeB = BuildManifestWithRate("ProbeB", "/probe_b", 1f);
                TerunSchemaInfoWriter.WriteGeneratedInfoFiles(tempRoot, probeB);
                Assert.Equal(customMeta, File.ReadAllText(metaPath));
                var rewritten = File.ReadAllText(sourcePath);
                Assert.NotEqual(initialSource, rewritten);
                Assert.True(TerunSchemaInfoWriter.VerifyGeneratedInfo(probeB, rewritten).IsValid);
                Assert.Empty(Directory.EnumerateFiles(tempRoot, "*.tmp-*"));
            }
            finally
            {
                ClearReadOnlyFiles(tempRoot);
                TryDeleteDirectory(tempRoot);
            }
        }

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

        /// <summary>Stale owned generated files and metas are removed while preserving user files, handling read-only failures cleanly, and warning on locked meta deletions.</summary>
        [Fact]
        public void ReconcilerCleansStaleOwnedFilesPreservesUserFilesAndReportsReadOnlyAndMetaFailures()
        {
            var directory = CreateTempDirectory("reconcile");
            var readOnlyDirectory = CreateTempDirectory("reconcile-ro");
            var lockedDirectory = CreateTempDirectory("reconcile-locked");
            var originalWarningSink = TerunGeneratedSourceReconciler.MetaDeleteWarningSink;
            var originalDeleteAction = TerunGeneratedSourceReconciler.MetaDeleteAction;
            try
            {
                var current = Path.Combine(directory, "Current_Terun.g.cs");
                var stale = Path.Combine(directory, "Stale_Terun.g.cs");
                var user = Path.Combine(directory, "User_Terun.g.cs");
                File.WriteAllText(current, OwnedSource("Current"));
                File.WriteAllText(stale, OwnedSource("Stale"));
                File.WriteAllText(stale + ".meta", "fileFormatVersion: 2\n");
                File.WriteAllText(user, "// user-authored\n");

                var deleted = TerunGeneratedSourceReconciler.ReconcileGeneratedSourceFiles(directory, new[] { "Current_Terun.g.cs" });
                Assert.Equal(new[] { "Stale_Terun.g.cs" }, deleted);
                Assert.True(File.Exists(current));
                Assert.False(File.Exists(stale));
                Assert.False(File.Exists(stale + ".meta"));
                Assert.True(File.Exists(user));

                var readOnly = Path.Combine(readOnlyDirectory, "ReadOnly_Terun.g.cs");
                File.WriteAllText(readOnly, OwnedSource("ReadOnly"));
                File.SetAttributes(readOnly, File.GetAttributes(readOnly) | FileAttributes.ReadOnly);
                var readOnlyError = Assert.Throws<InvalidOperationException>(() => TerunGeneratedSourceReconciler.ReconcileGeneratedSourceFiles(readOnlyDirectory, Array.Empty<string>()));
                Assert.Contains("ReadOnly_Terun.g.cs", readOnlyError.Message, StringComparison.Ordinal);

                var locked = Path.Combine(lockedDirectory, "MetaLocked_Terun.g.cs");
                var lockedMeta = locked + ".meta";
                string warning = null;
                File.WriteAllText(locked, OwnedSource("MetaLocked"));
                File.WriteAllText(lockedMeta, "fileFormatVersion: 2\n");
                TerunGeneratedSourceReconciler.MetaDeleteAction = _ => throw new IOException("simulated meta delete failure");
                TerunGeneratedSourceReconciler.MetaDeleteWarningSink = message => warning = message;
                Assert.Equal(new[] { "MetaLocked_Terun.g.cs" }, TerunGeneratedSourceReconciler.ReconcileGeneratedSourceFiles(lockedDirectory, Array.Empty<string>()));
                Assert.False(File.Exists(locked));
                Assert.True(File.Exists(lockedMeta));
                Assert.NotNull(warning);
                Assert.Contains("MetaLocked_Terun.g.cs.meta", warning, StringComparison.Ordinal);
            }
            finally
            {
                TerunGeneratedSourceReconciler.MetaDeleteWarningSink = originalWarningSink;
                TerunGeneratedSourceReconciler.MetaDeleteAction = originalDeleteAction;
                ClearReadOnlyFiles(readOnlyDirectory);
                TryDeleteDirectory(directory);
                TryDeleteDirectory(readOnlyDirectory);
                TryDeleteDirectory(lockedDirectory);
            }
        }

        /// <summary>Schema inference registers canonical JSON schema for aggregate Terun types and skips legacy single-field schema names.</summary>
        [Fact]
        public void AggregateSchemaInferenceRegistersCanonicalContentAndSkipsLegacyNames()
        {
            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                var registry = new DefaultSchemaRegistry();
                TerunSchemaInfoRegistry.RegisterGenerated(CreateAggregateSchemaInfo(aggregate: true, schemaName: "Demo.VehicleTelemetry"));
                TerunSchemaInfoRegistry.RegisterGeneratedSchemas(registry);
                Assert.True(registry.TryGetSchema("Demo.VehicleTelemetry", FoxgloveSchemaDefinitions.JsonSchemaEncoding, out var entry));
                Assert.Contains("\"speed\":{\"anyOf\":[{\"type\":\"number\"},{\"type\":\"null\"}]}", entry.Content, StringComparison.Ordinal);
                Assert.Contains("\"enabled\":{\"type\":\"boolean\"}", entry.Content, StringComparison.Ordinal);
                Assert.Contains("\"x\":{\"anyOf\":[{\"type\":\"number\"},{\"type\":\"null\"}]}", entry.Content, StringComparison.Ordinal);
            }
            finally { TerunSchemaInfoRegistry.ClearForTests(); }

            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                var registry = new DefaultSchemaRegistry();
                TerunSchemaInfoRegistry.RegisterGenerated(CreateAggregateSchemaInfo(aggregate: false, schemaName: "foxglove.Log"));
                TerunSchemaInfoRegistry.RegisterGeneratedSchemas(registry);
                Assert.False(registry.TryGetSchema("foxglove.Log", FoxgloveSchemaDefinitions.JsonSchemaEncoding, out _));
            }
            finally { TerunSchemaInfoRegistry.ClearForTests(); }
        }

        private static IReadOnlyList<TerunManifestMember> FixtureMembers(string typeName = "System.Single", string topic = "/phase112/battery", float hz = 10f)
            => new[] { Member("Demo", "RobotState", "_batteryLevel", "field", typeName, true, false, "", topic, hz, "", (int)TerunPolicy.Change, 0.001f) };

        private static TerunCanonicalManifest CreateFixedRateFixtureManifest()
            => TerunManifestBuilder.Build(new[] { Member("Demo", "RobotState", "_batteryLevel", "field", "System.Single", true, false, "", "/phase112/battery", 10f, "", 1, 0.001f) });

        private static TerunCanonicalManifest BuildManifestWithRate(string className, string topic, float rateHz)
            => new TerunCanonicalManifest(
                1,
                "package",
                new TerunManifestGenerator("generator", 1),
                new TerunManifestSections(new TerunManifestTerunSection("foxhash", new[]
                {
                    new TerunManifestType("Validation." + className, new[]
                    {
                        new TerunManifestContract("Validation." + className, topic, "Validation." + className, "json", "contract", "binding", "policy", new[] { new TerunManifestField("_value", "_value", "field", "System.Single", true, false) }, new TerunManifestPolicy("", rateHz, 0f))
                    })
                })),
                "globalhash");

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

        private static TerunSchemaManifestInfo ToRuntimeInfo(TerunCanonicalManifest manifest)
            => new TerunSchemaManifestInfo(
                manifest.ManifestVersion,
                manifest.Package,
                manifest.Generator.Name,
                manifest.Generator.MajorVersion,
                manifest.GlobalManifestHash,
                manifest.Sections.Terun.ManifestHash,
                manifest.Sections.Terun.Types.Select(t => new TerunSchemaTypeInfo(t.DeclaringType, t.Contracts.Select(c => new TerunSchemaContractInfo(c.DeclaringType, c.Topic, c.SchemaName, c.Encoding, c.ContractHash, c.BindingHash, c.PolicyHash, c.Policy.Mode, c.Policy.Hz, c.Policy.Tolerance, c.Fields.Select(f => new TerunSchemaFieldInfo(f.JsonName, f.MemberName, f.MemberKind, f.Type, f.Nullable, f.Array)).ToList())).ToList())).ToList());

        private static TerunSchemaManifestInfo CreateAggregateSchemaInfo(bool aggregate, string schemaName)
            => new TerunSchemaManifestInfo(1, "Unity2Foxglove", "Terun", 1, "global", "terun", new[]
            {
                new TerunSchemaTypeInfo("Demo.VehicleTelemetry", new[]
                {
                    new TerunSchemaContractInfo("Demo.VehicleTelemetry", "/vehicle", schemaName, "json", "contract", "binding", "policy", "FixedRate", 10f, 0f, new[]
                    {
                        new TerunSchemaFieldInfo("speed", "_speed", "field", "float32", false, false, aggregate),
                        new TerunSchemaFieldInfo("enabled", "_enabled", "field", "bool", false, false, aggregate),
                        new TerunSchemaFieldInfo("position", "_position", "field", "unity.vector3.float32", false, false, aggregate)
                    })
                })
            });

        private static Dictionary<string, object> BuildNestedDictionary(int depth)
        {
            var root = new Dictionary<string, object>();
            var current = root;
            for (var i = 0; i < depth; i++) { var next = new Dictionary<string, object>(); current["next"] = next; current = next; }
            current["value"] = 1;
            return root;
        }

        private static string OwnedSource(string className)
            => "// <auto-generated/>\n// " + TerunGeneratedSourceReconciler.GeneratedSourceSentinel + "\npublic partial class " + className + " {}\n";

        private static string CreateTempDirectory(string tag)
        {
            var path = Path.Combine(Path.GetTempPath(), $"u2f-w4c1-{tag}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(path);
            return path;
        }

        private static void ClearReadOnlyFiles(string path)
        {
            if (!Directory.Exists(path)) return;
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                var attrs = File.GetAttributes(file);
                if ((attrs & FileAttributes.ReadOnly) != 0) File.SetAttributes(file, attrs & ~FileAttributes.ReadOnly);
            }
        }

        private static void TryDeleteDirectory(string path)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch { }
        }
    }
}
