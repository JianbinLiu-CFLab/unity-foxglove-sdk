// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Behavioral tests for Terun trigger emission, identifier escaping, protobuf/binary encoding, LaserScan angle validation, and MsgPack channel policy.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Foxglove.Schemas;
using Newtonsoft.Json;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Schemas.MsgPack;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    /// <summary>Covers Terun trigger scheduling/emission, identifier escaping, protobuf schema setup, null MessageData framing, LaserScan angle checks, and MsgPack raw channel encoding.</summary>
    [Trait("Domain", "Terun")]
    public sealed class TerunTriggerAndEncodingTests
    {
        /// <summary>Trigger policy enum stays stable and skips scheduled ticks while emitting per-member trigger routing without reflection.</summary>
        [Fact]
        public void TriggerPolicyAndEmitterRouteExplicitTriggerTopicsOnly()
        {
            Assert.Equal(4, (int)TerunPolicy.Trigger);
            Assert.False(TerunUpdatePolicy.ShouldPublish(TerunPolicy.Trigger, 10, false, true, 0, 0));
            Assert.True(TerunUpdatePolicy.ShouldPublish(TerunPolicy.FixedRate, 10, true, false, 8, 0));
            Assert.False(TerunUpdatePolicy.ShouldPublish(TerunPolicy.Change, 10, true, false, 8, 0));
            Assert.True(TerunUpdatePolicy.ShouldPublish(TerunPolicy.Change, 15, true, false, 10, 5));

            var single = FoxgloveSourceEmitter.EmitClass("", "TriggerSource", new[]
            {
                new FoxgloveSourceEmitter.TopicMember("_state", "System.String", "/events/state", 10f, "", (int)TerunPolicy.Trigger, 0f)
            });
            Assert.Contains("public bool Terun_Publish_state()", single, StringComparison.Ordinal);
            Assert.Contains("public bool Terun_PublishAll()", single, StringComparison.Ordinal);
            Assert.Contains("FoxgloveLogHub.Trigger(this, 0)", single, StringComparison.Ordinal);
            Assert.DoesNotContain("System.Reflection", single, StringComparison.Ordinal);
            Assert.DoesNotContain("GetCustomAttributes", single, StringComparison.Ordinal);

            var timerOnly = FoxgloveSourceEmitter.EmitClass("", "TimerOnlySource", new[]
            {
                new FoxgloveSourceEmitter.TopicMember("_value", "System.Int32", "/debug/value", 10f, "", (int)TerunPolicy.Change, 0f)
            });
            Assert.DoesNotContain("Terun_Publish_value", timerOnly, StringComparison.Ordinal);
            Assert.DoesNotContain("Terun_PublishAll", timerOnly, StringComparison.Ordinal);
            Assert.DoesNotContain("FoxgloveLogHub.Trigger", timerOnly, StringComparison.Ordinal);

            var multi = FoxgloveSourceEmitter.EmitClass("", "MultiTriggerSource", new[]
            {
                new FoxgloveSourceEmitter.TopicMember("_event", "System.Int32", "/events/a", 10f, "", (int)TerunPolicy.Trigger, 0f),
                new FoxgloveSourceEmitter.TopicMember("_event", "System.Int32", "/events/b", 10f, "", (int)TerunPolicy.Trigger, 0f),
                new FoxgloveSourceEmitter.TopicMember("_event", "System.Int32", "/debug/timer", 10f, "", (int)TerunPolicy.FixedRate, 0f)
            });
            var start = multi.IndexOf("Terun_Publish_event", StringComparison.Ordinal);
            Assert.True(start >= 0);
            var end = multi.IndexOf("Terun_PublishAll", start, StringComparison.Ordinal);
            var body = end > start ? multi.Substring(start, end - start) : multi.Substring(start);
            Assert.Contains("FoxgloveLogHub.Trigger(this, 1)", body, StringComparison.Ordinal);
            Assert.Contains("FoxgloveLogHub.Trigger(this, 2)", body, StringComparison.Ordinal);
            Assert.DoesNotContain("FoxgloveLogHub.Trigger(this, 0)", body, StringComparison.Ordinal);

            var mixed = FoxgloveSourceEmitter.EmitClass("", "MixedTriggerSource", new[]
            {
                new FoxgloveSourceEmitter.TopicMember("_event", "System.String", "/events/mixed", 10f, "", (int)TerunPolicy.Trigger, 0f),
                new FoxgloveSourceEmitter.TopicMember("_counter", "System.Int32", "/events/mixed", 10f, "", (int)TerunPolicy.Change, 0f)
            });
            Assert.Contains("TerunPolicy.Trigger", mixed, StringComparison.Ordinal);
            Assert.Contains("case 0: return false;", mixed, StringComparison.Ordinal);
            Assert.Contains("public bool Terun_Publish_event()", mixed, StringComparison.Ordinal);
            Assert.DoesNotContain("Terun_Publish_counter()", mixed, StringComparison.Ordinal);
        }

        /// <summary>Generated source names preserve namespace identity and escape numeric or keyword identifiers using captured samples.</summary>
        [Fact]
        public void SourceEmitterPreservesNamespaceNamesAndEscapesIdentifiers()
        {
            Assert.Equal("Telemetry_Terun.g.cs", FoxgloveSourceEmitter.GeneratedSourceName("", "Telemetry"));
            Assert.Equal("Robotics_Sim_Telemetry_Terun.g.cs", FoxgloveSourceEmitter.GeneratedSourceName("Robotics.Sim", "Telemetry"));

            var source = FoxgloveSourceEmitter.EmitClass(
                "Generated.Tests",
                "KeywordSource",
                new List<FoxgloveSourceEmitter.TopicMember>
                {
                    new FoxgloveSourceEmitter.TopicMember("_1", "System.Int32", "/escaped/mixed", 10f, ""),
                    new FoxgloveSourceEmitter.TopicMember("class", "System.Int32", "/escaped/mixed", 10f, ""),
                    new FoxgloveSourceEmitter.TopicMember("_velocity", "UnityEngine.Vector3", "/escaped/mixed", 10f, "", TerunGenerationDescriptorConstants.InheritEncoding, typeShape: TerunReflectionTypeShapeBuilder.Build(typeof(UnityEngine.Vector3)))
                });
            Assert.Contains("new Dictionary<string, object>", source, StringComparison.Ordinal);
            Assert.Contains("__terunCapture_0_0 = this._1;", source, StringComparison.Ordinal);
            Assert.Contains("[\"1\"] = __terunCapture_0_0", source, StringComparison.Ordinal);
            Assert.Contains("__terunCapture_0_1 = this.@class;", source, StringComparison.Ordinal);
            Assert.Contains("[\"class\"] = __terunCapture_0_1", source, StringComparison.Ordinal);
            Assert.Contains("__terunCapture_0_2 = this._velocity;", source, StringComparison.Ordinal);
            Assert.Contains("[\"velocity\"] = new Dictionary<string, object> { [\"x\"] = __terunCapture_0_2.x", source, StringComparison.Ordinal);
            Assert.DoesNotContain("new { 1 =", source, StringComparison.Ordinal);
            Assert.DoesNotContain("class = this.class", source, StringComparison.Ordinal);
        }

        /// <summary>FoxgloveSourceEmitter escapes quotes and backslashes in generated topic and schema string literals.</summary>
        [Fact]
        public void SourceEmitterEscapesQuotesAndBackslashesInTopicAndSchemaLiterals()
        {
            var emitted = FoxgloveSourceEmitter.EmitClass("", "EscapedSource", new[]
            {
                new FoxgloveSourceEmitter.TopicMember("Value", "string", "/debug/quote\"topic", 10f, "schema\"name"),
                new FoxgloveSourceEmitter.TopicMember("Other", "string", "/debug/back\\slash", 10f, "")
            });

            Assert.Contains("/debug/quote\\\"topic", emitted, StringComparison.Ordinal);
            Assert.Contains("schema\\\"name", emitted, StringComparison.Ordinal);
            Assert.Contains("/debug/back\\\\slash", emitted, StringComparison.Ordinal);
        }

        /// <summary>FoxgloveSourceEmitter preserves its public API surface and emits expected topic count and JSON dispatch.</summary>
        [Fact]
        public void SourceEmitterPreservesPublicEntryPointsAndBasicOutput()
        {
            var members = new[]
            {
                new FoxgloveSourceEmitter.TopicMember("_val", "System.Single", "/test", 10f, "")
            };
            var output = FoxgloveSourceEmitter.EmitClass("Test", "NoInline", members);
            Assert.Contains("FoxgloveLog_TopicCount => 1", output, StringComparison.Ordinal);
            Assert.Contains("mgr.PublishJson", output, StringComparison.Ordinal);

            Assert.NotNull(typeof(FoxgloveSourceEmitter).GetMethod("ChangeExpr"));
            Assert.NotNull(typeof(FoxgloveSourceEmitter).GetMethod("ValueExpr"));
            Assert.NotNull(typeof(FoxgloveSourceEmitter).GetMethod("EmitClass", new[] { typeof(TerunGenerationType) }));
        }

        /// <summary>Repeated protobuf registration keeps independent registries populated, null MessageData encodes empty frames, and LaserScan rejects non-finite angles.</summary>
        [Fact]
        public void ProtobufRegistrationNullMessageDataAndLaserScanAngleGuardsHold()
        {
            var first = new DefaultSchemaRegistry();
            var second = new DefaultSchemaRegistry();
            ProtobufSchemasSetup.RegisterSchemas(first);
            ProtobufSchemasSetup.RegisterSchemas(first);
            ProtobufSchemasSetup.RegisterSchemas(second);
            Assert.True(first.TryGetSchema(FoxgloveSchemaDefinitions.CompressedImageSchemaName, "protobuf", out var firstEntry));
            Assert.NotEmpty(firstEntry.RawContent);
            Assert.True(second.TryGetSchema(FoxgloveSchemaDefinitions.CompressedImageSchemaName, "protobuf", out var secondEntry));
            Assert.NotEmpty(secondEntry.RawContent);

            var frame = BinaryEncoding.EncodeServerMessageData(7, 123UL, null);
            Assert.Equal(13, frame.Length);
            Assert.True(BinaryEncoding.TryDecodeServerMessageData(frame, out var subId, out var logTime, out var payload));
            Assert.Equal(7U, subId);
            Assert.Equal(123UL, logTime);
            Assert.Empty(payload);

            Assert.Throws<ArgumentOutOfRangeException>(() => LaserScanMessageBuilder.CreateJson(1UL, "laser", double.NaN, 0.5, new[] { 1.0 }));
            Assert.Throws<ArgumentOutOfRangeException>(() => LaserScanMessageBuilder.CreateProtobuf(1UL, "laser", 1.0, double.PositiveInfinity, new[] { 1.0 }));
        }

        /// <summary>MsgPack encoding enums, policy fallback, schemaless MCAP channel round-trip, and advertise JSON shape stay stable.</summary>
        [Fact]
        public void MsgPackRawChannelPolicyMcapRoundTripAndAdvertiseShapeHold()
        {
            Assert.Equal(0, (int)GlobalEncoding.Json);
            Assert.Equal(1, (int)GlobalEncoding.Protobuf);
            Assert.Equal(3, (int)GlobalEncoding.MsgPack);
            Assert.Equal(4, (int)PublisherEncodingOverride.MsgPack);
            Assert.Equal(4, (int)PublisherEffectiveEncoding.MsgPack);
            Assert.Equal("MsgPack", PublisherEncodingPolicy.ToDisplayEncoding(PublisherEffectiveEncoding.MsgPack));
            Assert.Equal("msgpack", PublisherEncodingPolicy.ToProtocolEncoding(PublisherEffectiveEncoding.MsgPack));
            Assert.Equal("", PublisherEncodingPolicy.ToSchemaEncoding(PublisherEffectiveEncoding.MsgPack));

            var fallback = PublisherEncodingPolicy.Resolve(GlobalEncoding.Protobuf, allowPublisherOverride: false, PublisherEncodingOverride.UseManager, supportsJson: true, supportsProtobuf: false, supportsMsgPack: true);
            Assert.Equal(PublisherEffectiveEncoding.MsgPack, fallback.Effective);
            Assert.True(fallback.FellBack);

            var payload = new byte[] { 0x81, 0xa1, 0x78, 0x2a };
            using var ms = new MemoryStream();
            using (var recorder = new McapRecorder(ms))
            {
                recorder.AddChannel(1, "/custom/msgpack", "msgpack", "", "", "");
                recorder.WriteMessage(1, 1000, payload);
                recorder.Close();
            }
            ms.Position = 0;
            var reader = new McapReader(ms);
            var summary = reader.ReadSummary();
            Assert.Empty(summary.Schemas);
            Assert.Equal((ushort)0, Assert.Single(summary.Channels).SchemaId);
            Assert.Equal("msgpack", summary.Channels[0].MessageEncoding);
            var chunk = summary.ChunkIndexes[0];
            var records = reader.ReadChunkRecords(chunk.ChunkStartOffset, chunk.ChunkLength, out var crcValid);
            Assert.True(crcValid);
            Assert.Equal(payload, Assert.Single(reader.ReadChunkMessages(records)).Data);

            var advertise = new Advertise();
            advertise.Channels.Add(new AdvertiseChannel { Id = 1, Topic = "/custom/msgpack", Encoding = "msgpack", SchemaName = "", Schema = "" });
            var json = JsonConvert.SerializeObject(advertise);
            Assert.Contains("\"encoding\":\"msgpack\"", json, StringComparison.Ordinal);
            Assert.Contains("\"schemaName\":\"\"", json, StringComparison.Ordinal);
            Assert.Contains("\"schema\":\"\"", json, StringComparison.Ordinal);
            Assert.DoesNotContain("schemaEncoding", json, StringComparison.Ordinal);
        }
    }
}
