// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: MCAP binary reader bounds, client mixed-schema guards, protobuf catalog/recording,
//          Terun MCAP schema metadata guards, epsilon/nested lowering, and controller/decoder surface contracts.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Foxglove;
using Foxglove.Schemas;
using Google.Protobuf;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.SourceGenerators;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    /// <summary>Covers MCAP reader bounds, protobuf session/recording, Terun metadata guards, and generator lowering.</summary>
    [Trait("Domain", "Mcap")]
    public sealed class McapProtobufAndMetadataTests
    {
        private const string ExpectedGlobalFixtureHash = "d4b1d5be368cc422c55cae737d4960f478c0a1e7d76d970ac0ba21d8b7cd19e0";
        private const string ExpectedTerunFixtureHash = "b35e6b56c8dd0da65b5d32b0835f130ae577bba655eefca8eef4fb66ddfec116";
        private const string MismatchedHash = "0000000000000000000000000000000000000000000000000000000000000000";

        [Fact]
        public void BinaryReaderBoundsAndClientPublishMixedSchemaGuardsHold()
        {
            Assert.Throws<InvalidDataException>(() => { var off = 0; McapBinaryReader.ReadU16LE(new byte[1], ref off); });
            Assert.Throws<InvalidDataException>(() => { var off = 0; McapBinaryReader.ReadString(new byte[3], ref off); });
            Assert.Throws<InvalidDataException>(() => { var off = 0; McapBinaryReader.ReadString(new byte[] { 100, 0, 0, 0, 0, 0, 0, 0 }, ref off); });
            Assert.Throws<InvalidDataException>(() => { var off = 0; McapBinaryReader.ReadPrefixed(new byte[] { 100, 0, 0, 0, 0, 0, 0, 0 }, ref off); });
            Assert.Throws<InvalidDataException>(() => { var off = 0; McapBinaryReader.ReadMap(new byte[] { 100, 0, 0, 0 }, ref off); });

            using var distinctMs = new MemoryStream();
            using (var rec = new McapRecorder(distinctMs, leaveOpen: true))
            {
                rec.WriteClientMessage(1, 10, 1000UL, new byte[] { 1, 2, 3 }, "/c/1");
                rec.WriteClientMessage(1, 20, 2000UL, new byte[] { 4, 5, 6 }, "/c/2");
                rec.WriteClientMessage(2, 10, 3000UL, new byte[] { 7, 8, 9 }, "/c/3");
                rec.Close();
            }
            distinctMs.Position = 0;
            var distinctSummary = new McapReader(distinctMs).ReadSummary();
            Assert.Equal(3, distinctSummary.Channels.Count);
            Assert.Equal(new[] { "/c/1", "/c/2", "/c/3" }, distinctSummary.Channels.Select(c => c.Topic).OrderBy(t => t));

            using var mixedMs = new MemoryStream();
            using (var rec = new McapRecorder(mixedMs, leaveOpen: true))
            {
                rec.AddChannel(10, "/srv", "json", "", "", "");
                rec.WriteMessage(10, 1000UL, new byte[] { 1 });
                rec.WriteClientMessage(1, 5, 2000UL, new byte[] { 2 }, "/cli");
                rec.AddChannel(11, "/unity/camera", "json", "foxglove.CompressedImage", "jsonschema", "{}");
                rec.WriteMessage(11, 1000UL, new byte[] { 1 });
                rec.WriteClientMessage(1, 6, 2000UL, new byte[] { 2 }, "/unity/camera");
                rec.Close();
            }
            mixedMs.Position = 0;
            var summary = new McapReader(mixedMs).ReadSummary();
            Assert.Equal(3UL, summary.Statistics.ChannelCount);
            var camera = Assert.Single(summary.Channels, c => c.Topic == "/unity/camera");
            Assert.NotEqual(0, camera.SchemaId);
            Assert.Equal(1UL, summary.Statistics.ChannelMessageCounts[camera.Id]);
        }

        [Fact]
        public void ProtobufCatalogSessionAdvertisingMcapAndEncodingPolicyHold()
        {
            var ft = new FrameTransform
            {
                ParentFrameId = "map",
                ChildFrameId = "base_link",
                Translation = new Vector3 { X = 1, Y = 2, Z = 3 },
                Rotation = new Quaternion { W = 1 }
            };
            var ftBytes = ft.ToByteArray();
            var roundtripped = FrameTransform.Parser.ParseFrom(ftBytes);
            Assert.Equal(("map", "base_link"), (roundtripped.ParentFrameId, roundtripped.ChildFrameId));

            var schemaRegistry = new DefaultSchemaRegistry();
            var protoRegistry = ProtobufSchemaRegistryLoader.FromDefault(schemaRegistry);
            Assert.True(protoRegistry.Count >= 48);
            Assert.NotEmpty(protoRegistry.GetFileDescriptorSet("foxglove.FrameTransform"));
            protoRegistry.RegisterAll();
            Assert.True(schemaRegistry.TryGetSchema("foxglove.FrameTransform", out var ftEntry));
            Assert.Equal("protobuf", ftEntry.Encoding);
            Assert.NotEmpty(ftEntry.RawContent);
            Assert.False(string.IsNullOrEmpty(ftEntry.Content));

            var transport = new CaptureTransport();
            using var session = new FoxgloveSession("proto-session", transport, schemaRegistry: schemaRegistry);
            session.EnableProtobuf();
            transport.Connect(1);
            var encodings = JObject.Parse(transport.LastSentText)["supportedEncodings"].ToObject<string[]>();
            Assert.Contains("json", encodings);
            Assert.Contains("protobuf", encodings);

            session.RegisterProtobufSchemaChannel(2, "/proto_tf", "foxglove.FrameTransform");
            var ch = (JObject)JObject.Parse(transport.LastBroadcastText)["channels"][0];
            Assert.Equal("protobuf", (string)ch["encoding"]);
            Assert.Equal("protobuf", (string)ch["schemaEncoding"]);
            Assert.NotEmpty(Convert.FromBase64String((string)ch["schema"]));

            transport.Text(1, JsonConvert.SerializeObject(new SubscribeMessage { Subscriptions = new List<Subscription> { new Subscription { Id = 100, ChannelId = 2 } } }));
            session.PublishProto(2, ft);
            Assert.NotEmpty(transport.LastSentBinary);

            using var mcap = new MemoryStream();
            using (var recorder = new McapRecorder(mcap, leaveOpen: true))
            {
                recorder.AddChannel(2, "/proto_tf", "protobuf", "foxglove.FrameTransform", "protobuf", ftEntry.Content);
                recorder.WriteMessage(2, 1000, ftBytes);
                recorder.Close();
            }
            var mcapText = Encoding.UTF8.GetString(mcap.ToArray());
            Assert.Contains("foxglove.FrameTransform", mcapText, StringComparison.Ordinal);
            Assert.Contains("protobuf", mcapText, StringComparison.Ordinal);

            var mixedRegistry = new DefaultSchemaRegistry();
            FoxgloveSchemaDefinitions.RegisterCoreSchemas(mixedRegistry);
            ProtobufSchemaRegistryLoader.FromDefault(mixedRegistry).RegisterAll();
            var mixedTransport = new CaptureTransport();
            using var mixedSession = new FoxgloveSession("mixed", mixedTransport, schemaRegistry: mixedRegistry);
            mixedSession.RegisterSchemaChannel(20, "/tf", FoxgloveSchemaDefinitions.FrameTransformSchemaName, "json");
            Assert.Equal("jsonschema", (string)JObject.Parse(mixedTransport.LastBroadcastText)["channels"][0]["schemaEncoding"]);
            mixedSession.RegisterSchemaChannel(21, "/proto_tf", "foxglove.FrameTransform", "protobuf");
            Assert.Equal("protobuf", (string)JObject.Parse(mixedTransport.LastBroadcastText)["channels"][0]["schemaEncoding"]);

            var regA = new DefaultSchemaRegistry();
            var regB = new DefaultSchemaRegistry();
            ProtobufSchemasSetup.RegisterSchemas(regA);
            ProtobufSchemasSetup.RegisterSchemas(regB);
            Assert.True(regA.TryGetSchema("foxglove.FrameTransform", out _));
            Assert.True(regB.TryGetSchema("foxglove.FrameTransform", out _));

            Assert.Equal(PublisherEffectiveEncoding.Json, PublisherEncodingPolicy.Resolve(GlobalEncoding.Json, false, PublisherEncodingOverride.Protobuf, true, true).Effective);
            var jsonFallback = PublisherEncodingPolicy.Resolve(GlobalEncoding.Protobuf, true, PublisherEncodingOverride.UseManager, true, false);
            Assert.True(jsonFallback.Effective == PublisherEffectiveEncoding.Json && jsonFallback.FellBack);
            Assert.Equal(PublisherEffectiveEncoding.Protobuf, PublisherEncodingPolicy.Resolve(GlobalEncoding.Protobuf, true, PublisherEncodingOverride.UseManager, true, true).Effective);
            var protoFallback = PublisherEncodingPolicy.Resolve(GlobalEncoding.Json, true, PublisherEncodingOverride.UseManager, false, true);
            Assert.True(protoFallback.Effective == PublisherEffectiveEncoding.Protobuf && protoFallback.FellBack);
            var unsupported = PublisherEncodingPolicy.Resolve(GlobalEncoding.Json, true, PublisherEncodingOverride.UseManager, false, false);
            Assert.True(unsupported.Effective == PublisherEffectiveEncoding.Unsupported && unsupported.FellBack);
        }

        [Fact]
        public void TerunSchemaMcapMetadataRoundtripsAndGuardsReplay()
        {
            var manifest = CreateFixtureManifest();
            var current = ToRuntimeInfo(manifest, ExpectedGlobalFixtureHash);
            var mismatched = ToRuntimeInfo(manifest, MismatchedHash);

            Assert.True(TerunSchemaMcapMetadata.TryCreateJson(current, out var json));
            Assert.True(TerunSchemaMcapMetadata.TryCreateJson(mismatched, out var mismatchedJson));
            var parsed = JObject.Parse(json);
            Assert.Equal(4, (int)parsed["schemaMetadataVersion"]);
            Assert.Equal(ExpectedGlobalFixtureHash, (string)parsed["globalManifestHash"]);
            Assert.Equal(ExpectedTerunFixtureHash, (string)parsed["manifestHash"]);
            Assert.True(TerunSchemaMcapMetadata.TryParseJson(json, out var record, out var error) && string.IsNullOrEmpty(error));
            Assert.Equal(ExpectedGlobalFixtureHash, record.GlobalManifestHash);

            Assert.False(TerunSchemaMcapMetadata.EvaluateRecordedJson(json, current).IsBlocking);
            Assert.Equal(TerunReplaySchemaGuardState.MissingRecorded, TerunSchemaMcapMetadata.CreateMissingRecordedResult().State);
            Assert.Equal(TerunReplaySchemaGuardState.MissingCurrent, TerunSchemaMcapMetadata.EvaluateRecordedJson(json, null).State);
            Assert.Equal(TerunReplaySchemaGuardState.MalformedRecorded, TerunSchemaMcapMetadata.EvaluateRecordedJson("{\"schemaMetadataVersion\":1}", current).State);
            var mismatch = TerunSchemaMcapMetadata.EvaluateRecordedJson(mismatchedJson, current);
            Assert.True(mismatch.State == TerunReplaySchemaGuardState.Mismatch && mismatch.IsBlocking);

            var editedDiagnostic = JObject.Parse(json);
            editedDiagnostic["manifestHash"] = MismatchedHash;
            Assert.Equal(TerunReplaySchemaGuardState.Match, TerunSchemaMcapMetadata.EvaluateRecordedJson(editedDiagnostic.ToString(Formatting.None), current).State);

            var recordingPath = TempMcapPath("rec");
            var matchingPath = TempMcapPath("matching");
            var mismatchPath = TempMcapPath("mismatch");
            var missingPath = TempMcapPath("missing");
            TerunSchemaInfoRegistry.ClearForTests();
            TerunSchemaInfoRegistry.RegisterGenerated(current);
            try
            {
                var parameters = new FoxgloveParameterStore();
                parameters.Register("/enabled", JToken.FromObject(true), "bool", writable: true);
                using (var session = new FoxgloveSession("meta-rec", new CaptureTransport(), paramStore: parameters, logger: new CaptureLogger()))
                using (var recorder = new RecordingController(new CaptureLogger()))
                {
                    recorder.Enable(recordingPath);
                    recorder.AttachToSession(new PlaybackClock(new FixedClock(123)), parameters, session);
                    recorder.DetachFromSession();
                }

                using (var indexed = McapIndexedReader.OpenRead(recordingPath))
                {
                    var names = indexed.MetadataIndexes.Select(x => x.Name).ToList();
                    Assert.Contains("foxglove.parameters.snapshot", names);
                    Assert.Contains(TerunSchemaMcapMetadata.MetadataName, names);

                    var recordedIndex = indexed.MetadataIndexes.Single(x => x.Name == TerunSchemaMcapMetadata.MetadataName);
                    var recordedMetadata = indexed.ReadMetadata(recordedIndex);
                    Assert.True(recordedMetadata.Metadata.TryGetValue("value", out var recordedJson));
                    Assert.True(TerunSchemaMcapMetadata.TryParseJson(recordedJson, out var recordedInfo, out var parseError)
                                && string.IsNullOrEmpty(parseError));
                    Assert.Equal(ExpectedGlobalFixtureHash, recordedInfo.GlobalManifestHash);
                    var recordedObj = JObject.Parse(recordedJson);
                    Assert.Equal(ExpectedTerunFixtureHash, (string)recordedObj["manifestHash"]);
                }

                WriteMetadataMcap(matchingPath, json);
                WriteMetadataMcap(mismatchPath, mismatchedJson);
                WriteMetadataMcap(missingPath, null);

                var matchLogger = new CaptureLogger();
                using (var match = new ReplayController(matchLogger))
                {
                    match.Enable(matchingPath, new PlaybackClock(new FixedClock(0)), recordingEnabled: false);
                    Assert.True(match.IsEnabled && string.IsNullOrEmpty(matchLogger.LastError));
                }

                var mismatchLogger = new CaptureLogger();
                using (var blocked = new ReplayController(mismatchLogger))
                {
                    blocked.Enable(mismatchPath, new PlaybackClock(new FixedClock(0)), recordingEnabled: false);
                    Assert.False(blocked.IsEnabled);
                    Assert.True(blocked.LastEnableBlockedBySchemaMismatch);
                }

                var missingLogger = new CaptureLogger();
                using (var warned = new ReplayController(missingLogger))
                {
                    warned.Enable(missingPath, new PlaybackClock(new FixedClock(0)), recordingEnabled: false);
                    Assert.True(warned.IsEnabled);
                    Assert.Contains("does not contain Terun schema metadata", missingLogger.LastWarning, StringComparison.Ordinal);
                }
            }
            finally
            {
                TerunSchemaInfoRegistry.ClearForTests();
                foreach (var p in new[] { recordingPath, matchingPath, mismatchPath, missingPath })
                    if (File.Exists(p))
                        File.Delete(p);
            }
        }

        [Fact]
        public void TerunGeneratorPreservesToleranceAndLowersNestedObjects()
        {
            const string epsilonSource = @"
using Terun;
public partial class EpsilonProbe
{
    [Terun(""/debug/epsilon/integer"", Policy = TerunPolicy.Change, Tolerance = 1)]
    public float integerLiteral;
    [Terun(""/debug/epsilon/float"", Policy = TerunPolicy.Change, Tolerance = 1f)]
    public float floatLiteral;
}";
            var epsilonSources = RunGenerator(epsilonSource, "EpsilonProbeAsm", out var epsilonDiagnostics);
            Assert.DoesNotContain(epsilonDiagnostics, d => d.Severity == DiagnosticSeverity.Error);
            var epsilonModel = ReadDescriptorModel(epsilonSources);
            var epsilonMembers = epsilonModel.Types.SelectMany(t => t.Members).ToList();
            Assert.Contains(epsilonMembers, m => m.Topic == "/debug/epsilon/integer" && Math.Abs(m.Tolerance - 1f) < 0.000001f);
            Assert.Contains(epsilonMembers, m => m.Topic == "/debug/epsilon/float" && Math.Abs(m.Tolerance - 1f) < 0.000001f);

            var invalidNested = new TerunGenerationModel(new[]
            {
                new TerunGenerationType("Demo", "NestedProbe", new[]
                {
                    new TerunGenerationMember("Demo", "NestedProbe", "nestedPayload", "field", "Demo.NestedProbe.NestedPayload", "Demo.NestedProbe.NestedPayload", false, false, "", "/debug/nested", 10f, "", 0, 0f, "Roslyn", 1, "")
                })
            });
            Assert.Contains(TerunGenerationModelValidator.Validate(invalidNested), d => d.Id == "TERUN006" && d.Severity == "Error");

            const string nestedSource = @"
using Terun;
public partial class NestedProbe
{
    public sealed class NestedPayload { public int count; }
    [Terun(""/debug/nested/object"")]
    public NestedPayload nestedPayload;
}";
            var nestedSources = RunGenerator(nestedSource, "NestedProbeAsm", out var nestedDiagnostics);
            Assert.DoesNotContain(nestedDiagnostics, d => d.Severity == DiagnosticSeverity.Error);
            var descriptorJson = ReadDescriptorJson(nestedSources);
            Assert.Contains("\"typeShape\":{\"kind\":\"Object\"", descriptorJson, StringComparison.Ordinal);
            Assert.Contains("\"memberName\":\"count\"", descriptorJson, StringComparison.Ordinal);
            Assert.Contains("\"canonicalType\":\"int32\"", descriptorJson, StringComparison.Ordinal);
        }

        [Fact]
        public void ControllerDecouplingAndMcapRecordDecoderSurfacesRemainStable()
        {
            Assert.True(typeof(IRangePlaybackClock).IsInterface && typeof(IFoxgloveClock).IsAssignableFrom(typeof(IRangePlaybackClock)));
            Assert.True(typeof(IRangePlaybackClock).IsAssignableFrom(typeof(PlaybackClock)));
            Assert.True(typeof(IRecordingStateReader).IsInterface && typeof(IRecordingStateReader).IsAssignableFrom(typeof(RecordingController)));
            Assert.NotNull(typeof(RecordingController).GetConstructor(new[] { typeof(IFoxgloveLogger), typeof(IFoxgloveClock) }));
            Assert.NotNull(typeof(RecordingController).GetMethod("AttachToSession", new[] { typeof(FoxgloveParameterStore), typeof(FoxgloveSession) }));
            Assert.True(typeof(RecordingController).GetMethod("AttachToSession", new[] { typeof(PlaybackClock), typeof(FoxgloveParameterStore), typeof(FoxgloveSession) }).GetCustomAttributes(typeof(ObsoleteAttribute), false).Any());
            Assert.NotNull(typeof(ReplayController).GetConstructor(new[] { typeof(IFoxgloveLogger), typeof(IRecordingStateReader), typeof(IRangePlaybackClock) }));
            Assert.True(typeof(ReplayController).GetConstructor(new[] { typeof(IFoxgloveLogger) }).GetCustomAttributes(typeof(ObsoleteAttribute), false).Any());
            Assert.NotNull(typeof(ReplayController).GetMethod("Enable", new[] { typeof(string), typeof(SchemaIdentityMode) }));
            Assert.True(typeof(ReplayController).GetMethod("Enable", new[] { typeof(string), typeof(PlaybackClock), typeof(bool), typeof(string), typeof(SchemaIdentityMode) }).GetCustomAttributes(typeof(ObsoleteAttribute), false).Any());

            Assert.True(typeof(McapRecordDecoder).IsAbstract && typeof(McapRecordDecoder).IsSealed);
            foreach (var name in new[] { "DecodeHeader", "DecodeMessage", "DecodeChunkIndex", "DecodeStatistics", "DecodeMetadataIndex", "DecodeMetadata", "DecodeAttachment", "DecodeAttachmentIndex", "DecodeFooter", "DecodeChunkRecordsContent", "DecodeSchema", "DecodeChannel" })
                Assert.Contains(typeof(McapRecordDecoder).GetMethods(), m => m.Name == name);
            Assert.NotNull(typeof(McapReader).GetMethod("ReadSummary"));
            Assert.NotNull(typeof(McapReader).GetMethod("ReadSequentialMessages"));
            Assert.Null(typeof(McapReader).GetMethod("DecodeHeader"));
            Assert.Null(typeof(McapReader).GetMethod("DecodeFooter"));
            Assert.All(typeof(McapRecordDecoder).GetFields(), f => Assert.True(f.IsLiteral));
        }

        private static TerunGenerationModel ReadDescriptorModel(GeneratedSourceResult[] sources)
            => Unity.FoxgloveSDK.Tests.TerunGenerationDescriptorJsonReader.Read(ReadDescriptorJson(sources));

        private static string ReadDescriptorJson(GeneratedSourceResult[] sources)
        {
            var descriptor = sources.FirstOrDefault(s => s.HintName == "TerunGeneratedDescriptorInfo.g.cs");
            var match = descriptor.HintName == null ? Match.Empty : Regex.Match(descriptor.SourceText.ToString(), "DescriptorJson = \"(?<json>.*)\";");
            Assert.True(match.Success);
            return Regex.Unescape(match.Groups["json"].Value);
        }

        private static GeneratedSourceResult[] RunGenerator(string source, string assemblyName, out Diagnostic[] diagnostics)
        {
            var tpa = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string)
                .Split(Path.PathSeparator)
                .Select(p => MetadataReference.CreateFromFile(p))
                .Concat(new[] { MetadataReference.CreateFromFile(typeof(TerunAttribute).Assembly.Location) })
                .ToArray();
            var compilation = CSharpCompilation.Create(
                assemblyName,
                new[] { CSharpSyntaxTree.ParseText(source, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9)) },
                tpa,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            GeneratorDriver driver = CSharpGeneratorDriver.Create(
                new ISourceGenerator[] { new FoxgloveLogSourceGenerator().AsSourceGenerator() },
                parseOptions: CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9));
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out var diag);
            diagnostics = diag.ToArray();
            return driver.GetRunResult().Results.SelectMany(r => r.GeneratedSources).ToArray();
        }

        private static TerunCanonicalManifest CreateFixtureManifest()
            => TerunManifestBuilder.Build(new[]
            {
                new TerunManifestMember("Demo", "RobotState", "_batteryLevel", "field", "System.Single", true, false, "", "/phase112/battery", 10f, "", 1, 0.001f)
            });

        private static TerunSchemaManifestInfo ToRuntimeInfo(TerunCanonicalManifest manifest, string globalHash)
            => new TerunSchemaManifestInfo(
                manifest.ManifestVersion,
                manifest.Package,
                manifest.Generator.Name,
                manifest.Generator.MajorVersion,
                globalHash,
                manifest.Sections.Terun.ManifestHash,
                manifest.Sections.Terun.Types.Select(t => new TerunSchemaTypeInfo(
                    t.DeclaringType,
                    t.Contracts.Select(c => new TerunSchemaContractInfo(
                        c.DeclaringType, c.Topic, c.SchemaName, c.Encoding, c.ContractHash, c.BindingHash, c.PolicyHash,
                        c.Policy.Mode, c.Policy.Hz, c.Policy.Tolerance,
                        c.Fields.Select(f => new TerunSchemaFieldInfo(f.JsonName, f.MemberName, f.MemberKind, f.Type, f.Nullable, f.Array)).ToList())).ToList())).ToList());

        private static void WriteMetadataMcap(string path, string metadataJson)
        {
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
            using var recorder = new McapRecorder(fs);
            recorder.AddChannel(1, "/meta", "json", "", "", "");
            recorder.WriteMessage(1, 10, Encoding.UTF8.GetBytes("{}"));
            if (metadataJson != null)
                recorder.WriteMetadata(TerunSchemaMcapMetadata.MetadataName, metadataJson);
            recorder.Close();
        }

        private static string TempMcapPath(string label)
            => Path.Combine(Path.GetTempPath(), "terun-meta-" + label + "-" + Guid.NewGuid().ToString("N") + ".mcap");

        private sealed class FixedClock : IFoxgloveClock
        {
            public FixedClock(ulong nowNs) => NowNs = nowNs;
            public ulong NowNs { get; }
        }

        private sealed class CaptureLogger : IFoxgloveLogger
        {
            public string LastWarning { get; private set; } = string.Empty;
            public string LastError { get; private set; } = string.Empty;
            public void LogWarning(string message) => LastWarning = message ?? string.Empty;
            public void LogError(string message) => LastError = message ?? string.Empty;
        }

        private sealed class CaptureTransport : IFoxgloveTransport
        {
            public bool IsRunning => true;
            public string LastSentText { get; private set; }
            public string LastBroadcastText { get; private set; }
            public byte[] LastSentBinary { get; private set; }
            public event Action<uint> OnClientConnected;
            public event Action<uint> OnClientDisconnected;
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived;
            public void Start(string host, int port) { }
            public void Stop() { }
            public void Dispose() { }
            public void SendText(uint clientId, string json) => LastSentText = json;
            public void BroadcastText(string json) => LastBroadcastText = json;
            public void SendBinary(uint clientId, byte[] data) => LastSentBinary = data;
            public void BroadcastBinary(byte[] data) { }
            public void Connect(uint clientId) => OnClientConnected?.Invoke(clientId);
            public void Text(uint clientId, string json) => OnTextReceived?.Invoke(clientId, json);
        }
    }
}
