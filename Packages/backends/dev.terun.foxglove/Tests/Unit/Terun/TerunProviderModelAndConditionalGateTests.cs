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
using Microsoft.CodeAnalysis.CSharp.Syntax;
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
        private const string AnalyzerDllRelativePath = "Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/analyzers/dotnet/cs/FoxgloveLogSourceGenerator.dll";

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

            var systemDefault = new TerunDeliveryPolicy(TerunDeliveryReliability.SystemDefault, TerunDeliveryDurability.SystemDefault, TerunDeliveryHistory.SystemDefault, 0);
            Assert.Equal(TerunDeliveryReliability.SystemDefault, systemDefault.Reliability);
            Assert.Equal(TerunDeliveryDurability.SystemDefault, systemDefault.Durability);
            Assert.Equal(TerunDeliveryHistory.SystemDefault, systemDefault.History);
            var explicitPolicy = new TerunDeliveryPolicy(TerunDeliveryReliability.BestEffort, TerunDeliveryDurability.TransientLocal, TerunDeliveryHistory.KeepAll, 0);
            Assert.Equal(TerunDeliveryReliability.BestEffort, explicitPolicy.Reliability);
            Assert.Equal(TerunDeliveryDurability.TransientLocal, explicitPolicy.Durability);
            Assert.Equal(TerunDeliveryHistory.KeepAll, explicitPolicy.History);
            Assert.Equal(TerunDeliveryReliability.ProviderDefault, TerunDeliveryPolicy.ProviderDefault.Reliability);
            Assert.Equal(TerunDeliveryDurability.ProviderDefault, TerunDeliveryPolicy.ProviderDefault.Durability);
            Assert.Equal(TerunDeliveryHistory.ProviderDefault, TerunDeliveryPolicy.ProviderDefault.History);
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
            Assert.True(bus.IsRegistered(multi, "writer.a"));
            Assert.True(bus.IsRegistered(multi, "writer.b"));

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

            VerifyConditionMatrix(sourceGenerated, "CondRuntimeSourceGen");
            VerifyConditionMatrix(checkedInGenerated, "CondRuntimeCheckedInDll");
        }

        private static void VerifyConditionMatrix(string generatedSource, string assemblyName)
        {
            var compiled = CompileRuntimeConditionFixture(generatedSource, assemblyName);
            var sourceType = compiled.GetType("CondTest.Fixture");
            var sourceIface = compiled.GetType("Unity.FoxgloveSDK.Components.IFoxgloveLogSource");
            var iface = compiled.GetType("Unity.FoxgloveSDK.Components.IFoxgloveLogConditionSource");
            var topicInfoType = compiled.GetType("Unity.FoxgloveSDK.Components.FoxgloveLogTopicInfo");
            Assert.NotNull(sourceType);
            Assert.NotNull(sourceIface);
            Assert.NotNull(iface);
            Assert.NotNull(topicInfoType);
            var instance = Activator.CreateInstance(sourceType);
            var telField = sourceType.GetField("telemetryEnabled");
            var healthField = sourceType.GetField("healthPublishingEnabled");
            var canPublish = iface.GetMethod("FoxgloveLog_CanPublish");
            var topicCount = (int)sourceIface.GetProperty("FoxgloveLog_TopicCount").GetValue(instance);
            var getTopic = sourceIface.GetMethod("FoxgloveLog_GetTopic");
            var topicProp = topicInfoType.GetProperty("Topic");
            var topicIndices = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < topicCount; i++)
            {
                var info = getTopic.Invoke(instance, new object[] { i });
                topicIndices[(string)topicProp.GetValue(info)] = i;
            }
            Assert.Equal(2, topicIndices.Count);
            Assert.True(topicIndices.TryGetValue("/debug/conditional_position", out var posIndex));
            Assert.True(topicIndices.TryGetValue("/debug/conditional_health", out var healthIndex));
            Assert.NotEqual(posIndex, healthIndex);

            using (var transport = new CaptureTransport())
            using (var session = new FoxgloveSession("cond", transport, schemaRegistry: new DefaultSchemaRegistry()))
            {
                session.RegisterChannel(new AdvertiseChannel { Id = 1410, Topic = "/debug/conditional_position", Encoding = "json", SchemaName = "", Schema = "" });
                session.RegisterChannel(new AdvertiseChannel { Id = 1411, Topic = "/debug/conditional_health", Encoding = "json", SchemaName = "", Schema = "" });
                transport.SimulateText(1, JsonConvert.SerializeObject(new SubscribeMessage { Subscriptions = new List<Subscription> { new Subscription { Id = 10, ChannelId = 1410 }, new Subscription { Id = 11, ChannelId = 1411 } } }));
                Assert.Contains(transport.BroadcastTexts, t => t.Contains("\"op\":\"advertise\"", StringComparison.Ordinal) && t.Contains("/debug/conditional_position", StringComparison.Ordinal));

                var matrix = new (bool Tel, bool Health, uint[] ExpectedSubs)[]
                {
                    (true, true, new uint[] { 10, 11 }),
                    (true, false, new uint[] { 10 }),
                    (false, true, new uint[] { 11 }),
                    (false, false, Array.Empty<uint>())
                };
                ulong ts = 1;
                foreach (var row in matrix)
                {
                    transport.SentBinaries.Clear();
                    telField.SetValue(instance, row.Tel);
                    healthField.SetValue(instance, row.Health);
                    if ((bool)canPublish.Invoke(instance, new object[] { posIndex }))
                        session.PublishJson(1410, new Dictionary<string, object> { ["v"] = 1 }, ts++);
                    if ((bool)canPublish.Invoke(instance, new object[] { healthIndex }))
                        session.PublishJson(1411, new Dictionary<string, object> { ["v"] = 1 }, ts++);

                    var actualSubs = transport.SentBinaries.Select(b => BinaryEncoding.ReadU32LE(b, 1)).ToArray();
                    Assert.Equal(row.ExpectedSubs, actualSubs);
                }
            }
        }

        private static TerunTopicContract BusContract(string topic, TerunTopicWriterPolicy writerPolicy)
            => new TerunTopicContract(topic, "Demo.Value", "json", "int32", "demo-value-v1", TerunTopicVisibility.Exported, writerPolicy);

        private static bool IsRuntimeGated(string source)
            => source.Contains("IFoxgloveLogConditionSource", StringComparison.Ordinal)
               && source.Contains("FoxgloveLog_CanPublish(int topicIndex)", StringComparison.Ordinal)
               && ((SwitchCaseContains(source, 0, "healthPublishingEnabled") && SwitchCaseContains(source, 1, "telemetryEnabled"))
                   || (SwitchCaseContains(source, 0, "telemetryEnabled") && SwitchCaseContains(source, 1, "healthPublishingEnabled")));

        private static bool SwitchCaseContains(string source, int caseIndex, string expected)
        {
            var methodStart = source.IndexOf("FoxgloveLog_CanPublish(int topicIndex)", StringComparison.Ordinal);
            if (methodStart < 0)
                return false;
            var caseMarker = "case " + caseIndex + ":";
            var start = source.IndexOf(caseMarker, methodStart, StringComparison.Ordinal);
            if (start < 0)
                return false;
            var end = source.Length;
            foreach (var marker in new[] { "case " + (caseIndex + 1) + ":", "default:" })
            {
                var candidate = source.IndexOf(marker, start + caseMarker.Length, StringComparison.Ordinal);
                if (candidate >= 0 && candidate < end)
                    end = candidate;
            }
            return source.IndexOf(expected, start, end - start, StringComparison.Ordinal) >= 0;
        }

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

        private static Assembly CompileRuntimeConditionFixture(string generatedSource, string assemblyName)
        {
            var root = CSharpSyntaxTree.ParseText(generatedSource).GetRoot();
            var topicCountProp = root.DescendantNodes()
                .OfType<PropertyDeclarationSyntax>()
                .Single(p => p.Identifier.ValueText == "FoxgloveLog_TopicCount")
                .ToFullString();
            var getTopicMethod = root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "FoxgloveLog_GetTopic")
                .ToFullString();
            var canPublishMethod = root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "FoxgloveLog_CanPublish")
                .ToFullString();

            const string stub =
                "namespace Terun { "
                + "public enum TerunPolicy { FixedRate = 1, Change = 2, Trigger = 4 } "
                + "public enum TerunFlow { Publish = 1, Subscribe = 2, PublishAndSubscribe = 3 } "
                + "public enum TerunEncoding { Protobuf = 1, JSON = 2, MessagePack = 3 } "
                + "public enum TerunDeliveryReliability { ProviderDefault = 0, Reliable = 1, BestEffort = 2, SystemDefault = 3 } "
                + "public enum TerunDeliveryDurability { ProviderDefault = 0, Volatile = 1, TransientLocal = 2, SystemDefault = 3 } "
                + "public enum TerunDeliveryHistory { ProviderDefault = 0, KeepLast = 1, KeepAll = 2, SystemDefault = 3 } "
                + "public readonly struct TerunDeliveryPolicy { public TerunDeliveryPolicy(TerunDeliveryReliability r, TerunDeliveryDurability d, TerunDeliveryHistory h, int depth) { } } "
                + "} "
                + "namespace Unity.FoxgloveSDK.Components { "
                + "using Terun; "
                + "public readonly struct FoxgloveLogTopicInfo { "
                + "public string Topic { get; } "
                + "public FoxgloveLogTopicInfo(string topic, float hz, TerunPolicy policy, float tolerance, TerunFlow flow, string[] publishTransportIds = null, string subscribeTransportId = null, TerunEncoding declaredEncoding = 0, bool hasExplicitEncoding = false, TerunDeliveryPolicy deliveryPolicy = default, bool hasExplicitDeliveryPolicy = false, bool hasExplicitHz = false) => Topic = topic; "
                + "} "
                + "public interface IFoxgloveLogSource { int FoxgloveLog_TopicCount { get; } FoxgloveLogTopicInfo FoxgloveLog_GetTopic(int index); } "
                + "public interface IFoxgloveLogConditionSource { bool FoxgloveLog_CanPublish(int topicIndex); } "
                + "}";
            var impl = "using Terun; using Unity.FoxgloveSDK.Components; namespace CondTest { public sealed class Fixture : IFoxgloveLogSource, IFoxgloveLogConditionSource { public bool telemetryEnabled = true; public bool healthPublishingEnabled = true; "
                + topicCountProp + "\n" + getTopicMethod + "\n" + canPublishMethod + " } }";
            var hostAssembly = Path.GetFullPath(typeof(TerunAttribute).Assembly.Location);
            var compilation = CSharpCompilation.Create(
                assemblyName,
                new[] { CSharpSyntaxTree.ParseText(stub), CSharpSyntaxTree.ParseText(impl) },
                References().Where(r => !string.Equals(Path.GetFullPath(r.Display), hostAssembly, StringComparison.OrdinalIgnoreCase)),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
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
