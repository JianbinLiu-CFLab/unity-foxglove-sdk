// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Conformance gate for MessagePack duplex tooling and direction-locked MCAP inspection.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.IO;

namespace Unity.FoxgloveSDK.Tests
{
    public static class FoxRunMessagePackDuplexToolingValidation
    {
        private const string Topic = "/phase185/messagepack/full-duplex";
        private const string CatalogLogicalSchema = "Demo.CatalogInput";
        private static readonly byte[] RemoteA = { 0x82, 0xa1, 0x61, 0x01, 0xa1, 0x76, 0x29 };
        private static readonly byte[] LocalB = { 0x82, 0xa1, 0x61, 0x02, 0xa1, 0x76, 0x52 };
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- FoxRun MessagePack duplex/tooling validation ---");
            _passed = 0;

            VerifyCatalogPanelAndProbeSources();
            VerifyInspectorSelectionFailures();
            VerifyMaintainedReaderMixedRecording();
            VerifyCliContract();

            Console.WriteLine("FoxRun MessagePack duplex/tooling: " + _passed + " checks passed.\n");
        }

        private static void VerifyCatalogPanelAndProbeSources()
        {
            var panel = Read("Tools/foxglove-extensions/foxrun-publish-panel/src/index.ts");
            var protocol = Read("Tools/foxglove-extensions/foxrun-publish-panel/src/protocol.ts");
            var codec = Read("Tools/foxglove-extensions/foxrun-publish-panel/src/msgpack.ts");
            var probe = ReadSplitPythonSource("Scripts/smoke/websocket/phase185_foxrun_messagepack_probe.py");

            var contracts = ProjectCatalog(FoxRunEncoding.MessagePack, includeNativeOnlyBinding: false);
            Check(contracts.Count == 1 && contracts[0].Value<string>("encoding") == "msgpack",
                "185D-1: catalog projects one MessagePack subscription contract");
            var contract = contracts[0];
            Check(contract.Value<string>("schemaName") == string.Empty
                  && contract.Value<string>("wireSchemaName") == string.Empty,
                "185D-1: MessagePack catalog detail has no wire schema name");
            Check(contract.Value<string>("logicalSchemaName") == CatalogLogicalSchema,
                "185D-1: MessagePack catalog detail preserves the logical schema name");
            Check(
                panel.Contains("msgpack", StringComparison.OrdinalIgnoreCase)
                && protocol.Contains("DirectFoxRunProtocolClient", StringComparison.Ordinal)
                && codec.Contains("encodeMessagePackMessage", StringComparison.Ordinal)
                && codec.Contains("BigInt", StringComparison.Ordinal),
                "185D-2: maintained custom panel owns typed MessagePack authoring and exact wire lifecycle");
            Check(
                ContainsAll(
                    probe,
                    "CATALOG_SERVICE",
                    "unity2foxglove.direction",
                    "noImmediateMirror",
                    "canonicalOutput",
                    "remoteEcho"),
                "185D-3: independent probe locks catalog, no-mirror, and distinct later-local output evidence");
        }

        internal static bool CatalogProjectsWebSocketWithNativeOnlyBinding()
        {
            var contracts = ProjectCatalog(FoxRunEncoding.Protobuf, includeNativeOnlyBinding: true);
            return contracts.Count == 1
                   && contracts[0].Value<string>("encoding") == "protobuf"
                   && contracts[0].Value<bool>("subscribeAvailable");
        }

