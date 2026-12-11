// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/FoxRun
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

namespace Unity.FoxgloveSDK.UnitTests.FoxRun
{
    public sealed partial class FoxRunCompatibilityAnalyzerTests
    {
        [Fact]
        public void ExactAndPolicyOnlyChangesAreDisjoint()
        {
            var exact = Analyze("g", "c", "b", "p", "g", "c", "b", "p");
            Assert.Equal(FoxRunCompatibilityClass.Exact, exact.Classification);

            var policy = Analyze("g", "c", "b", "p", "g2", "c", "b", "p2");
            Assert.Equal(FoxRunCompatibilityClass.PolicyOnlyChange, policy.Classification);
        }

        [Fact]
        public void BindingAndBreakingChangesAreReportedPerTopic()
        {
            var binding = Analyze("g", "c", "b", "p", "g2", "c", "b2", "p");
            Assert.Equal(FoxRunCompatibilityClass.BindingOnlyChange, binding.Classification);
            Assert.Contains("/state: contract same / binding changed / policy same", binding.Message, StringComparison.Ordinal);

            var breaking = Analyze("g", "c", "b", "p", "g2", "c2", "b", "p", "double");
            Assert.Equal(FoxRunCompatibilityClass.Breaking, breaking.Classification);
        }

        [Fact]
        public void VersionOneWithoutFieldDigestsIsUnknownAndCompatiblePolicyIsExplicit()
        {
            var recorded = Manifest("g", "c", "b", "p", "int32");
            var current = Manifest("g2", "c2", "b2", "p2", "int32", "string");
            var legacy = FoxRunSchemaMcapMetadata.CreateRecord(recorded);
            legacy.SchemaMetadataVersion = 1;
            legacy.Contracts[0].Fields = null;

            var result = FoxRunCompatibilityAnalyzer.Analyze(legacy, current);
            Assert.Equal(FoxRunCompatibilityClass.Unknown, result.Classification);
            Assert.Equal(FoxRunCompatibilityDecision.Block, result.Decide(SchemaIdentityMode.Strict));
            Assert.Equal(FoxRunCompatibilityDecision.Block, result.Decide(SchemaIdentityMode.Compatible));
            Assert.Equal(FoxRunCompatibilityDecision.Warn, result.Decide(SchemaIdentityMode.Warn));
        }

        [Fact]
        public void LegacyRecordingWithTheSameGlobalHashStaysExact()
        {
            var current = Manifest("g", "c", "b", "p", "int32");

            var legacyVersion = FoxRunSchemaMcapMetadata.CreateRecord(current);
            legacyVersion.SchemaMetadataVersion = 1;
            legacyVersion.Contracts[0].Fields = null;
            var versionResult = FoxRunCompatibilityAnalyzer.Analyze(legacyVersion, current);

            var missingDigests = FoxRunSchemaMcapMetadata.CreateRecord(current);
            missingDigests.Contracts[0].Fields = null;
            var digestResult = FoxRunCompatibilityAnalyzer.Analyze(missingDigests, current);

            // The global manifest hash already proves the contract universe is identical; field
            // digests only enable field-level reasoning, so their absence must not block a replay
            // of a recording that matches the current build exactly.
            Assert.Equal(FoxRunCompatibilityClass.Exact, versionResult.Classification);
            Assert.Equal(FoxRunCompatibilityClass.Exact, digestResult.Classification);
            Assert.Equal(FoxRunCompatibilityDecision.Proceed, versionResult.Decide(SchemaIdentityMode.Strict));
            Assert.Equal(FoxRunCompatibilityDecision.Proceed, digestResult.Decide(SchemaIdentityMode.Strict));

            var guard = FoxRunSchemaMcapMetadata.Evaluate(legacyVersion, current, SchemaIdentityMode.Strict);
            Assert.Equal(FoxRunReplaySchemaGuardState.Match, guard.State);
            Assert.False(guard.IsBlocking);
        }

