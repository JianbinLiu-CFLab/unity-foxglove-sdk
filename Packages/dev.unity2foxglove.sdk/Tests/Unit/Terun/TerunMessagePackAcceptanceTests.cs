// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Behavioral tests for Component MessagePack contract projection and Terun MessagePack catalog/encoding/diagnostic surface.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Components.Publishing.MessagePack;
using Unity.FoxgloveSDK.Components.Publishing.Session;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Schemas.MsgPack;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    /// <summary>Covers Component MessagePack contract catalog fail-closed/active projections, encoding stability, and schemaless MessagePack catalog projection with mixed MCAP round-trip.</summary>
    [Trait("Domain", "Terun")]
    public sealed class TerunMessagePackAcceptanceTests
    {
        /// <summary>Component MessagePack contract catalog fails closed before capture, projects active msgpack/schemaless metadata, and preserves deterministic codec bytes.</summary>
        [Fact]
        public void ComponentMessagePackCatalogProjectsFailClosedAndActiveContracts()
        {
            var idle = ComponentPublisherContractCatalog.BuildResponse(null);
            Assert.False(idle["sessionReady"].Value<bool>());
            Assert.Equal("session_not_ready", idle["results"][0]["code"].Value<string>());

            var codec = new ComponentMessagePackGeneratedEntry(
                typeof(TerunMessagePackAcceptanceTests),
                "unity2foxglove.component.Acceptance",
                "acceptance-shape-v1",
                true,
                true,
                string.Empty,
                _ => new byte[] { 0x81, 0xA1, 0x76, 0x01 });
            var snapshot = new ComponentPublisherSessionBuilder().Build(7, new[]
            {
                new ComponentPublisherContractDraft(
                    new object(),
                    "acceptance",
                    typeof(TerunMessagePackAcceptanceTests),
                    "scalar",
                    "/test/component/scalar",
                    "unity2foxglove.component.Acceptance",
                    PublisherEffectiveEncoding.MsgPack,
                    PublisherEffectiveEncoding.MsgPack,
                    codec)
            });
            var active = ComponentPublisherContractCatalog.BuildResponse(snapshot, includeTypeShape: true);
            var row = active["results"][0];
            Assert.Equal("msgpack", row["effectiveEncoding"].Value<string>());
            Assert.Equal("schemaless", row["wireSchema"].Value<string>());
            Assert.True(row["available"].Value<bool>());
            Assert.Equal("acceptance-shape-v1", row["shapeIdentity"].Value<string>());
            Assert.Equal(new byte[] { 0x81, 0xA1, 0x76, 0x01 }, codec.Serialize(null));
        }

        /// <summary>TerunEncoding enum values remain stable and MessagePack subscription catalog omits wire schema while preserving logical schema and mixed MCAP reader round-trips.</summary>
        [Fact]
        public void MessagePackEncodingCatalogAndMixedMcapRoundTripHold()
        {
            Assert.Equal(1, (int)TerunEncoding.Protobuf);
            Assert.Equal(2, (int)TerunEncoding.JSON);
            Assert.Equal(3, (int)TerunEncoding.MessagePack);

            const string topic = "/test/messagepack/full-duplex";
            const string logicalSchema = "Demo.CatalogInput";
            var contract = new TerunSchemaContractInfo(
                "Demo.CatalogComponent",
                topic,
                schemaName: string.Empty,
                encoding: "msgpack",
                contractHash: "contract",
                bindingHash: "binding",
                policyHash: "policy",
                mode: "FixedRate",
                hz: 10f,
                tolerance: 0f,
                fields: new[] { new TerunSchemaFieldInfo("value", "_value", "field", "int32", nullable: false, array: false) },
                flow: "Subscribe",
                protobufDescriptorSet: null,
                logicalSchemaName: logicalSchema,
                subscribeTransportId: FoxgloveWebSocketTransport.Id);
            var manifest = new TerunSchemaManifestInfo(
                5, "Unity2Foxglove", "Terun", 5, "global", "terun",
                new[] { new TerunSchemaTypeInfo("Demo.CatalogComponent", new[] { contract }) },
                subscriptionManifestHash: "subscriptions",
                subscriptionBindings: new[]
                {
                    new TerunSchemaSubscriptionBindingInfo("Demo.CatalogComponent", "_value", topic, "Subscribe", null, FoxgloveWebSocketTransport.Id, "inherit", "inherit", "inherit", 0, supportsWebSocket: true)
                });
            var projected = (JArray)TerunSubscriptionCatalog.BuildResponse(manifest, true, TerunEncoding.Protobuf, TerunEncoding.MessagePack, subscriptionRateLimitHz: 60, requestedTopic: topic, includeDescriptor: true)["contracts"];
            Assert.Single(projected);
            Assert.Equal("msgpack", projected[0].Value<string>("encoding"));
            Assert.Equal(string.Empty, projected[0].Value<string>("schemaName"));
            Assert.Equal(string.Empty, projected[0].Value<string>("wireSchemaName"));
            Assert.Equal(logicalSchema, projected[0].Value<string>("logicalSchemaName"));

            var remoteA = new byte[] { 0x82, 0xa1, 0x61, 0x01, 0xa1, 0x76, 0x29 };
            var localB = new byte[] { 0x82, 0xa1, 0x61, 0x02, 0xa1, 0x76, 0x52 };
            var mcapPath = Path.Combine(Path.GetTempPath(), "u2f-w4c3b-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                using (var fs = new FileStream(mcapPath, FileMode.Create, FileAccess.ReadWrite, FileShare.Read))
                using (var recorder = new McapRecorder(fs))
                {
                    recorder.AddChannel(1, topic, "msgpack", string.Empty, string.Empty, string.Empty);
                    recorder.WriteMessage(1, 1_000, localB);
                    recorder.WriteClientMessage(185, 186, 900, remoteA, topic, "msgpack", string.Empty, string.Empty, string.Empty);
                    recorder.AddChannel(2, "/test/unrelated/json", "json", "test.Unrelated", "jsonschema", "{\"type\":\"object\"}");
                    recorder.WriteMessage(2, 1_100, new byte[] { (byte)'{', (byte)'}' });
                    recorder.Close();
                }

                using (var fs = new FileStream(mcapPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var reader = new McapReader(fs))
                {
                    var summary = reader.ReadSummary();
                    var messages = reader.ReadSequentialMessages(summary.DataSectionEndOffset, sequentialLimits: new McapSequentialReadLimits { MaxMessages = 100, MaxPayloadBytes = 1024 * 1024 });
                    var outputChannel = summary.Channels.Single(c => c.Topic == topic && c.Metadata.TryGetValue("unity2foxglove.direction", out var dir) && dir == "output");
                    Assert.Equal(0, outputChannel.SchemaId);
                    Assert.Equal("msgpack", outputChannel.MessageEncoding);
                    Assert.Contains(messages, m => m.ChannelId == outputChannel.Id && m.Data.SequenceEqual(localB));
                    Assert.DoesNotContain(messages, m => m.ChannelId == outputChannel.Id && m.Data.SequenceEqual(remoteA));
                    Assert.Contains(summary.Schemas, s => s.Name == "test.Unrelated");
                }
            }
            finally
            {
                try { if (File.Exists(mcapPath)) File.Delete(mcapPath); } catch { }
            }
        }
    }
}