        private static JArray ProjectCatalog(FoxRunEncoding encoding, bool includeNativeOnlyBinding)
        {
            const string declaringType = "Demo.CatalogComponent";
            const string memberName = "_value";
            const string topic = "/phase219/catalog-projection";
            var messagePack = encoding == FoxRunEncoding.MessagePack;
            var fields = new[]
            {
                new FoxRunSchemaFieldInfo("value", memberName, "field", "int32", nullable: false, array: false)
            };
            var contract = new FoxRunSchemaContractInfo(
                declaringType,
                topic,
                schemaName: messagePack ? string.Empty : CatalogLogicalSchema,
                encoding: messagePack ? "msgpack" : "protobuf",
                contractHash: "contract",
                bindingHash: "binding",
                policyHash: "policy",
                mode: "FixedRate",
                hz: 10f,
                tolerance: 0f,
                fields: fields,
                flow: "Subscribe",
                protobufDescriptorSet: messagePack ? null : new byte[] { 1 },
                logicalSchemaName: CatalogLogicalSchema,
                subscribeTransportId: FoxgloveWebSocketTransport.Id);
            var bindings = new List<FoxRunSchemaSubscriptionBindingInfo>
            {
                new FoxRunSchemaSubscriptionBindingInfo(
                    declaringType, memberName, topic, "Subscribe", null, FoxgloveWebSocketTransport.Id,
                    "inherit", "inherit", "inherit", 0, supportsWebSocket: true)
            };
            if (includeNativeOnlyBinding)
            {
                bindings.Add(new FoxRunSchemaSubscriptionBindingInfo(
                    declaringType, "_nativeValue", topic, "Subscribe", null, "unity2foxglove.r2fu",
                    "inherit", "inherit", "inherit", 0, supportsWebSocket: false));
            }

            var manifest = new FoxRunSchemaManifestInfo(
                manifestVersion: 5,
                packageName: "Unity2Foxglove",
                generatorName: "FoxRun",
                generatorMajorVersion: 5,
                globalManifestHash: "global",
                foxRunManifestHash: "foxrun",
                types: new[] { new FoxRunSchemaTypeInfo(declaringType, new[] { contract }) },
                subscriptionManifestHash: "subscriptions",
                subscriptionBindings: bindings);
            var response = FoxRunSubscriptionCatalog.BuildResponse(
                manifest, subscriptionsEnabled: true, FoxRunEncoding.Protobuf, encoding,
                subscriptionRateLimitHz: 60, requestedTopic: topic, includeDescriptor: true);
            return (JArray)response["contracts"];
        }

        private static void VerifyInspectorSelectionFailures()
        {
            var input = Channel(1, 0, "msgpack", "input");
            var output = Channel(2, 0, "msgpack", "output");
            var selected = FoxRunMessagePackMcapInspector.SelectOutputChannel(
                new[] { input, output },
                Topic);
            Check(selected.Id == output.Id, "185D-4: exact output metadata wins over a same-topic input channel");

            ExpectInvalid(
                () => FoxRunMessagePackMcapInspector.SelectOutputChannel(
                    new[] { Channel(1, 0, "msgpack", null) },
                    Topic),
                "direction metadata");
            Check(true, "185D-5: missing direction metadata fails closed");

            ExpectInvalid(
                () => FoxRunMessagePackMcapInspector.SelectOutputChannel(
                    new[] { Channel(1, 0, "msgpack", "output"), Channel(2, 0, "msgpack", "output") },
                    Topic),
                "exactly one");
            Check(true, "185D-6: duplicate output channels fail closed");

            ExpectInvalid(
                () => FoxRunMessagePackMcapInspector.SelectOutputChannel(
                    new[] { Channel(1, 0, "msgpack", "output"), Channel(2, 0, "msgpack", "unknown") },
                    Topic),
                "ambiguous");
            Check(true, "185D-7: ambiguous same-topic direction candidates fail closed");

            ExpectInvalid(
                () => FoxRunMessagePackMcapInspector.SelectOutputChannel(
                    new[] { Channel(1, 7, "msgpack", "output") },
                    Topic),
                "schema id zero");
            Check(true, "185D-8: selected output with a non-zero schema id fails closed");

            ExpectInvalid(
                () => FoxRunMessagePackMcapInspector.SelectOutputChannel(
                    new[] { Channel(1, 0, "json", "output") },
                    Topic),
                "msgpack");
            Check(true, "185D-9: selected output with the wrong encoding fails closed");

            ExpectInvalid(
                () => FoxRunMessagePackMcapInspector.RequireCanonicalMessage(
                    new[] { new McapMessage { ChannelId = 2, Data = RemoteA } },
                    output.Id,
                    LocalB),
                "canonical");
            Check(true, "185D-10: inbound A bytes cannot satisfy distinct later-local B output");
        }