        [Fact]
        public void StrictModeBlocksWhenCurrentSchemaInfoIsMissing()
        {
            var recorded = FoxRunSchemaMcapMetadata.CreateRecord(Manifest("g", "c", "b", "p", "int32"));

            var strict = FoxRunSchemaMcapMetadata.Evaluate(recorded, null, SchemaIdentityMode.Strict);
            var warn = FoxRunSchemaMcapMetadata.Evaluate(recorded, null, SchemaIdentityMode.Warn);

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

            var result = FoxRunCompatibilityAnalyzer.Analyze(
                FoxRunSchemaMcapMetadata.CreateRecord(recorded), current);

            // Two contracts share the topic, so each line has to carry the rest of the identity.
            Assert.Contains("/state [json/Publish]: contract same / binding same / policy same", result.Message, StringComparison.Ordinal);
            Assert.Contains("/state [protobuf/Publish]: contract changed / binding same / policy same", result.Message, StringComparison.Ordinal);

            var added = ManifestWithContracts(
                "newer",
                Contract("c-json", "b-json", "p-json", encoding: "json"),
                Contract("c-proto", "b-proto", "p-proto", encoding: "protobuf"),
                Contract("c-extra", "b-extra", "p-extra", topic: "/extra", encoding: "json"));
            var addedResult = FoxRunCompatibilityAnalyzer.Analyze(
                FoxRunSchemaMcapMetadata.CreateRecord(recorded), added);
            Assert.Contains("/extra: added", addedResult.Message, StringComparison.Ordinal);

            var removedResult = FoxRunCompatibilityAnalyzer.Analyze(
                FoxRunSchemaMcapMetadata.CreateRecord(added), recorded);
            Assert.Contains("/extra: removed", removedResult.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void AddedFieldIsBackwardCompatibleAndRemovedFieldIsForwardCompatible()
        {
            var recorded = Manifest("old", "c", "b", "p", "int32");
            var added = Manifest("new", "c2", "b2", "p2", "int32", "string");
            var addedResult = FoxRunCompatibilityAnalyzer.Analyze(FoxRunSchemaMcapMetadata.CreateRecord(recorded), added);
            Assert.Equal(FoxRunCompatibilityClass.BackwardCompatible, addedResult.Classification);

            var removed = Manifest("newer", "c3", "b3", "p3", "int32");
            var removedResult = FoxRunCompatibilityAnalyzer.Analyze(FoxRunSchemaMcapMetadata.CreateRecord(added), removed);
            Assert.Equal(FoxRunCompatibilityClass.ForwardCompatible, removedResult.Classification);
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

            var result = FoxRunCompatibilityAnalyzer.Analyze(
                FoxRunSchemaMcapMetadata.CreateRecord(recorded),
                current);

            Assert.Equal(FoxRunCompatibilityClass.Breaking, result.Classification);
        }

        [Fact]
        public void JsonFieldAddedBeforeExistingNamesRemainsBackwardCompatible()
        {
            var recorded = ManifestWithContracts(
                "recorded",
                ContractWithFields(
                    "old-contract", "old-binding", "old-policy", "json",
                    new FoxRunSchemaFieldInfo("b", "b", "field", "int32", false, false),
                    new FoxRunSchemaFieldInfo("c", "c", "field", "string", false, false)));
            var current = ManifestWithContracts(
                "current",
                ContractWithFields(
                    "new-contract", "new-binding", "new-policy", "json",
                    new FoxRunSchemaFieldInfo("a", "a", "field", "bool", false, false),
                    new FoxRunSchemaFieldInfo("b", "b", "field", "int32", false, false),
                    new FoxRunSchemaFieldInfo("c", "c", "field", "string", false, false)));

            var result = FoxRunCompatibilityAnalyzer.Analyze(
                FoxRunSchemaMcapMetadata.CreateRecord(recorded),
                current);

            Assert.Equal(FoxRunCompatibilityClass.BackwardCompatible, result.Classification);
        }

        [Fact]
        public void ProtobufFieldDigestWithoutFieldNumbersDoesNotClaimBackwardCompatibility()
        {
            var recorded = ManifestWithContracts(
                "recorded",
                ContractWithFields(
                    "old-contract", "old-binding", "old-policy", "protobuf",
                    new FoxRunSchemaFieldInfo("a", "a", "field", "int32", false, false)));
            var current = ManifestWithContracts(
                "current",
                ContractWithFields(
                    "new-contract", "new-binding", "new-policy", "protobuf",
                    new FoxRunSchemaFieldInfo("a", "a", "field", "int32", false, false),
                    new FoxRunSchemaFieldInfo("b", "b", "field", "string", false, false)));

            var result = FoxRunCompatibilityAnalyzer.Analyze(
                FoxRunSchemaMcapMetadata.CreateRecord(recorded),
                current);

            Assert.Equal(FoxRunCompatibilityClass.Unknown, result.Classification);
            Assert.Contains("protobuf field metadata", result.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void CompatiblePolicyAcceptsOnlyPolicyAndBackwardClasses()
        {
            var policy = Analyze("g", "c", "b", "p", "g2", "c", "b", "p2");
            Assert.Equal(FoxRunCompatibilityDecision.Proceed, policy.Decide(SchemaIdentityMode.Compatible));
            var binding = Analyze("g", "c", "b", "p", "g2", "c", "b2", "p");
            Assert.Equal(FoxRunCompatibilityDecision.Block, binding.Decide(SchemaIdentityMode.Compatible));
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

            var result = FoxRunCompatibilityAnalyzer.Analyze(
                FoxRunSchemaMcapMetadata.CreateRecord(recorded),
                current);

            Assert.Equal(FoxRunCompatibilityClass.Exact, result.Classification);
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

            var result = FoxRunCompatibilityAnalyzer.Analyze(
                FoxRunSchemaMcapMetadata.CreateRecord(recorded),
                current);

            Assert.Equal(FoxRunCompatibilityClass.Breaking, result.Classification);
        }

        [Fact]
        public void BindingComparisonDoesNotCrossMatchDifferentContracts()
        {
            var recorded = ManifestWithContracts(
                "recorded",
                Contract("c-a", "b-a", "p-a", topic: "/a"),
                Contract("c-b", "b-b", "p-b", topic: "/b"));
            var current = ManifestWithContracts(
                "current",
                Contract("c-a", "b-a", "p-a", topic: "/a"),
                Contract("c-b", "b-b", "p-b", topic: "/b"));

            var result = FoxRunCompatibilityAnalyzer.Analyze(
                FoxRunSchemaMcapMetadata.CreateRecord(recorded),
                current);

            Assert.Equal(FoxRunCompatibilityClass.Breaking, result.Classification);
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
            var record = FoxRunSchemaMcapMetadata.CreateRecord(recorded);

            Assert.All(record.Contracts, contract => Assert.False(string.IsNullOrEmpty(contract.Flow)));
            var result = FoxRunCompatibilityAnalyzer.Analyze(record, current);

            Assert.Equal(FoxRunCompatibilityClass.Exact, result.Classification);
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

            var record = FoxRunSchemaMcapMetadata.CreateRecord(manifest);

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
            Assert.True(FoxRunSchemaMcapMetadata.TryCreateJson(manifest, out var json));
            var legacyRecord = JObject.Parse(json);
            legacyRecord["schemaMetadataVersion"] = 2;
            ((JObject)legacyRecord["contracts"][0]).Remove("flow");
            var legacyJson = legacyRecord.ToString();
            Assert.True(FoxRunSchemaMcapMetadata.TryParseJson(legacyJson, out var record, out var error), error);

            var result = FoxRunCompatibilityAnalyzer.Analyze(record, manifest);

            Assert.Equal(FoxRunCompatibilityClass.Exact, result.Classification);
            Assert.Equal("Publish", Assert.Single(result.Findings).Flow);
        }

        [Theory]
        [InlineData(3)]
        [InlineData(4)]
        public void OwnerlessRecordWithTwoDeclaringTypesRequiresMatchingGlobalHash(int recordedVersion)
        {
            var manifest = ManifestWithTwoFoxRunOwners();
            var record = FoxRunSchemaMcapMetadata.CreateRecord(manifest);
            record.SchemaMetadataVersion = recordedVersion;

            var legacy = JObject.FromObject(record);
            foreach (JObject row in legacy["contracts"])
                row.Remove("declaringType");
            var json = legacy.ToString();
            Assert.True(FoxRunSchemaMcapMetadata.TryParseJson(json, out record, out var error), error);
            var guard = FoxRunSchemaMcapMetadata.EvaluateRecordedJson(json, manifest, SchemaIdentityMode.Strict);

            Assert.False(guard.IsBlocking, guard.Message);
            Assert.Equal(FoxRunReplaySchemaGuardState.Match, guard.State);
            Assert.Equal(FoxRunCompatibilityClass.Exact, FoxRunCompatibilityAnalyzer.Analyze(record, manifest).Classification);
            record.GlobalManifestHash = "different";
            Assert.Equal(FoxRunCompatibilityClass.Unknown, FoxRunCompatibilityAnalyzer.Analyze(record, manifest).Classification);
        }

        [Theory]
        [InlineData("changed-policy", "int32", FoxRunCompatibilityClass.PolicyOnlyChange, false)]
        [InlineData("p", "string", FoxRunCompatibilityClass.Breaking, true)]
        public void ReplayComparesSharedTopicContractsByDeclaringType(
            string policy, string fieldType, FoxRunCompatibilityClass expected, bool compatibleBlocks)
        {
            var recorded = ManifestWithTwoFoxRunOwners(reverse: true);
            var current = ManifestWithTwoFoxRunOwners("changed", policy, fieldType);
            Assert.True(FoxRunSchemaMcapMetadata.TryCreateJson(recorded, out var json));
            Assert.True(FoxRunSchemaMcapMetadata.TryParseJson(json, out var record, out var error), error);
            var result = FoxRunCompatibilityAnalyzer.Analyze(record, current);
            Assert.Equal(expected, result.Classification);
            Assert.Equal(new[] { "Demo.First", "Demo.Second" }, result.Findings.Select(finding => finding.DeclaringType));
            Assert.False(result.Findings[0].PolicyChanged);
            Assert.False(result.Findings[0].ContractChanged);
            Assert.Equal(policy != "p", result.Findings[1].PolicyChanged);
            Assert.Equal(fieldType != "int32", result.Findings[1].ContractChanged);
            Assert.Contains("Demo.Second", result.Message);
            Assert.True(FoxRunSchemaMcapMetadata.EvaluateRecordedJson(json, current, SchemaIdentityMode.Strict).IsBlocking);
            Assert.Equal(compatibleBlocks, FoxRunSchemaMcapMetadata.EvaluateRecordedJson(json, current, SchemaIdentityMode.Compatible).IsBlocking);
        }

        [Fact]
        public void EmptyRecordingCanAcceptNewContractsThatShareATopic()
        {
            var record = FoxRunSchemaMcapMetadata.CreateRecord(ManifestWithContracts("empty"));
            var result = FoxRunCompatibilityAnalyzer.Analyze(record, ManifestWithTwoFoxRunOwners());
            Assert.Equal(FoxRunCompatibilityClass.BackwardCompatible, result.Classification);
            Assert.Equal(2, result.Findings.Count);
            Assert.All(result.Findings, item => Assert.Equal(FoxRunCompatibilityPresence.AddedInCurrent, item.Presence));
        }

        [Theory]
        [InlineData(3)]
        [InlineData(4)]
        public void OwnerlessRecordCanStillCompareAnUnambiguousPolicyChange(int version)
        {
            var before = Manifest("old", "c", "b", "p");
            var after = Manifest("new", "c", "b", "changed");
            Assert.True(FoxRunSchemaMcapMetadata.TryCreateJson(before, out var json));
            var legacy = JObject.Parse(json);
            legacy["schemaMetadataVersion"] = version;
            ((JObject)legacy["contracts"][0]).Remove("declaringType");
            Assert.True(FoxRunSchemaMcapMetadata.TryParseJson(legacy.ToString(), out var record, out var error), error);
            Assert.Equal(FoxRunCompatibilityClass.PolicyOnlyChange, FoxRunCompatibilityAnalyzer.Analyze(record, after).Classification);
        }

        [Fact]
        public void OwnerMetadataIsDeterministicAndPartialEvidenceIsUnknown()
        {
            Assert.True(FoxRunSchemaMcapMetadata.TryCreateJson(ManifestWithTwoFoxRunOwners(reverse: true), out var json));
            Assert.True(FoxRunSchemaMcapMetadata.TryCreateJson(ManifestWithTwoFoxRunOwners(), out var forward));
            Assert.Equal(forward, json);
            var partial = JObject.Parse(json);
            var rows = (JArray)partial["contracts"];
            Assert.Equal(new[] { "Demo.First", "Demo.Second" }, rows.Select(row => (string)row["declaringType"]));
            ((JObject)rows[0]).Remove("declaringType");
            Assert.True(FoxRunSchemaMcapMetadata.TryParseJson(partial.ToString(), out var incomplete, out var error), error);
            var current = ManifestWithTwoFoxRunOwners("changed", "changed-policy");
            Assert.Equal(FoxRunCompatibilityClass.Unknown, FoxRunCompatibilityAnalyzer.Analyze(incomplete, current).Classification);
        }

        private static FoxRunSchemaManifestInfo ManifestWithTwoFoxRunOwners(
            string global = "same", string secondPolicy = "p", string secondFieldType = "int32", bool reverse = false)
        {
            FoxRunSchemaTypeInfo TypeWithSharedTopic(string owner, string bindingHash, string policy, string fieldType) =>
                new FoxRunSchemaTypeInfo(owner, new[]
                {
                    new FoxRunSchemaContractInfo(owner, "/state", "Demo.Payload", "json", "c-" + fieldType, bindingHash,
                        policy, "Publish", 1f, 0f, new[] { new FoxRunSchemaFieldInfo("x", "x", "field", fieldType, false, false) },
                        flow: "Publish")
                });
            var types = new[]
            {
                TypeWithSharedTopic("Demo.First", "b1", "p", "int32"),
                TypeWithSharedTopic("Demo.Second", "b2", secondPolicy, secondFieldType)
            };
            if (reverse)
                Array.Reverse(types);
            return new FoxRunSchemaManifestInfo(4, "unit", "unit", 1, global, "manifest", types);
        }

        [Theory]
        [InlineData(false, false, SchemaIdentityMode.Strict, FoxRunReplaySchemaGuardState.MissingRecorded, false)]
        [InlineData(false, false, SchemaIdentityMode.Warn, FoxRunReplaySchemaGuardState.MissingRecorded, false)]
        [InlineData(true, false, SchemaIdentityMode.Strict, FoxRunReplaySchemaGuardState.MalformedRecorded, true)]
        [InlineData(true, false, SchemaIdentityMode.Warn, FoxRunReplaySchemaGuardState.MalformedRecorded, false)]
        [InlineData(true, true, SchemaIdentityMode.Strict, FoxRunReplaySchemaGuardState.Match, false)]
        [InlineData(true, true, SchemaIdentityMode.Warn, FoxRunReplaySchemaGuardState.Match, false)]
        [InlineData(true, true, SchemaIdentityMode.Strict, FoxRunReplaySchemaGuardState.Mismatch, true, true)]
        [InlineData(true, true, SchemaIdentityMode.Compatible, FoxRunReplaySchemaGuardState.Mismatch, false, true)]
        public void LoadedMcapReportsMissingMalformedAndMatchingFoxRunMetadata(
            bool includeMetadata, bool valid, SchemaIdentityMode mode, FoxRunReplaySchemaGuardState expected, bool blocked, bool changePolicy = false)
        {
            var path = Path.GetTempFileName();
            var current = ManifestWithTwoFoxRunOwners();
            FoxRunSchemaInfoRegistry.ClearForTests();
            try
            {
                FoxRunSchemaInfoRegistry.RegisterGenerated(changePolicy ? ManifestWithTwoFoxRunOwners("new", "changed-policy") : current);
                using (var file = File.Create(path))
                using (var recorder = new McapRecorder(file))
                {
                    if (includeMetadata)
                    {
                        Assert.True(FoxRunSchemaMcapMetadata.TryCreateJson(current, out var json));
                        recorder.WriteMetadata(FoxRunSchemaMcapMetadata.MetadataName, valid ? json : "{");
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
                FoxRunSchemaInfoRegistry.ClearForTests();
                File.Delete(path);
            }
        }

        [Fact]
        public void MovingAFieldIntoANestedObjectBreaksV4ButRetainsV3Comparison()
        {
            var leaf = new FoxRunTypeShapeInfo(FoxRunTypeShapeInfoKind.Canonical, "System.Single", "float32",
                false, FoxRunCollectionInfoKind.None, null, null, null, true, true);
            var b = new FoxRunTypeFieldInfo("b", "b", leaf);
            var c = new FoxRunTypeFieldInfo("c", "c", leaf);
            FoxRunTypeShapeInfo ObjectShape(string type, params FoxRunTypeFieldInfo[] fields) =>
                new FoxRunTypeShapeInfo(FoxRunTypeShapeInfoKind.Object, type, "", false,
                    FoxRunCollectionInfoKind.None, null, fields, null);
            FoxRunSchemaFieldInfo Payload(FoxRunTypeShapeInfo shape) =>
                new FoxRunSchemaFieldInfo("x", "x", "field", "Demo.X", false, false, aggregate: true, typeShape: shape);

            var before = Payload(ObjectShape("Demo.X", new FoxRunTypeFieldInfo("a", "a", ObjectShape("Demo.A", c)), b));
            var after = Payload(ObjectShape("Demo.X", new FoxRunTypeFieldInfo("a", "a", ObjectShape("Demo.A", c, b))));
            var extra = new FoxRunSchemaFieldInfo("extra", "extra", "field", "int32", false, false);
            var recorded = ManifestWithContracts("old", ContractWithFields("c1", "b1", "p1", "json", before));
            var changed = ManifestWithContracts("new", ContractWithFields("c2", "b2", "p2", "json", after, extra));
            var additive = ManifestWithContracts("new", ContractWithFields("c2", "b2", "p2", "json", before, extra));
            var record = FoxRunSchemaMcapMetadata.CreateRecord(recorded);

            Assert.Equal(FoxRunCompatibilityClass.Breaking, FoxRunCompatibilityAnalyzer.Analyze(record, changed).Classification);
            Assert.True(FoxRunSchemaMcapMetadata.Evaluate(record, changed, SchemaIdentityMode.Compatible).IsBlocking);
            Assert.Equal(FoxRunCompatibilityClass.BackwardCompatible, FoxRunCompatibilityAnalyzer.Analyze(record, additive).Classification);
            Assert.Equal(4, record.SchemaMetadataVersion);

            record.SchemaMetadataVersion = 3;
            record.Contracts[0].Fields[0].TypeShapeDigest = "78890932879360c257fae3c1d63cb6f87fdb021c9e24d56fc8aae89f350605c2";
            Assert.Equal(FoxRunCompatibilityClass.Exact, FoxRunCompatibilityAnalyzer.Analyze(record, recorded).Classification);
            Assert.Equal(FoxRunCompatibilityClass.BackwardCompatible, FoxRunCompatibilityAnalyzer.Analyze(record, additive).Classification);
            Assert.Equal(FoxRunCompatibilityClass.BackwardCompatible, FoxRunCompatibilityAnalyzer.Analyze(record, changed).Classification);
        }

        [Fact]
        public void DuplicateFullContractIdentityRemainsUnknown()
        {
            var recorded = ManifestWithContracts(
                "recorded",
                Contract("c-a", "b-a", "p-a"),
                Contract("c-b", "b-b", "p-b"));
            var current = Manifest("current", "c-a", "b-a", "p-a");

            var result = FoxRunCompatibilityAnalyzer.Analyze(
                FoxRunSchemaMcapMetadata.CreateRecord(recorded),
                current);

            Assert.Equal(FoxRunCompatibilityClass.Unknown, result.Classification);
            Assert.Contains("duplicate contract identities", result.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void WritersEmitVersionFourAndReadersAcceptLegacyVersionOne()
        {
            var current = Manifest("g", "c", "b", "p", "int32");
            Assert.True(FoxRunSchemaMcapMetadata.TryCreateJson(current, out var json));
            Assert.Contains("\"schemaMetadataVersion\":4", json, StringComparison.Ordinal);
            Assert.Contains("\"fields\":[", json, StringComparison.Ordinal);

            var legacy = json.Replace("\"schemaMetadataVersion\":4", "\"schemaMetadataVersion\":1", StringComparison.Ordinal)
                .Replace(",\"fields\":[{\"name\":\"field0\",\"canonicalType\":\"int32\",\"ordinal\":0,\"encoding\":\"json\",\"nullable\":false,\"array\":false,\"aggregate\":false,\"protobufFieldNumber\":0,\"typeShapeDigest\":\"\"}]", string.Empty, StringComparison.Ordinal);
            Assert.DoesNotContain("\"fields\"", legacy, StringComparison.Ordinal);
            Assert.True(FoxRunSchemaMcapMetadata.TryParseJson(legacy, out var record, out var error), error);
            Assert.Equal(1, record.SchemaMetadataVersion);
        }

    }
}
