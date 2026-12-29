// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Behavioral tests for open Provider declaration surface, session freeze, neutral delivery policy, bus isolation, bounded streams, and OnlyIf conditional publish gates.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Newtonsoft.Json;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.SourceGenerators;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    /// <summary>Covers Terun open Provider declarations, frozen directional sessions, neutral delivery axes, topic-bus isolation, bounded streams, and conditional publish gates.</summary>
    [Trait("Domain", "Terun")]
    public sealed class TerunProviderModelAndConditionalGateTests
    {
        private const string AnalyzerDllRelativePath = "Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/analyzers/dotnet/cs/FoxgloveLogSourceGenerator.dll";

        /// <summary>Declaration attributes expose open Provider IDs and neutral delivery axes without legacy ROS/endpoint aliases.</summary>
        [Fact]
        public void DeclarationSurfaceTransportIdentityAndDeliveryPolicyStayNeutralAndStrict()
        {
            var fieldProps = typeof(TerunAttribute).GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .Where(p => p.DeclaringType == typeof(TerunAttribute)).Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
            var aggregateProps = typeof(TerunMessageAttribute).GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .Where(p => p.DeclaringType == typeof(TerunMessageAttribute)).Select(p => p.Name).ToHashSet(StringComparer.Ordinal);

            Assert.True(fieldProps.SetEquals(new[] { "Topic", "Hz", "SchemaName", "Policy", "Mode", "PublishTransportIds", "SubscribeTransportId", "Encoding", "Reliability", "Durability", "History", "Depth", "ProtobufFieldNumber", "Tolerance", "OnlyIf" }));
            Assert.True(aggregateProps.SetEquals(new[] { "Topic", "Hz", "SchemaName", "Policy", "PublishTransportIds", "Encoding", "Reliability", "Durability", "History", "Depth", "Tolerance", "OnlyIf" }));
            Assert.Equal(4, Convert.ToInt32(TerunPolicy.Trigger));
            Assert.Equal(new[] { "FixedRate", "Change", "Trigger" }, Enum.GetNames(typeof(TerunPolicy)));

            var ws = new TerunTransportId(FoxgloveWebSocketTransport.Id);
            Assert.Equal(FoxgloveWebSocketTransport.TransportId, ws);
            Assert.Equal("foxglove.websocket", ws.Value);
            Assert.True(TerunTransportId.TryCreate("example.transport", out var custom) && custom.Value == "example.transport");
            Assert.Equal(custom, new TerunTransportId("example.transport"));
            Assert.False(TerunTransportId.TryCreate("Everything", out _));
            Assert.False(TerunTransportId.TryCreate("ros2_native", out _));
            Assert.False(TerunTransportId.TryCreate("Example.Transport", out _));
            Assert.False(TerunTransportId.TryCreate(" example.transport", out _));

            var explicitPolicy = new TerunDeliveryPolicy(TerunDeliveryReliability.BestEffort, TerunDeliveryDurability.TransientLocal, TerunDeliveryHistory.KeepAll, 0);
            Assert.Equal(TerunDeliveryReliability.BestEffort, explicitPolicy.Reliability);
            Assert.Equal(TerunDeliveryDurability.TransientLocal, explicitPolicy.Durability);
            Assert.Equal(TerunDeliveryHistory.KeepAll, explicitPolicy.History);
            Assert.Equal(TerunDeliveryPolicy.ProviderDefault.History, TerunDeliveryHistory.ProviderDefault);
            Assert.Equal(0, TerunDeliveryPolicy.ProviderDefault.Depth);
            Assert.Throws<ArgumentException>(() => new TerunDeliveryPolicy(TerunDeliveryReliability.Reliable, TerunDeliveryDurability.Volatile, TerunDeliveryHistory.KeepAll, 1));
            Assert.Throws<ArgumentException>(() => new TerunDeliveryPolicy(TerunDeliveryReliability.Reliable, TerunDeliveryDurability.Volatile, TerunDeliveryHistory.KeepLast, 0));

            var assembly = typeof(TerunAttribute).Assembly;
            foreach (var retiredType in new[]
            {
                "Unity.FoxgloveSDK.Components.TerunEndpoint",
                "Unity.FoxgloveSDK.Components.TerunResolvedQos",
                "Unity.FoxgloveSDK.Components.TerunQosProfile",
                "Unity.FoxgloveSDK.Components.TerunQosReliability",
                "Unity.FoxgloveSDK.Components.TerunQosDurability",
                "Unity.FoxgloveSDK.Components.TerunQosHistory"
            })
            {
                Assert.Null(assembly.GetType(retiredType, false));
            }
            Assert.Equal(assembly, typeof(TerunDeliveryPolicy).Assembly);
            Assert.Equal(assembly, typeof(TerunTransportId).Assembly);
        }

        /// <summary>Directional publish and subscribe session states freeze canonical snapshots, recapture on new generation, and clamp admission bounds.</summary>
        [Fact]
        public void PublishAndSubscribeSessionsFreezeSnapshotsAndClampBounds()
        {
            var delivery = new TerunDeliveryPolicy(TerunDeliveryReliability.BestEffort, TerunDeliveryDurability.Volatile, TerunDeliveryHistory.KeepLast, 5);
            var publishState = new TerunPublishSessionState();
            var firstPub = publishState.BeginIfNeeded(new[] { new TerunTransportId("z.provider"), FoxgloveWebSocketTransport.TransportId, new TerunTransportId("a.provider") }, TerunEncoding.MessagePack, 30f, delivery);
            var repeatedPub = publishState.BeginIfNeeded(new[] { new TerunTransportId("other.provider") }, TerunEncoding.JSON, 5f, TerunDeliveryPolicy.ProviderDefault);
            Assert.Same(firstPub, repeatedPub);
            Assert.Equal(1UL, firstPub.SessionGeneration);
            Assert.Equal(new[] { "a.provider", "foxglove.websocket", "z.provider" }, firstPub.PublishTransportIds.Select(id => id.Value));
            Assert.Equal(TerunEncoding.MessagePack, firstPub.WebSocketEncoding);
            Assert.True(firstPub.DefaultDeliveryPolicy.Equals(delivery));

            var endedPub = publishState.End();
            Assert.False(endedPub.SessionActive);
            var secondPub = publishState.BeginIfNeeded(new[] { FoxgloveWebSocketTransport.TransportId }, TerunEncoding.Protobuf, float.NaN, TerunDeliveryPolicy.ProviderDefault);
            Assert.True(secondPub.SessionActive);
            Assert.Equal(2UL, secondPub.SessionGeneration);
            Assert.Equal(10f, secondPub.DefaultPublishRateHz);

            var subState = new TerunSubscriptionSessionState();
            var firstSub = subState.BeginIfNeeded(new TerunTransportId("example.source"), TerunEncoding.JSON, TerunDeliveryPolicy.ProviderDefault, 0, -1, 0);
            var repeatedSub = subState.BeginIfNeeded(FoxgloveWebSocketTransport.TransportId, TerunEncoding.Protobuf, TerunDeliveryPolicy.ProviderDefault, 100, 100, 1024);
            Assert.Same(firstSub, repeatedSub);
            Assert.Equal("example.source", firstSub.DefaultProvider.Value);
            Assert.Equal(1, firstSub.TransportAdmissionRateLimitHz);
            Assert.Equal(1, firstSub.DefaultSubscribeRateHz);
            Assert.Equal(1, firstSub.MaxPayloadBytes);

            var endedSub = subState.End();
            Assert.False(endedSub.SubscriptionsEnabled);
            Assert.Equal(1UL, endedSub.SessionGeneration);
            Assert.Equal(FoxgloveWebSocketTransport.TransportId, endedSub.DefaultProvider);
        }

        /// <summary>Topic bus isolates origins and throwing observers, enforces single-writer collisions, and bounded streams rate-limit and dispose displaced values exactly once.</summary>
        [Fact]
        public void TopicBusIsolatesOriginsObserversWritersAndStreamDisposesOnce()
        {
            var bus = new TerunTopicBus();
            var originContract = BusContract("/test/provider-origin", TerunTopicWriterPolicy.SingleWriter);
            var providerA = 0; var providerB = 0;
            bus.SubscribeResult<int>(originContract.Topic, "provider.a", _ => { providerA++; return true; });
            bus.SubscribeResult<int>(originContract.Topic, "provider.b", _ => { providerB++; return true; });
            var payload = 42;
            Assert.True(bus.PublishToResultSubscribers(originContract, 184UL, in payload, "provider.a", sequence: 7).AllSucceeded);
            Assert.True(bus.PublishToResultSubscribers(originContract, 185UL, in payload, "provider.b", sequence: 8).AllSucceeded);
            Assert.Equal(1, providerA);
            Assert.Equal(1, providerB);

            var obsContract = BusContract("/test/observer", TerunTopicWriterPolicy.SingleWriter);
            var observerCalls = 0; var targetCalls = 0;
            bus.Subscribe<int>(obsContract.Topic, _ => { observerCalls++; throw new InvalidOperationException("observer failure"); });
            bus.SubscribeResult<int>(obsContract.Topic, "provider.target", _ => { targetCalls++; return true; });
            bus.PublishToObservers(obsContract, 1UL, in payload, "local");
            Assert.True(bus.PublishToResultSubscribers(obsContract, 1UL, in payload, "provider.target").AllSucceeded);
            Assert.Equal(1, observerCalls);
            Assert.Equal(1, targetCalls);

            var single = BusContract("/test/single-writer", TerunTopicWriterPolicy.SingleWriter);
            var multi = BusContract("/test/multi-writer", TerunTopicWriterPolicy.MultiWriter);
            Assert.True(bus.Register(single, "writer.a").Accepted);
            Assert.False(bus.Register(single, "writer.b").Accepted);
            Assert.True(bus.Register(multi, "writer.a").Accepted);
            Assert.True(bus.Register(multi, "writer.b").Accepted);

            var defaults = new TerunStreamOptions();
            Assert.Equal(1024, defaults.Capacity);
            Assert.Equal(1000d, defaults.MaxInputHz);
            Assert.Equal(128, defaults.MaxBatch);
            Assert.Equal(TerunStreamOverflowPolicy.DropOldest, defaults.Overflow);
            Assert.Null(typeof(TerunStream<int>).GetProperty("Latest"));

            long ticks = 0;
            var disposed = new List<int>();
            using (var stream = new TerunStream<int>(new TerunStreamOptions(2, 10d, 2, TerunStreamOverflowPolicy.DropOldest), () => ticks, timestampFrequency: 100))
            {
                Assert.True(stream.TryAdmitInput());
                Assert.False(stream.TryAdmitInput());
                ticks = 10;
                Assert.True(stream.TryAdmitInput());
                stream.TryEnqueueOwnedAfterAdmission(1, disposed.Add);
                stream.TryEnqueueOwnedAfterAdmission(2, disposed.Add);
                ticks = 20;
                Assert.True(stream.TryAdmitInput());
                stream.TryEnqueueOwnedAfterAdmission(3, disposed.Add);
                Assert.Equal(new[] { 1 }, disposed);
                Assert.Equal(2, stream.Count);
                Assert.Equal(1L, stream.Stats.DroppedOldest);
                Assert.Equal(1L, stream.Stats.RateDropped);
                Assert.Equal(2L, stream.Stats.HighWater);
                Assert.True(stream.TryTakeLatest(out var latest) && latest.Value == 3);
                latest.Dispose();
                latest.Dispose();
                Assert.Equal(new[] { 1, 2, 3 }, disposed);
                Assert.Equal(0, stream.Count);
                Assert.Equal(1L, stream.Stats.Cleared);
                Assert.Equal(1L, stream.Stats.Taken);
            }
        }

        /// <summary>OnlyIf conditional publish gates emit runtime checks in Roslyn and checked-in analyzer DLL, stop subscribed frames dynamically, and reject invalid identifiers with TERUN015.</summary>
        [Fact]
        public void ConditionalPublishGatesEmitAndToggleRuntimeFramesWithoutReconnect()
        {
            Assert.Equal(string.Empty, new TerunAttribute("/test/cond").OnlyIf);
            var conditional = FoxgloveSourceEmitter.EmitClass("CondTest", "ConditionalSource", new List<FoxgloveSourceEmitter.TopicMember>
            {
                new FoxgloveSourceEmitter.TopicMember("_position", "UnityEngine.Vector3", "/test/position", 10f, "", policy: (int)TerunPolicy.FixedRate, tolerance: 0f, onlyIf: "TelemetryEnabled", typeShape: TerunReflectionTypeShapeBuilder.Build(typeof(UnityEngine.Vector3)))
            });
            Assert.Contains("IFoxgloveLogConditionSource", conditional, StringComparison.Ordinal);
            Assert.Contains("FoxgloveLog_CanPublish", conditional, StringComparison.Ordinal);
            Assert.Contains("return TelemetryEnabled;", conditional, StringComparison.Ordinal);

            var unconditional = FoxgloveSourceEmitter.EmitClass("CondTest", "UnconditionalSource", new List<FoxgloveSourceEmitter.TopicMember>
            {
                new FoxgloveSourceEmitter.TopicMember("_value", "System.Int32", "/test/value", 10f, "")
            });
            Assert.DoesNotContain("IFoxgloveLogConditionSource", unconditional, StringComparison.Ordinal);

            var modelMember = new TerunGenerationMember("CondTest", "ModelSource", "_value", "field", "System.Int32", "System.Int32", "int32", true, false, string.Empty, "/test/model", 10f, "", (int)TerunPolicy.FixedRate, 0f, "Reflection", 0, "", onlyIf: "Enabled");
            Assert.Equal("Enabled", modelMember.ToTopicMember().OnlyIf);

            var sourceGenerated = GeneratedTerunSource(RunGenerator(new FoxgloveLogSourceGenerator(), ConditionFixtureSource(), "CondSourceGen"));
            var dllPath = Path.Combine(FindRepoRoot(), AnalyzerDllRelativePath);
            var dllAssembly = Assembly.Load(File.ReadAllBytes(Path.GetFullPath(dllPath)));
            var dllGenerator = (IIncrementalGenerator)Activator.CreateInstance(dllAssembly.GetType("Unity.FoxgloveSDK.SourceGenerators.FoxgloveLogSourceGenerator"));
            var checkedInGenerated = GeneratedTerunSource(RunGenerator(dllGenerator, ConditionFixtureSource(), "CondCheckedInDll"));
            Assert.True(IsRuntimeGated(sourceGenerated));
            Assert.True(IsRuntimeGated(checkedInGenerated));

            var invalidDiags = RunGeneratorDiagnostics("using Terun; namespace BadCond { public partial class Probe { [Terun(\"/debug/bad\", Hz = 15, OnlyIf = \"not valid\")] public int value; } }");
            Assert.Contains(invalidDiags, d => d.Id == "TERUN015");
            Assert.DoesNotContain(invalidDiags, d => d.Id == "TERUN016");

            var runtimeSource = FoxgloveSourceEmitter.EmitClass("CondRuntime", "RuntimeConditionSource", new List<FoxgloveSourceEmitter.TopicMember>
            {
                new FoxgloveSourceEmitter.TopicMember("conditionalPosition", "UnityEngine.Vector3", "/debug/conditional_position", 15f, "", policy: (int)TerunPolicy.FixedRate, tolerance: 0f, onlyIf: "telemetryEnabled", typeShape: TerunReflectionTypeShapeBuilder.Build(typeof(UnityEngine.Vector3))),
                new FoxgloveSourceEmitter.TopicMember("conditionalHealth", "System.Int32", "/debug/conditional_health", 15f, "", policy: (int)TerunPolicy.FixedRate, tolerance: 0f, onlyIf: "healthPublishingEnabled")
            });
            var compiled = CompileRuntimeConditionFixture(runtimeSource);
            var sourceType = compiled.GetType("CondRuntime.RuntimeConditionSource");
            var iface = compiled.GetType("Unity.FoxgloveSDK.Components.IFoxgloveLogConditionSource");
            var instance = Activator.CreateInstance(sourceType);
            var telField = sourceType.GetField("telemetryEnabled");
            var healthField = sourceType.GetField("healthPublishingEnabled");
            var canPublish = iface.GetMethod("FoxgloveLog_CanPublish");

            using (var transport = new CaptureTransport())
            using (var session = new FoxgloveSession("cond", transport, schemaRegistry: new DefaultSchemaRegistry()))
            {
                session.RegisterChannel(new AdvertiseChannel { Id = 1410, Topic = "/debug/conditional_position", Encoding = "json", SchemaName = "", Schema = "" });
                session.RegisterChannel(new AdvertiseChannel { Id = 1411, Topic = "/debug/conditional_health", Encoding = "json", SchemaName = "", Schema = "" });
                transport.SimulateText(1, JsonConvert.SerializeObject(new SubscribeMessage { Subscriptions = new List<Subscription> { new Subscription { Id = 10, ChannelId = 1410 }, new Subscription { Id = 11, ChannelId = 1411 } } }));
                Assert.Contains(transport.BroadcastTexts, t => t.Contains("\"op\":\"advertise\"", StringComparison.Ordinal) && t.Contains("/debug/conditional_position", StringComparison.Ordinal));

                var expected = 0;
                for (var cycle = 0; cycle < 3; cycle++)
                {
                    telField.SetValue(instance, true);
                    healthField.SetValue(instance, true);
                    if ((bool)canPublish.Invoke(instance, new object[] { 0 })) { session.PublishJson(1410, new Dictionary<string, object> { ["v"] = 1 }, (ulong)(cycle * 4 + 1)); expected++; }
                    if ((bool)canPublish.Invoke(instance, new object[] { 1 })) { session.PublishJson(1411, new Dictionary<string, object> { ["v"] = 1 }, (ulong)(cycle * 4 + 2)); expected++; }
                    Assert.Equal(expected, transport.SentBinaries.Count);

                    telField.SetValue(instance, false);
                    healthField.SetValue(instance, false);
                    if ((bool)canPublish.Invoke(instance, new object[] { 0 })) { session.PublishJson(1410, new Dictionary<string, object> { ["v"] = 2 }, (ulong)(cycle * 4 + 3)); expected++; }
                    if ((bool)canPublish.Invoke(instance, new object[] { 1 })) { session.PublishJson(1411, new Dictionary<string, object> { ["v"] = 2 }, (ulong)(cycle * 4 + 4)); expected++; }
                    Assert.Equal(expected, transport.SentBinaries.Count);
                }
            }
        }

        private static TerunTopicContract BusContract(string topic, TerunTopicWriterPolicy writerPolicy)
            => new TerunTopicContract(topic, "Demo.Value", "json", "int32", "demo-value-v1", TerunTopicVisibility.Exported, writerPolicy);

        private static bool IsRuntimeGated(string source)
            => source.Contains("IFoxgloveLogConditionSource", StringComparison.Ordinal)
               && source.Contains("FoxgloveLog_CanPublish(int topicIndex)", StringComparison.Ordinal)
               && source.Contains("telemetryEnabled", StringComparison.Ordinal)
               && source.Contains("healthPublishingEnabled", StringComparison.Ordinal);

        private static IReadOnlyList<GeneratedSourceResult> RunGenerator(IIncrementalGenerator generator, string source, string assemblyName)
        {
            var compilation = CSharpCompilation.Create(assemblyName, new[] { CSharpSyntaxTree.ParseText(source, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9)) }, References(), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            GeneratorDriver driver = CSharpGeneratorDriver.Create(new ISourceGenerator[] { generator.AsSourceGenerator() }, parseOptions: CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9));
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out var diagnostics);
            Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
            return driver.GetRunResult().Results.SelectMany(r => r.GeneratedSources).ToList();
        }

        private static IReadOnlyList<Diagnostic> RunGeneratorDiagnostics(string source)
        {
            var compilation = CSharpCompilation.Create("InvalidCondFixture", new[] { CSharpSyntaxTree.ParseText(source, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9)) }, References(), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            GeneratorDriver driver = CSharpGeneratorDriver.Create(new ISourceGenerator[] { new FoxgloveLogSourceGenerator().AsSourceGenerator() }, parseOptions: CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9));
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out _);
            return driver.GetRunResult().Diagnostics;
        }

        private static Assembly CompileRuntimeConditionFixture(string generatedSource)
        {
            const string methodMarker = "bool IFoxgloveLogConditionSource.FoxgloveLog_CanPublish(int topicIndex)";
            var start = generatedSource.IndexOf(methodMarker, StringComparison.Ordinal);
            var bodyStart = generatedSource.IndexOf('{', start);
            var depth = 0; var end = -1;
            for (var i = bodyStart; i < generatedSource.Length; i++)
            {
                if (generatedSource[i] == '{') depth++;
                else if (generatedSource[i] == '}' && --depth == 0) { end = i + 1; break; }
            }
            var method = generatedSource.Substring(start, end - start);
            var stub = "namespace Unity.FoxgloveSDK.Components { public interface IFoxgloveLogConditionSource { bool FoxgloveLog_CanPublish(int topicIndex); } }";
            var impl = "using Unity.FoxgloveSDK.Components; namespace CondRuntime { public sealed class RuntimeConditionSource : IFoxgloveLogConditionSource { public bool telemetryEnabled = true; public bool healthPublishingEnabled = true; " + method + " } }";
            var compilation = CSharpCompilation.Create("CondRuntimeAsm", new[] { CSharpSyntaxTree.ParseText(stub), CSharpSyntaxTree.ParseText(impl) }, References().Where(r => !Path.GetFileName(r.Display).Equals("FoxgloveSdk.UnitTests.dll", StringComparison.OrdinalIgnoreCase)), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using (var ms = new MemoryStream())
            {
                var emit = compilation.Emit(ms);
                Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
                return Assembly.Load(ms.ToArray());
            }
        }

        private static string GeneratedTerunSource(IReadOnlyList<GeneratedSourceResult> sources)
            => sources.Single(s => s.HintName.EndsWith("_Terun.g.cs", StringComparison.Ordinal)).SourceText.ToString();

        private static MetadataReference[] References()
            => ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator).Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).Concat(new[] { MetadataReference.CreateFromFile(typeof(TerunAttribute).Assembly.Location) }).ToArray();

        private static string ConditionFixtureSource()
            => "using Terun; namespace UnityEngine { public struct Vector3 { public float x, y, z; } } namespace CondTest { public partial class Fixture { public bool telemetryEnabled = true; public bool healthPublishingEnabled = true; [Terun(\"/debug/conditional_position\", Hz = 15, OnlyIf = nameof(telemetryEnabled))] public UnityEngine.Vector3 conditionalPosition; [Terun(\"/debug/conditional_health\", Hz = 15, OnlyIf = nameof(healthPublishingEnabled))] public int conditionalHealth; } }";

        private static string FindRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (Directory.Exists(Path.Combine(dir, ".git")) || File.Exists(Path.Combine(dir, ".git")))
                    return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }
            throw new DirectoryNotFoundException("Repository root not found.");
        }

        private sealed class CaptureTransport : IFoxgloveTransport
        {
            public bool IsRunning => true;
            public readonly List<string> BroadcastTexts = new List<string>();
            public readonly List<byte[]> SentBinaries = new List<byte[]>();
            public event Action<uint> OnClientConnected;
            public event Action<uint> OnClientDisconnected;
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived;
            public void Start(string host, int port) { }
            public void Stop() { }
            public void Dispose() { }
            public void SendText(uint clientId, string json) { }
            public void BroadcastText(string json) => BroadcastTexts.Add(json);
            public void SendBinary(uint clientId, byte[] data) => SentBinaries.Add(data);
            public void BroadcastBinary(byte[] data) { }
            public void SimulateText(uint clientId, string json) => OnTextReceived?.Invoke(clientId, json);
        }
    }
}
