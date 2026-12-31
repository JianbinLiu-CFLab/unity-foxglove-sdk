// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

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
    [Trait("Domain", "Terun")]
    public sealed class TerunConditionalGateTests
    {
        private const string AnalyzerDllRelativePath = "Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/analyzers/dotnet/cs/FoxgloveLogSourceGenerator.dll";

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
            public event Action<uint> OnClientConnected { add { } remove { } }
            public event Action<uint> OnClientDisconnected { add { } remove { } }
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }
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
