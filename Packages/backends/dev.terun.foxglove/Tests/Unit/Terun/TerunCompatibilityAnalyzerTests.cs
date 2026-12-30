// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Compatibility taxonomy, metadata version and policy vectors.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed partial class TerunCompatibilityAnalyzerTests
    {
        [Fact]
        public void ExactAndPolicyOnlyChangesAreDisjoint()
        {
            var exact = Analyze("g", "c", "b", "p", "g", "c", "b", "p");
            Assert.Equal(TerunCompatibilityClass.Exact, exact.Classification);

            var policy = Analyze("g", "c", "b", "p", "g2", "c", "b", "p2");
            Assert.Equal(TerunCompatibilityClass.PolicyOnlyChange, policy.Classification);
        }

        [Fact]
        public void BindingAndBreakingChangesAreReportedPerTopic()
        {
            var binding = Analyze("g", "c", "b", "p", "g2", "c", "b2", "p");
            Assert.Equal(TerunCompatibilityClass.BindingOnlyChange, binding.Classification);
            Assert.Contains("/state: contract same / binding changed / policy same", binding.Message, StringComparison.Ordinal);

            var breaking = Analyze("g", "c", "b", "p", "g2", "c2", "b", "p", "double");
            Assert.Equal(TerunCompatibilityClass.Breaking, breaking.Classification);
        }

        [Fact]
        public void VersionOneWithoutFieldDigestsIsUnknownAndCompatiblePolicyIsExplicit()
        {
            var recorded = Manifest("g", "c", "b", "p", "int32");
            var current = Manifest("g2", "c2", "b2", "p2", "int32", "string");
            var legacy = TerunSchemaMcapMetadata.CreateRecord(recorded);
            legacy.SchemaMetadataVersion = 1;
            legacy.Contracts[0].Fields = null;

            var result = TerunCompatibilityAnalyzer.Analyze(legacy, current);
            Assert.Equal(TerunCompatibilityClass.Unknown, result.Classification);
            Assert.Equal(TerunCompatibilityDecision.Block, result.Decide(SchemaIdentityMode.Strict));
            Assert.Equal(TerunCompatibilityDecision.Block, result.Decide(SchemaIdentityMode.Compatible));
            Assert.Equal(TerunCompatibilityDecision.Warn, result.Decide(SchemaIdentityMode.Warn));
        }

        [Fact]
        public void LegacyRecordingWithTheSameGlobalHashStaysExact()
        {
            var current = Manifest("g", "c", "b", "p", "int32");

            var legacyVersion = TerunSchemaMcapMetadata.CreateRecord(current);
            legacyVersion.SchemaMetadataVersion = 1;
            legacyVersion.Contracts[0].Fields = null;
            var versionResult = TerunCompatibilityAnalyzer.Analyze(legacyVersion, current);

            var missingDigests = TerunSchemaMcapMetadata.CreateRecord(current);
            missingDigests.Contracts[0].Fields = null;
            var digestResult = TerunCompatibilityAnalyzer.Analyze(missingDigests, current);

            // The global manifest hash already proves the contract universe is identical; field
            // digests only enable field-level reasoning, so their absence must not block a replay
            // of a recording that matches the current build exactly.
            Assert.Equal(TerunCompatibilityClass.Exact, versionResult.Classification);
            Assert.Equal(TerunCompatibilityClass.Exact, digestResult.Classification);
            Assert.Equal(TerunCompatibilityDecision.Proceed, versionResult.Decide(SchemaIdentityMode.Strict));
            Assert.Equal(TerunCompatibilityDecision.Proceed, digestResult.Decide(SchemaIdentityMode.Strict));

            var guard = TerunSchemaMcapMetadata.Evaluate(legacyVersion, current, SchemaIdentityMode.Strict);
            Assert.Equal(TerunReplaySchemaGuardState.Match, guard.State);
            Assert.False(guard.IsBlocking);
        }

        [Fact]
        public void StrictModeBlocksWhenCurrentSchemaInfoIsMissing()
        {
            var recorded = TerunSchemaMcapMetadata.CreateRecord(Manifest("g", "c", "b", "p", "int32"));

            var strict = TerunSchemaMcapMetadata.Evaluate(recorded, null, SchemaIdentityMode.Strict);
            var warn = TerunSchemaMcapMetadata.Evaluate(recorded, null, SchemaIdentityMode.Warn);

            Assert.True(strict.IsBlocking, strict.Message);
            Assert.False(warn.IsBlocking, warn.Message);
        }

        [Fact]
        public void FindingsQualifyRepeatedTopicsAndNameAddedOrRemovedContracts()
        {
            var recorded = ManifestWithContracts(
                "old",
                Contract("c-json", "b-json", "p-json", encoding: "json"),
                Contract("c-proto", "b-proto", "p-proto", encoding: "protobuf"));
            var current = ManifestWithContracts(
                "new",
                Contract("c-json", "b-json", "p-json", encoding: "json"),
                Contract("c-proto2", "b-proto", "p-proto", encoding: "protobuf"));

            var result = TerunCompatibilityAnalyzer.Analyze(
                TerunSchemaMcapMetadata.CreateRecord(recorded), current);

            // Two contracts share the topic, so each line has to carry the rest of the identity.
            Assert.Contains("/state [json/Publish]: contract same / binding same / policy same", result.Message, StringComparison.Ordinal);
            Assert.Contains("/state [protobuf/Publish]: contract changed / binding same / policy same", result.Message, StringComparison.Ordinal);

            var added = ManifestWithContracts(
                "newer",
                Contract("c-json", "b-json", "p-json", encoding: "json"),
                Contract("c-proto", "b-proto", "p-proto", encoding: "protobuf"),
                Contract("c-extra", "b-extra", "p-extra", topic: "/extra", encoding: "json"));
            var addedResult = TerunCompatibilityAnalyzer.Analyze(
                TerunSchemaMcapMetadata.CreateRecord(recorded), added);
            Assert.Contains("/extra: added", addedResult.Message, StringComparison.Ordinal);

            var removedResult = TerunCompatibilityAnalyzer.Analyze(
                TerunSchemaMcapMetadata.CreateRecord(added), recorded);
            Assert.Contains("/extra: removed", removedResult.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void AddedFieldIsBackwardCompatibleAndRemovedFieldIsForwardCompatible()
        {
            var recorded = Manifest("old", "c", "b", "p", "int32");
            var added = Manifest("new", "c2", "b2", "p2", "int32", "string");
            var addedResult = TerunCompatibilityAnalyzer.Analyze(TerunSchemaMcapMetadata.CreateRecord(recorded), added);
            Assert.Equal(TerunCompatibilityClass.BackwardCompatible, addedResult.Classification);

            var removed = Manifest("newer", "c3", "b3", "p3", "int32");
            var removedResult = TerunCompatibilityAnalyzer.Analyze(TerunSchemaMcapMetadata.CreateRecord(added), removed);
            Assert.Equal(TerunCompatibilityClass.ForwardCompatible, removedResult.Classification);
        }

        [Fact]
        public void ReplacingEveryContractIsNotBackwardCompatible()
        {
            var recorded = ManifestWithContracts(
                "recorded",
                Contract("old-contract", "old-binding", "old-policy", topic: "/old"));
            var current = ManifestWithContracts(
                "current",
                Contract("new-contract", "new-binding", "new-policy", topic: "/new"));

            var result = TerunCompatibilityAnalyzer.Analyze(
                TerunSchemaMcapMetadata.CreateRecord(recorded),
                current);

            Assert.Equal(TerunCompatibilityClass.Breaking, result.Classification);
        }

        [Fact]
        public void JsonFieldAddedBeforeExistingNamesRemainsBackwardCompatible()
        {
            var recorded = ManifestWithContracts(
                "recorded",
                ContractWithFields(
                    "old-contract", "old-binding", "old-policy", "json",
                    new TerunSchemaFieldInfo("b", "b", "field", "int32", false, false),
                    new TerunSchemaFieldInfo("c", "c", "field", "string", false, false)));
            var current = ManifestWithContracts(
                "current",
                ContractWithFields(
                    "new-contract", "new-binding", "new-policy", "json",
                    new TerunSchemaFieldInfo("a", "a", "field", "bool", false, false),
                    new TerunSchemaFieldInfo("b", "b", "field", "int32", false, false),
                    new TerunSchemaFieldInfo("c", "c", "field", "string", false, false)));

            var result = TerunCompatibilityAnalyzer.Analyze(
                TerunSchemaMcapMetadata.CreateRecord(recorded),
                current);

            Assert.Equal(TerunCompatibilityClass.BackwardCompatible, result.Classification);
        }

        [Fact]
        public void ProtobufFieldDigestWithoutFieldNumbersDoesNotClaimBackwardCompatibility()
        {
            var recorded = ManifestWithContracts(
                "recorded",
                ContractWithFields(
                    "old-contract", "old-binding", "old-policy", "protobuf",
                    new TerunSchemaFieldInfo("a", "a", "field", "int32", false, false)));
            var current = ManifestWithContracts(
                "current",
                ContractWithFields(
                    "new-contract", "new-binding", "new-policy", "protobuf",
                    new TerunSchemaFieldInfo("a", "a", "field", "int32", false, false),
                    new TerunSchemaFieldInfo("b", "b", "field", "string", false, false)));

            var result = TerunCompatibilityAnalyzer.Analyze(
                TerunSchemaMcapMetadata.CreateRecord(recorded),
                current);

            Assert.Equal(TerunCompatibilityClass.Unknown, result.Classification);
            Assert.Contains("protobuf field metadata", result.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void CompatiblePolicyAcceptsOnlyPolicyAndBackwardClasses()
        {
            var policy = Analyze("g", "c", "b", "p", "g2", "c", "b", "p2");
            Assert.Equal(TerunCompatibilityDecision.Proceed, policy.Decide(SchemaIdentityMode.Compatible));
            var binding = Analyze("g", "c", "b", "p", "g2", "c", "b2", "p");
            Assert.Equal(TerunCompatibilityDecision.Block, binding.Decide(SchemaIdentityMode.Compatible));
        }

        [Fact]
        public void MultipleEncodingsOnOneTopicUseTheFullContractIdentity()
        {
            var recorded = ManifestWithContracts(
                "same",
                Contract("c-json", "b-json", "p-json", encoding: "json"),
                Contract("c-proto", "b-proto", "p-proto", encoding: "protobuf"));
            var current = ManifestWithContracts(
                "same",
                Contract("c-json", "b-json", "p-json", encoding: "json"),
                Contract("c-proto", "b-proto", "p-proto", encoding: "protobuf"));

            var result = TerunCompatibilityAnalyzer.Analyze(
                TerunSchemaMcapMetadata.CreateRecord(recorded),
                current);

            Assert.Equal(TerunCompatibilityClass.Exact, result.Classification);
            Assert.Equal(2, result.Findings.Count);
        }

        [Fact]
        public void PolicyComparisonDoesNotCrossMatchDifferentContracts()
        {
            var recorded = ManifestWithContracts(
                "recorded",
                Contract("c-a", "b-a", "p-a", topic: "/a"),
                Contract("c-b", "b-b", "p-b", topic: "/b"));
            var current = ManifestWithContracts(
                "current",
                Contract("c-a", "b-a", "p-a", topic: "/a"),
                Contract("c-b", "b-b", "p-b", topic: "/b"));

            var result = TerunCompatibilityAnalyzer.Analyze(
                TerunSchemaMcapMetadata.CreateRecord(recorded),
                current);

            Assert.Equal(TerunCompatibilityClass.Breaking, result.Classification);
        }

        [Fact]
        public void BindingComparisonDoesNotCrossMatchDifferentContracts()
        {
            var recorded = ManifestWithContracts(
                "recorded",
                Contract("c-a", "b-a", "p-a", topic: "/a"),
                Contract("c-b", "b-b", "p-a", topic: "/b"));
            var current = ManifestWithContracts(
                "current",
                Contract("c-a", "b-a", "p-a", topic: "/a"),
                Contract("c-b", "b-b", "p-a", topic: "/b"));

            var result = TerunCompatibilityAnalyzer.Analyze(
                TerunSchemaMcapMetadata.CreateRecord(recorded),
                current);

            Assert.Equal(TerunCompatibilityClass.Breaking, result.Classification);
        }

        [Fact]
        public void DirectionScopedContractsPersistFlowAndRemainDistinct()
        {
            var recorded = ManifestWithContracts(
                "same",
                Contract("c-publish", "b-publish", "p-publish", flow: "Publish"),
                Contract("c-subscribe", "b-subscribe", "p-subscribe", flow: "Subscribe"));
            var current = ManifestWithContracts(
                "same",
                Contract("c-publish", "b-publish", "p-publish", flow: "Publish"),
                Contract("c-subscribe", "b-subscribe", "p-subscribe", flow: "Subscribe"));
            var record = TerunSchemaMcapMetadata.CreateRecord(recorded);

            Assert.All(record.Contracts, contract => Assert.False(string.IsNullOrEmpty(contract.Flow)));
            var result = TerunCompatibilityAnalyzer.Analyze(record, current);

            Assert.Equal(TerunCompatibilityClass.Exact, result.Classification);
            Assert.Equal(2, result.Findings.Count);
        }

        [Fact]
        public void ContractsThatDifferOnlyByFlowGetADeterministicCanonicalOrder()
        {
            // Topic, schema name and encoding are identical here, so Flow is the only tiebreaker the
            // comparer has left. Without it the comparison returns 0 and the canonical order follows
            // whatever order the manifest happened to enumerate, which would make the recorded
            // identity - and therefore every hash comparison built on it - non-deterministic.
            var manifest = ManifestWithContracts(
                "same",
                Contract("c-subscribe", "b-subscribe", "p-subscribe", flow: "Subscribe"),
                Contract("c-publish", "b-publish", "p-publish", flow: "Publish"));

            var record = TerunSchemaMcapMetadata.CreateRecord(manifest);

            Assert.Equal(2, record.Contracts.Count);
            Assert.Equal("Publish", record.Contracts[0].Flow);
            Assert.Equal("Subscribe", record.Contracts[1].Flow);
            Assert.Equal("c-publish", record.Contracts[0].ContractHash);
            Assert.Equal("c-subscribe", record.Contracts[1].ContractHash);
        }

        [Fact]
        public void LegacyVersionTwoWithoutFlowUsesAnUnambiguousCurrentContract()
        {
            var manifest = Manifest("same", "c", "b", "p");
            Assert.True(TerunSchemaMcapMetadata.TryCreateJson(manifest, out var json));
            var legacyRecord = JObject.Parse(json);
            legacyRecord["schemaMetadataVersion"] = 2;
            ((JObject)legacyRecord["contracts"][0]).Remove("flow");
            var legacyJson = legacyRecord.ToString();
            Assert.True(TerunSchemaMcapMetadata.TryParseJson(legacyJson, out var record, out var error), error);

            var result = TerunCompatibilityAnalyzer.Analyze(record, manifest);

            Assert.Equal(TerunCompatibilityClass.Exact, result.Classification);
            Assert.Equal("Publish", Assert.Single(result.Findings).Flow);
        }

        [Theory]
        [InlineData(3)]
        [InlineData(4)]
        public void OwnerlessRecordWithTwoDeclaringTypesRequiresMatchingGlobalHash(int recordedVersion)
        {
            var manifest = ManifestWithTwoTerunOwners();
            var record = TerunSchemaMcapMetadata.CreateRecord(manifest);
            record.SchemaMetadataVersion = recordedVersion;

            var legacy = JObject.FromObject(record);
            foreach (JObject row in legacy["contracts"])
                row.Remove("declaringType");
            var json = legacy.ToString();
            Assert.True(TerunSchemaMcapMetadata.TryParseJson(json, out record, out var error), error);
            var guard = TerunSchemaMcapMetadata.EvaluateRecordedJson(json, manifest, SchemaIdentityMode.Strict);

            Assert.False(guard.IsBlocking, guard.Message);
            Assert.Equal(TerunReplaySchemaGuardState.Match, guard.State);
            Assert.Equal(TerunCompatibilityClass.Exact, TerunCompatibilityAnalyzer.Analyze(record, manifest).Classification);
            record.GlobalManifestHash = "different";
            Assert.Equal(TerunCompatibilityClass.Unknown, TerunCompatibilityAnalyzer.Analyze(record, manifest).Classification);
        }

        [Theory]
        [InlineData("changed-policy", "int32", TerunCompatibilityClass.PolicyOnlyChange, false)]
        [InlineData("p", "string", TerunCompatibilityClass.Breaking, true)]
        public void ReplayComparesSharedTopicContractsByDeclaringType(
            string policy, string fieldType, TerunCompatibilityClass expected, bool compatibleBlocks)
        {
            var recorded = ManifestWithTwoTerunOwners(reverse: true);
            var current = ManifestWithTwoTerunOwners("changed", policy, fieldType);
            Assert.True(TerunSchemaMcapMetadata.TryCreateJson(recorded, out var json));
            Assert.True(TerunSchemaMcapMetadata.TryParseJson(json, out var record, out var error), error);
            var result = TerunCompatibilityAnalyzer.Analyze(record, current);
            Assert.Equal(expected, result.Classification);
            Assert.Equal(new[] { "Demo.First", "Demo.Second" }, result.Findings.Select(finding => finding.DeclaringType));
            Assert.False(result.Findings[0].PolicyChanged);
            Assert.False(result.Findings[0].ContractChanged);
            Assert.Equal(policy != "p", result.Findings[1].PolicyChanged);
            Assert.Equal(fieldType != "int32", result.Findings[1].ContractChanged);
            Assert.Contains("Demo.Second", result.Message);
            Assert.True(TerunSchemaMcapMetadata.EvaluateRecordedJson(json, current, SchemaIdentityMode.Strict).IsBlocking);
            Assert.Equal(compatibleBlocks, TerunSchemaMcapMetadata.EvaluateRecordedJson(json, current, SchemaIdentityMode.Compatible).IsBlocking);
        }

        [Fact]
        public void EmptyRecordingCanAcceptNewContractsThatShareATopic()
        {
            var record = TerunSchemaMcapMetadata.CreateRecord(ManifestWithContracts("empty"));
            var result = TerunCompatibilityAnalyzer.Analyze(record, ManifestWithTwoTerunOwners());
            Assert.Equal(TerunCompatibilityClass.BackwardCompatible, result.Classification);
            Assert.Equal(2, result.Findings.Count);
            Assert.All(result.Findings, item => Assert.Equal(TerunCompatibilityPresence.AddedInCurrent, item.Presence));
        }

        [Theory]
        [InlineData(3)]
        [InlineData(4)]
        public void OwnerlessRecordCanStillCompareAnUnambiguousPolicyChange(int version)
        {
            var before = Manifest("old", "c", "b", "p");
            var after = Manifest("new", "c", "b", "changed");
            Assert.True(TerunSchemaMcapMetadata.TryCreateJson(before, out var json));
            var legacy = JObject.Parse(json);
            legacy["schemaMetadataVersion"] = version;
            ((JObject)legacy["contracts"][0]).Remove("declaringType");
            Assert.True(TerunSchemaMcapMetadata.TryParseJson(legacy.ToString(), out var record, out var error), error);
            Assert.Equal(TerunCompatibilityClass.PolicyOnlyChange, TerunCompatibilityAnalyzer.Analyze(record, after).Classification);
        }

        [Fact]
        public void OwnerMetadataIsDeterministicAndPartialEvidenceIsUnknown()
        {
            Assert.True(TerunSchemaMcapMetadata.TryCreateJson(ManifestWithTwoTerunOwners(reverse: true), out var json));
            Assert.True(TerunSchemaMcapMetadata.TryCreateJson(ManifestWithTwoTerunOwners(), out var forward));
            Assert.Equal(forward, json);
            var partial = JObject.Parse(json);
            var rows = (JArray)partial["contracts"];
            Assert.Equal(new[] { "Demo.First", "Demo.Second" }, rows.Select(row => (string)row["declaringType"]));
            ((JObject)rows[0]).Remove("declaringType");
            Assert.True(TerunSchemaMcapMetadata.TryParseJson(partial.ToString(), out var incomplete, out var error), error);
            var current = ManifestWithTwoTerunOwners("changed", "changed-policy");
            Assert.Equal(TerunCompatibilityClass.Unknown, TerunCompatibilityAnalyzer.Analyze(incomplete, current).Classification);
        }

        private static TerunSchemaManifestInfo ManifestWithTwoTerunOwners(
            string global = "same", string secondPolicy = "p", string secondFieldType = "int32", bool reverse = false)
        {
            TerunSchemaTypeInfo TypeWithSharedTopic(string owner, string bindingHash, string policy, string fieldType) =>
                new TerunSchemaTypeInfo(owner, new[]
                {
                    new TerunSchemaContractInfo(owner, "/state", "Demo.Payload", "json", "c-" + fieldType, bindingHash,
                        policy, "Publish", 1f, 0f, new[] { new TerunSchemaFieldInfo("x", "x", "field", fieldType, false, false) },
                        flow: "Publish")
                });
            var types = new[]
            {
                TypeWithSharedTopic("Demo.First", "b1", "p", "int32"),
                TypeWithSharedTopic("Demo.Second", "b2", secondPolicy, secondFieldType)
            };
            if (reverse)
                Array.Reverse(types);
            return new TerunSchemaManifestInfo(4, "unit", "unit", 1, global, "manifest", types);
        }

        [Theory]
        [InlineData(false, false, SchemaIdentityMode.Strict, TerunReplaySchemaGuardState.MissingRecorded, false)]
        [InlineData(false, false, SchemaIdentityMode.Warn, TerunReplaySchemaGuardState.MissingRecorded, false)]
        [InlineData(true, false, SchemaIdentityMode.Strict, TerunReplaySchemaGuardState.MalformedRecorded, true)]
        [InlineData(true, false, SchemaIdentityMode.Warn, TerunReplaySchemaGuardState.MalformedRecorded, false)]
        [InlineData(true, true, SchemaIdentityMode.Strict, TerunReplaySchemaGuardState.Match, false)]
        [InlineData(true, true, SchemaIdentityMode.Warn, TerunReplaySchemaGuardState.Match, false)]
        [InlineData(true, true, SchemaIdentityMode.Strict, TerunReplaySchemaGuardState.Mismatch, true, true)]
        [InlineData(true, true, SchemaIdentityMode.Compatible, TerunReplaySchemaGuardState.Mismatch, false, true)]
        public void LoadedMcapReportsMissingMalformedAndMatchingTerunMetadata(
            bool includeMetadata, bool valid, SchemaIdentityMode mode, TerunReplaySchemaGuardState expected, bool blocked, bool changePolicy = false)
        {
            var path = Path.GetTempFileName();
            var current = ManifestWithTwoTerunOwners();
            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                TerunSchemaInfoRegistry.RegisterGenerated(changePolicy ? ManifestWithTwoTerunOwners("new", "changed-policy") : current);
                using (var file = File.Create(path))
                using (var recorder = new McapRecorder(file))
                {
                    if (includeMetadata)
                    {
                        Assert.True(TerunSchemaMcapMetadata.TryCreateJson(current, out var json));
                        recorder.WriteMetadata(TerunSchemaMcapMetadata.MetadataName, valid ? json : "{");
                    }
                    recorder.Close();
                }

                using var engine = new McapReplayEngine();
                engine.Load(path);
                var guard = ReplaySchemaGuard.EvaluateWithMode(engine, mode);
                Assert.Equal(expected, guard.State);
                Assert.Equal(blocked, guard.IsBlocking);
            }
            finally
            {
                TerunSchemaInfoRegistry.ClearForTests();
                File.Delete(path);
            }
        }

        [Fact]
        public void MovingAFieldIntoANestedObjectBreaksV4ButRetainsV3Comparison()
        {
            var leaf = new TerunTypeShapeInfo(TerunTypeShapeInfoKind.Canonical, "System.Single", "float32",
                false, TerunCollectionInfoKind.None, null, null, null, true, true);
            var b = new TerunTypeFieldInfo("b", "b", leaf);
            var c = new TerunTypeFieldInfo("c", "c", leaf);
            TerunTypeShapeInfo ObjectShape(string type, params TerunTypeFieldInfo[] fields) =>
                new TerunTypeShapeInfo(TerunTypeShapeInfoKind.Object, type, "", false,
                    TerunCollectionInfoKind.None, null, fields, null);
            TerunSchemaFieldInfo Payload(TerunTypeShapeInfo shape) =>
                new TerunSchemaFieldInfo("x", "x", "field", "Demo.X", false, false, aggregate: true, typeShape: shape);

            var before = Payload(ObjectShape("Demo.X", new TerunTypeFieldInfo("a", "a", ObjectShape("Demo.A", c)), b));
            var after = Payload(ObjectShape("Demo.X", new TerunTypeFieldInfo("a", "a", ObjectShape("Demo.A", c, b))));
            var extra = new TerunSchemaFieldInfo("extra", "extra", "field", "int32", false, false);
            var recorded = ManifestWithContracts("old", ContractWithFields("c1", "b1", "p1", "json", before));
            var changed = ManifestWithContracts("new", ContractWithFields("c2", "b2", "p2", "json", after, extra));
            var additive = ManifestWithContracts("new", ContractWithFields("c2", "b2", "p2", "json", before, extra));
            var record = TerunSchemaMcapMetadata.CreateRecord(recorded);

            Assert.Equal(TerunCompatibilityClass.Breaking, TerunCompatibilityAnalyzer.Analyze(record, changed).Classification);
            Assert.True(TerunSchemaMcapMetadata.Evaluate(record, changed, SchemaIdentityMode.Compatible).IsBlocking);
            Assert.Equal(TerunCompatibilityClass.BackwardCompatible, TerunCompatibilityAnalyzer.Analyze(record, additive).Classification);
            Assert.Equal(4, record.SchemaMetadataVersion);

            record.SchemaMetadataVersion = 3;
            record.Contracts[0].Fields[0].TypeShapeDigest = "78890932879360c257fae3c1d63cb6f87fdb021c9e24d56fc8aae89f350605c2";
            Assert.Equal(TerunCompatibilityClass.Exact, TerunCompatibilityAnalyzer.Analyze(record, recorded).Classification);
            Assert.Equal(TerunCompatibilityClass.BackwardCompatible, TerunCompatibilityAnalyzer.Analyze(record, additive).Classification);
            Assert.Equal(TerunCompatibilityClass.BackwardCompatible, TerunCompatibilityAnalyzer.Analyze(record, changed).Classification);
        }

        [Fact]
        public void DuplicateFullContractIdentityRemainsUnknown()
        {
            var recorded = ManifestWithContracts(
                "recorded",
                Contract("c-a", "b-a", "p-a"),
                Contract("c-b", "b-b", "p-b"));
            var current = Manifest("current", "c-a", "b-a", "p-a");

            var result = TerunCompatibilityAnalyzer.Analyze(
                TerunSchemaMcapMetadata.CreateRecord(recorded),
                current);

            Assert.Equal(TerunCompatibilityClass.Unknown, result.Classification);
            Assert.Contains("duplicate contract identities", result.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void WritersEmitVersionFourAndReadersAcceptLegacyVersionOne()
        {
            var current = Manifest("g", "c", "b", "p", "int32");
            Assert.True(TerunSchemaMcapMetadata.TryCreateJson(current, out var json));
            Assert.Contains("\"schemaMetadataVersion\":4", json, StringComparison.Ordinal);
            Assert.Contains("\"fields\":[", json, StringComparison.Ordinal);

            var legacy = json.Replace("\"schemaMetadataVersion\":4", "\"schemaMetadataVersion\":1", StringComparison.Ordinal)
                .Replace(",\"fields\":[{\"name\":\"field0\",\"canonicalType\":\"int32\",\"ordinal\":0,\"encoding\":\"json\",\"nullable\":false,\"array\":false,\"aggregate\":false,\"protobufFieldNumber\":0,\"typeShapeDigest\":\"\"}]", string.Empty, StringComparison.Ordinal);
            Assert.DoesNotContain("\"fields\"", legacy, StringComparison.Ordinal);
            Assert.True(TerunSchemaMcapMetadata.TryParseJson(legacy, out var record, out var error), error);
            Assert.Equal(1, record.SchemaMetadataVersion);
        }

    }
}