        private static void VerifyMaintainedReaderMixedRecording()
        {
            var root = FoxRunMessagePackPublicContractValidation.Root();
            var fixtureRoot = Path.Combine(root, "build", "phase185", "runtime-validation", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(fixtureRoot);
            var mcapPath = Path.Combine(fixtureRoot, "mixed-direction.mcap");
            var expectedPath = Path.Combine(fixtureRoot, "probe-report.json");
            var outputPath = Path.Combine(fixtureRoot, "inspection.json");
            try
            {
                using (var stream = new FileStream(mcapPath, FileMode.Create, FileAccess.ReadWrite, FileShare.Read))
                using (var recorder = new McapRecorder(stream))
                {
                    recorder.AddChannel(1, Topic, "msgpack", "", "", "");
                    recorder.WriteMessage(1, 1_000, LocalB);
                    recorder.WriteClientMessage(185, 186, 900, RemoteA, Topic, "msgpack", "", "", "");
                    recorder.AddChannel(
                        2,
                        "/phase185/unrelated/json",
                        "json",
                        "phase185.Unrelated",
                        "jsonschema",
                        "{\"type\":\"object\"}");
                    recorder.WriteMessage(2, 1_100, new byte[] { (byte)'{', (byte)'}' });
                    recorder.Close();
                }

                File.WriteAllText(expectedPath, BuildExpectedReport());
                FoxRunMessagePackMcapInspector.InspectOrThrow(mcapPath, expectedPath, outputPath);
                var report = JObject.Parse(File.ReadAllText(outputPath));
                Check(
                    string.Equals((string)report["verdict"], "PASS", StringComparison.Ordinal)
                    && (int)report["selectedOutput"]["schemaId"] == 0
                    && (int)report["selectedOutput"]["matchingPayloadCount"] == 1
                    && (int)report["unrelatedSchemaCount"] == 1,
                    "185D-11: maintained MCAP reader selects output B and tolerates an unrelated JSON schema");
            }
            finally
            {
                if (Directory.Exists(fixtureRoot))
                    Directory.Delete(fixtureRoot, recursive: true);
            }
        }

        private static void VerifyCliContract()
        {
            var program = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Program.cs");
            Check(
                ContainsAll(
                    program,
                    "--phase185-inspect-mcap",
                    "--expected-probe-report",
                    "--output",
                    "FoxRunMessagePackMcapInspector.RunCommand"),
                "185D-12: runtime tool exposes the fail-closed three-path MCAP inspector contract");
        }

        private static McapChannel Channel(ushort id, ushort schemaId, string encoding, string direction)
        {
            var channel = new McapChannel
            {
                Id = id,
                SchemaId = schemaId,
                Topic = Topic,
                MessageEncoding = encoding
            };
            if (direction != null)
                channel.Metadata[McapRecorder.DataDirectionMetadataKey] = direction;
            return channel;
        }

        private static string BuildExpectedReport()
        {
            var report = new JObject
            {
                ["version"] = 1,
                ["verdict"] = "PASS",
                ["selectedContract"] = new JObject
                {
                    ["topic"] = Topic,
                    ["messageEncoding"] = "msgpack",
                    ["schemaName"] = "",
                    ["wireSchemaName"] = ""
                },
                ["remoteInput"] = new JObject
                {
                    ["identity"] = "A",
                    ["payloadHex"] = ToHex(RemoteA)
                },
                ["canonicalOutput"] = new JObject
                {
                    ["identity"] = "B",
                    ["topic"] = Topic,
                    ["directionMetadataKey"] = McapRecorder.DataDirectionMetadataKey,
                    ["direction"] = "output",
                    ["messageEncoding"] = "msgpack",
                    ["schemaName"] = "",
                    ["expectedSchemaId"] = 0,
                    ["payloadHex"] = ToHex(LocalB),
                    ["count"] = 1,
                    ["remoteEcho"] = false
                }
            };
            return report.ToString(Formatting.None);
        }

        private static void ExpectInvalid(Action action, string expectedText)
        {
            try
            {
                action();
            }
            catch (InvalidDataException exception)
            {
                if (exception.Message.Contains(expectedText, StringComparison.OrdinalIgnoreCase))
                    return;
                throw new InvalidOperationException(
                    "Expected failure containing '" + expectedText + "', got: " + exception.Message,
                    exception);
            }
            throw new InvalidOperationException("Expected an InvalidDataException containing '" + expectedText + "'.");
        }

        private static string ToHex(byte[] bytes)
            => string.Concat(bytes.Select(value => value.ToString("x2", CultureInfo.InvariantCulture)));

        private static string Read(string path) => FoxRunMessagePackPublicContractValidation.Read(path);

        private static string ReadSplitPythonSource(string relativePath)
            => PhaseValidationSourceHelpers.ReadSplitPythonSource(relativePath);

        private static bool ContainsAll(string source, params string[] values)
            => FoxRunMessagePackPublicContractValidation.ContainsAll(source, values);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);
            Console.WriteLine("[PASS] " + label);
            _passed++;
        }
    }

}
