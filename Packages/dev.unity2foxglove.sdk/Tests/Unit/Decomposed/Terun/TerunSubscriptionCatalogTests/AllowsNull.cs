// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Locks the safe, directional subscription-contract catalog for the Terun Publish panel.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Google.Protobuf.Reflection;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.Terun
{
    public sealed partial class TerunSubscriptionCatalogTests
    {
        private static bool AllowsNull(JToken schema)
        {
            var anyOf = schema?["anyOf"] as JArray;
            return schema?["oneOf"] == null
                   && anyOf != null
                   && anyOf.Count(option => !string.Equals(
                       option?["type"]?.Value<string>(),
                       "null",
                       StringComparison.Ordinal)) == 1
                   && anyOf.Any(option =>
                       string.Equals(
                           option?["type"]?.Value<string>(),
                           "null",
                           StringComparison.Ordinal));
        }

        [Fact]
        public void PublishPanelValidatesTheMaintainedCatalogFieldNames()
        {
            var panel = TestSources.Text(
                "Tools/foxglove-extensions/terun-publish-panel/src/index.ts");

            // Positive catalog field checks are enforced via the shared AST/TS contract helper.
            UnitSourceCompositionAndBoundaryContractsTests.EnforceTerunPublishPanelCatalogFieldTypes();
            Assert.DoesNotContain("contract.flowMode", panel, StringComparison.Ordinal);
            Assert.DoesNotContain("contract.rateHz", panel, StringComparison.Ordinal);
        }

        [Fact]
        public void CatalogExcludesRos2CdrAndUnknownVariantsInsteadOfRelabelingThemAsJson()
        {
            var response = TerunSubscriptionCatalog.BuildResponse(
                CreateUnsupportedEncodingManifest(),
                subscriptionsEnabled: true,
                TerunEncoding.Protobuf,
                TerunEncoding.Protobuf,
                subscriptionRateLimitHz: 30,
                requestedTopic: null,
                includeDescriptor: false);

            var contracts = ((JArray)response["contracts"]).Cast<JObject>().ToArray();
            Assert.Equal(2, contracts.Length);
            Assert.Collection(
                contracts,
                contract =>
                {
                    Assert.Equal("/phase179/json", contract.Value<string>("topic"));
                    Assert.Equal("json", contract.Value<string>("encoding"));
                },
                contract =>
                {
                    Assert.Equal("/phase179/protobuf", contract.Value<string>("topic"));
                    Assert.Equal("protobuf", contract.Value<string>("encoding"));
                });
            Assert.DoesNotContain(contracts, contract =>
                contract.Value<string>("topic") is "/phase179/ros2" or "/phase179/cdr" or "/phase179/unknown");
            Assert.Null(response["token"]);
            Assert.Null(response["clientId"]);
            Assert.Null(response["queueState"]);
            Assert.Null(response["maxPayloadBytes"]);
        }

        [Fact]
        [Trait("Phase", "185-A")]
        public void InspectorSummariesExcludeRos2CdrAndUnknownVariantsWithoutThrowing()
        {
            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                TerunSchemaInfoRegistry.RegisterGenerated(
                    CreateUnsupportedEncodingManifest());

                var summaries = TerunSchemaInfoRegistry.GetTopicSummaries(
                    TerunEncoding.Protobuf,
                    TerunEncoding.Protobuf);

                Assert.Equal(2, summaries.Count);
                Assert.Equal(
                    new[] { "/phase179/json", "/phase179/protobuf" },
                    summaries.Select(summary => summary.Topic).ToArray());
            }
            finally
            {
                TerunSchemaInfoRegistry.ClearForTests();
            }
        }









        [Fact]
        public void ManagerCatalogReadsOneFrozenSnapshotWithEffectiveProviderGating()
        {
            var source = TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.TerunSubscriptionCatalog.cs");
            var handler = TestSources.ExtractMethod(
                source,
                "private JToken HandleTerunSubscriptionCatalogRequest(JToken request)");

            // Positive subscriptionPolicy snapshot checks are enforced via the shared AST contract helper.
            UnitSourceCompositionAndBoundaryContractsTests.EnforceTerunManagerSubscriptionCatalogSnapshot();
            Assert.DoesNotContain(
                "subscriptionPolicy.DefaultSubscribeRateHz",
                handler,
                StringComparison.Ordinal);
            Assert.DoesNotContain("subscriptionPolicy.DefaultSource", handler, StringComparison.Ordinal);
            Assert.DoesNotContain("_defaultTerunSubscriptionSource", handler, StringComparison.Ordinal);
        }

        private static TerunSchemaManifestInfo CreateManifest(bool isStream = false)
        {
            var fields = new[]
            {
                new TerunSchemaFieldInfo("requested", "_requested", "field", "float32", false, false, false, 1)
            };
            var contracts = new[]
            {
                new TerunSchemaContractInfo("Demo.Output", "/phase176/output", string.Empty, "json", "json-output", "json-output", "policy", "FixedRate", 10f, 0f, fields, flow: "Publish"),
                new TerunSchemaContractInfo("Demo.Input", "/phase176/input", "json-input", "json", "json-input", "json-input", "policy", "FixedRate", 10f, 0f, fields, flow: "Subscribe"),
                new TerunSchemaContractInfo("Demo.Input", "/phase176/input", "protobuf-input", "protobuf", "protobuf-input", "protobuf-input", "policy", "FixedRate", 10f, 0f, fields, flow: "Subscribe", protobufDescriptorSet: new byte[] { 4, 5, 6 })
            };
            return new TerunSchemaManifestInfo(
                TerunManifestWriter.CurrentManifestVersion,
                "Unity2Foxglove",
                "Terun",
                1,
                "global",
                "terun",
                new[] { new TerunSchemaTypeInfo("Demo.Contracts", contracts) },
                subscriptionManifestHash: "subscriptions",
                subscriptionBindings: new[]
                {
                    WebSocketBinding("Demo.Input", "_requested", "/phase176/input", isStream)
                });
        }

        private static TerunManifestMember DirectionalMessagePackMember(
            string memberName,
            TerunFlow flow,
            int encoding = (int)TerunEncoding.MessagePack)
            => new(
                "Demo",
                "Asymmetric",
                memberName,
                "field",
                "System.Int32",
                true,
                false,
                string.Empty,
                "/phase185/asymmetric",
                10f,
                "Demo.Asymmetric",
                (int)TerunPolicy.FixedRate,
                0f,
                isAggregateMember: true,
                jsonFieldName: memberName.TrimStart('_'),
                flow: (int)flow,
                encoding: encoding,
                typeShape: TerunTypeShape.Canonical("int32"));

        private static string ContractIdentity(TerunManifestContract contract)
            => contract.Flow + "|" + contract.BindingHash + "|" + contract.ContractHash + "|"
               + string.Join(",", contract.Fields.Select(field => field.MemberName));

        private static TerunSchemaManifestInfo ToRuntimeManifest(
            TerunCanonicalManifest manifest)
        {
            var types = manifest.Sections.Terun.Types
                .Select(type => new TerunSchemaTypeInfo(
                    type.DeclaringType,
                    type.Contracts.Select(contract => new TerunSchemaContractInfo(
                        contract.DeclaringType,
                        contract.Topic,
                        contract.SchemaName,
                        contract.Encoding,
                        contract.ContractHash,
                        contract.BindingHash,
                        contract.PolicyHash,
                        contract.Policy.Mode,
                        contract.Policy.Hz,
                        contract.Policy.Tolerance,
                        contract.Fields.Select(field => new TerunSchemaFieldInfo(
                            field.JsonName,
                            field.MemberName,
                            field.MemberKind,
                            field.Type,
                            field.Nullable,
                            field.Array,
                            field.Aggregate,
                            field.ProtobufMetadata?.FieldNumber ?? 0))
                            .ToArray(),
                        contract.Flow,
                        protobufDescriptorSet: string.Equals(
                            contract.Encoding,
                            "protobuf",
                            StringComparison.Ordinal)
                            ? BuildRuntimeProtobufDescriptor(contract)
                            : null,
                        logicalSchemaName: contract.LogicalSchemaName,
                        publishAvailable: contract.PublishAvailable,
                        subscribeAvailable: contract.SubscribeAvailable,
                        publishUnavailableDiagnosticId: contract.PublishUnavailableDiagnosticId,
                        publishUnavailableReason: contract.PublishUnavailableReason,
                        subscribeUnavailableDiagnosticId: contract.SubscribeUnavailableDiagnosticId,
                        subscribeUnavailableReason: contract.SubscribeUnavailableReason))
                        .ToArray()))
                .ToArray();
            var bindings = manifest.Sections.Subscriptions.Bindings
                .Select(binding => new TerunSchemaSubscriptionBindingInfo(
                    binding.DeclaringType,
                    binding.MemberName,
                    binding.Topic,
                    binding.Flow,
                    binding.PublishTransportIds,
                    binding.SubscribeTransportId,
                    binding.Reliability,
                    binding.Durability,
                    binding.History,
                    binding.Depth,
                    binding.SupportsWebSocket,
                    isStream: binding.IsStream))
                .ToArray();

            return new TerunSchemaManifestInfo(
                manifest.ManifestVersion,
                manifest.Package,
                manifest.Generator.Name,
                manifest.Generator.MajorVersion,
                manifest.GlobalManifestHash,
                manifest.Sections.Terun.ManifestHash,
                types,
                manifest.Sections.Subscriptions.ManifestHash,
                bindings);
        }

        private static byte[] BuildRuntimeProtobufDescriptor(
            TerunManifestContract contract)
            => TerunProtobufContractBuilder.Build(
                    new TerunProtobufContractInput(
                        contract.DeclaringType,
                        contract.Topic,
                        contract.SchemaName,
                        contract.Fields.Select(field => new TerunProtobufFieldInput(
                                field.JsonName,
                                field.MemberName,
                                field.Type,
                                field.Array,
                                field.ProtobufMetadata?.FieldNumber ?? 0,
                                field.TypeShape,
                                field.ProtobufMetadata))
                            .ToArray()))
                .FileDescriptorSet;

        private static TerunSchemaManifestInfo CreatePublishSchemaCollisionManifest(
            string encoding,
            bool identical)
        {
            var schemaName = PublishCollisionSchemaName(encoding);
            var shared = new TerunSchemaFieldInfo(
                "shared",
                "_shared",
                "field",
                "int32",
                false,
                false,
                aggregate: true,
                protobufFieldNumber: 1);
            var second = identical
                ? new TerunSchemaFieldInfo(
                    "shared",
                    "_shared",
                    "field",
                    "int32",
                    false,
                    false,
                    aggregate: true,
                    protobufFieldNumber: 1)
                : new TerunSchemaFieldInfo(
                    "outputOnly",
                    "_outputOnly",
                    "field",
                    "int32",
                    false,
                    false,
                    aggregate: true,
                    protobufFieldNumber: 2);
            var firstFields = new[] { shared };
            var secondFields = new[] { second };
            var first = PublishCollisionContract(
                encoding,
                schemaName,
                "Publish",
                "first",
                firstFields);
            var duplicate = PublishCollisionContract(
                encoding,
                schemaName,
                "PublishAndSubscribe",
                "second",
                secondFields);
            return new TerunSchemaManifestInfo(
                TerunManifestWriter.CurrentManifestVersion,
                "Unity2Foxglove",
                "Terun",
                1,
                "collision-global",
                "collision-terun",
                new[]
                {
                    new TerunSchemaTypeInfo(
                        "Demo.PublishCollision",
                        new[] { first, duplicate })
                });
        }

    }
}
