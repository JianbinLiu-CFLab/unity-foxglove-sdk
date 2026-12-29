// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.Tests.Unit.Phase186
{
    public sealed class BridgeAcceptanceFlowTests : IDisposable
    {
        private const string RunId = "phase186h-flow-test";
        private const string Token = "p186h_flow";
        private const string Topic = "/terun/phase186/p186h_flow/duplex";
        private static readonly string TokenHash = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(Token))).ToLowerInvariant();
        private static readonly string Head = new string('a', 40);
        private static readonly string ExternalA = "phase186:" + TokenHash.Substring(0, 12) + ":7:external-a";
        private static readonly Lazy<byte[]> Compiled = new Lazy<byte[]>(CompileAcceptance);

        private readonly string _root = Directory.CreateTempSubdirectory("bridge-acceptance-").FullName;
        private readonly Assembly _assembly = Assembly.Load(Compiled.Value);
        private readonly dynamic _component;
        private readonly List<string> _log;

        public BridgeAcceptanceFlowTests()
        {
            _component = Activator.CreateInstance(
                _assembly.GetType("Unity2Foxglove.ManualAcceptance.Phase186Ros2BridgeAcceptance", true));
            _log = (List<string>)_assembly.GetType("UnityEngine.Debug", true).GetField("Lines").GetValue(null);
        }

        private string Output => Path.Combine(_root, "build", "phase186", RunId);

        public void Dispose() => Directory.Delete(_root, recursive: true);

        [Fact]
        public void ManualRunPublishesLocalBAfterExternalAAndEmitsEvidenceBeforeLeavingPlayMode()
        {
            Start("manual-duplex", manual: true);

            Assert.Equal(
                new[] { "PHASE186_ACCEPTANCE_READY", "PHASE186_PUBLISHER_WARMUP", "PHASE186_ACCEPTANCE_PROGRESS" },
                Tick());
            Assert.Empty(Tick("phase186:000000000000:7:external-a"));
            Assert.Equal(new[] { "PHASE186_LOCAL_MUTATION", "PHASE186_ACCEPTANCE_PROGRESS" }, Tick(ExternalA));
            Assert.Equal(new[] { "PHASE186_ACCEPTANCE_PROGRESS" }, Tick());

            OpenExternalGate("manual-duplex");
            Assert.Equal(
                new[]
                {
                    "PHASE186_EXTERNAL_GATE_READY", "PHASE186_MANUAL_COMPLETE",
                    "PHASE186_ACCEPTANCE_EVIDENCE", "EXIT_PLAYMODE"
                },
                Tick());
            Assert.Empty(Tick(ExternalA));
        }

        [Fact]
        public void AutomaticRunPassesOnceAndItsProgressLineLeavesOutTheRunSecrets()
        {
            Start("duplex", manual: false);

            Tick();
            Assert.Equal(
                "PHASE186_ACCEPTANCE_PROGRESS run=" + RunId + " case=duplex ready=true external=false"
                + " generated=false caseSpecific=true connected=true publish=Ready subscribe=Ready"
                + " received=0 applied=0 diagnostic=",
                _log.Last());
            Assert.Equal(new[] { "PHASE186_LOCAL_MUTATION" }, Tick(ExternalA));

            OpenExternalGate("duplex");
            Assert.Equal(
                new[]
                {
                    "PHASE186_EXTERNAL_GATE_READY", "PHASE186_ACCEPTANCE_PROGRESS",
                    "PHASE186_ACCEPTANCE_PASS", "PHASE186_ACCEPTANCE_EVIDENCE"
                },
                Tick());
            Assert.Empty(Tick(ExternalA));
        }

        [Fact]
        public void RunWithForeignGeneratedIdentityFailsClosedAndNamesThatIdentity()
        {
            var foreignHead = new string('b', 40);

            Start("duplex", manual: false, generatedHead: foreignHead);

            Assert.StartsWith(
                "PHASE186_ACCEPTANCE_CONTEXT_FAIL run=" + RunId + " case=duplex tokenHash=" + TokenHash
                + " head=" + foreignHead + " reason=",
                Assert.Single(_log));
            Assert.Empty(Tick(ExternalA));
        }

        [Fact]
        public void TopicAuthorityIsTheCurrentRunPrefix()
        {
            Configure("duplex", false, "/terun/phase186/p186h_flow/phase181");

            Assert.Throws<ArgumentException>(() => Configure("duplex", false, "/terun/phase184/p186h_flow"));
        }

        [Fact]
        public void ManualPointerLoadsOnlyTheUnchangedConfigurationOfTheCurrentRun()
        {
            var project = Path.Combine(_root, "Unity2Foxglove");
            var pointer = Path.Combine(project, "Library", "Phase186Acceptance", "current-run.json");
            var elsewhere = Path.Combine(_root, "current-run.json");
            var authority = Path.Combine(Output, "run-config.json");
            Directory.CreateDirectory(Path.GetDirectoryName(pointer));
            Directory.CreateDirectory(Output);
            _assembly.GetType("UnityEngine.Application", true).GetField("dataPath")
                .SetValue(null, Path.Combine(project, "Assets"));
            _assembly.GetType("Unity.FoxgloveSDK.Editor.FoxgloveEditorProcessRunner", true).GetField("Stdout")
                .SetValue(null, Head + "\n");
            var load = _assembly.GetType("Unity2Foxglove.RunConfigurationAccess", true)
                .GetMethod("LoadManualPointer").CreateDelegate<Func<string, string[]>>();

            var valid = RunConfiguration(project, "/terun/phase186/" + Token + "/phase181");
            foreach (var path in new[] { pointer, elsewhere, authority })
                File.WriteAllText(path, valid);
            Assert.Equal(new[] { "/terun/phase186/" + Token + "/phase181" }, load(pointer));
            Assert.Throws<InvalidDataException>(() => load(elsewhere));

            File.WriteAllText(pointer, valid + " ");
            Assert.Throws<InvalidDataException>(() => load(pointer));

            var foreign = RunConfiguration(project, "/terun/phase186/p186h_other/duplex");
            File.WriteAllText(pointer, foreign);
            File.WriteAllText(authority, foreign);
            Assert.Throws<InvalidDataException>(() => load(pointer));
        }

        private void Start(string caseId, bool manual, string generatedHead = null)
        {
            Configure(caseId, manual, Topic);
            _component.GeneratedHead = generatedHead ?? Head;
            _component.TestEnable();
        }

        private void Configure(string caseId, bool manual, string topic)
        {
            _component.ConfigureTestScene();
            _component.ConfigureForRun(
                RunId, caseId, TokenHash, Head, new[] { topic }, manual, 0, Output,
                Path.Combine(Output, "unity-external-gate.json"),
                Path.Combine(Output, "unity-exercise-gate.json"));
        }

        private string[] Tick(string message = null)
        {
            var before = _log.Count;
            _component.NextMessage = message;
            _component.TestUpdate();
            return _log.Skip(before).Select(line => line.Split(' ')[0]).ToArray();
        }

        private void OpenExternalGate(string caseId)
        {
            Directory.CreateDirectory(Output);
            File.WriteAllText(
                Path.Combine(Output, "unity-external-gate.json"),
                new JObject
                {
                    ["schemaVersion"] = 1,
                    ["runId"] = RunId,
                    ["caseId"] = caseId,
                    ["tokenHash"] = TokenHash,
                    ["head"] = Head,
                    ["ready"] = true
                }.ToString());
            _assembly.GetType("UnityEngine.Time", true).GetField("realtimeSinceStartup").SetValue(null, 60f);
        }

        private string RunConfiguration(string project, string topic)
            => new JObject
            {
                ["schemaVersion"] = 3,
                ["runId"] = RunId,
                ["token"] = Token,
                ["tokenHash"] = TokenHash,
                ["caseId"] = "manual-duplex",
                ["rowId"] = "row",
                ["runtimeRowId"] = "row",
                ["distro"] = "jazzy",
                ["rmw"] = "rmw_fastrtps_cpp",
                ["manual"] = true,
                ["head"] = Head,
                ["repository"] = _root,
                ["projectPath"] = project,
                ["outputRoot"] = Output,
                ["bridgeHost"] = "127.0.0.1",
                ["bridgePort"] = 9091,
                ["foxgloveHost"] = "127.0.0.1",
                ["foxglovePort"] = 8765,
                ["domainId"] = 0,
                ["interfaceType"] = "terun_interfaces_v1/msg/SampleCustomStateE57FAE86F8FEEnvelope",
                ["interfaceDigest"] = (string)_component.GetType().GetField("InterfaceDigest").GetValue(null),
                ["topics"] = new JArray(topic),
                ["requiredActors"] = new JArray(),
                ["unityLog"] = Path.Combine(Output, "unity.log"),
                ["externalGate"] = Path.Combine(Output, "unity-external-gate.json"),
                ["exerciseGate"] = Path.Combine(Output, "unity-exercise-gate.json"),
                ["createdAt"] = DateTimeOffset.UtcNow.ToString("O")
            }.ToString();

        private static byte[] CompileAcceptance()
        {
            const string scripts = "Unity2Foxglove/Assets/Scripts/ManualAcceptance/";
            const string component = scripts + "Decomposed/Phase186Ros2BridgeAcceptance/";
            var options = new CSharpParseOptions(LanguageVersion.CSharp9, preprocessorSymbols: new[] { "UNITY_EDITOR" });
            var trees = new[]
            {
                scripts + "Phase186Ros2BridgeAcceptance.cs",
                scripts + "Phase186ManualInteractionState.cs",
                component + "LifecycleAndProgress.cs",
                component + "EvidenceAndGates.cs",
                component + "ValidationAndUi.cs",
                "Unity2Foxglove/Assets/Editor/ManualAcceptance/Decomposed/Phase186BatchModeRos2BridgeProbe/"
                + "Phase186RunConfiguration.cs"
            }.Select(relative =>
            {
                var path = RoslynNegativeContractAssert.ResolveRepositoryFile(relative);
                using var stream = File.OpenRead(path);
                return CSharpSyntaxTree.ParseText(SourceText.From(stream, Encoding.UTF8), options, path);
            }).Append(CSharpSyntaxTree.ParseText(Surroundings, options));
            var compilation = CSharpCompilation.Create(
                "bridge_acceptance_" + Guid.NewGuid().ToString("N"),
                trees,
                ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                    .Split(Path.PathSeparator)
                    .Where(reference => !string.IsNullOrWhiteSpace(reference))
                    .Append(typeof(TerunAttribute).Assembly.Location)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Select(reference => MetadataReference.CreateFromFile(reference)),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            using var assembly = new MemoryStream();
            var emitted = compilation.Emit(assembly);
            Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)));
            return assembly.ToArray();
        }

        private const string Surroundings = @"
namespace UnityEngine
{
    public class Object { public static T FindFirstObjectByType<T>() where T : Object => null; }
    public class Component : Object
    {
        public T GetComponent<T>() where T : Component => null;
        public Component GetComponent(System.Type type) => null;
    }
    public class Behaviour : Component { public bool enabled { get; set; } }
    public class MonoBehaviour : Behaviour { }
    public sealed class DisallowMultipleComponent : System.Attribute { }
    public sealed class DefaultExecutionOrder : System.Attribute { public DefaultExecutionOrder(int order) { } }
    public sealed class AddComponentMenu : System.Attribute { public AddComponentMenu(string name) { } }
    public sealed class SerializeField : System.Attribute { }
    public sealed class HeaderAttribute : System.Attribute { public HeaderAttribute(string header) { } }
    public sealed class RangeAttribute : System.Attribute { public RangeAttribute(float min, float max) { } }
    public static class Time { public static float realtimeSinceStartup = 1f; }
    public static class Mathf { public static int Clamp(int value, int min, int max) => System.Math.Clamp(value, min, max); }
    public static class Application { public static bool isBatchMode = true; public static string dataPath; }
    public static class Debug
    {
        public static readonly System.Collections.Generic.List<string> Lines = new System.Collections.Generic.List<string>();
        public static void Log(object message) => Lines.Add((string)message);
        public static void LogError(object message) => Lines.Add((string)message);
    }
    public struct Rect { public Rect(float x, float y, float width, float height) { } }
    public static class GUI
    {
        public static bool enabled { get; set; }
        public static void Box(Rect position, string text) { }
        public static void Label(Rect position, string text) { }
        public static bool Button(Rect position, string text) => false;
    }
}
namespace UnityEditor
{
    public static class EditorApplication { public static void ExitPlaymode() => UnityEngine.Debug.Log(""EXIT_PLAYMODE""); }
}
namespace UnityEditor.SceneManagement { }
namespace Unity.FoxgloveSDK.Editor
{
    public sealed class FoxgloveEditorTextProcessResult
    {
        public int ExitCode; public bool TimedOut; public string Stdout; public string Stderr;
    }
    public static class FoxgloveEditorProcessRunner
    {
        public static string Stdout;
        public static FoxgloveEditorTextProcessResult Run(System.Diagnostics.ProcessStartInfo start, int timeoutMs)
            => new FoxgloveEditorTextProcessResult { Stdout = Stdout, Stderr = string.Empty };
    }
}
namespace Unity.FoxgloveSDK.Components
{
    public sealed class FoxgloveManager : UnityEngine.MonoBehaviour
    {
        public System.Collections.Generic.IReadOnlyList<TerunTransportStatusSnapshot> CaptureTerunTransportStatuses()
            => new[]
            {
                new TerunTransportStatusSnapshot(
                    new TerunTransportId(Unity2Foxglove.Ros2Bridge.Ros2BridgeTransportProvider.ProviderId),
                    1,
                    new TerunTransportDirectionStatus(
                        TerunTransportDirection.Publish, true, TerunTransportObservedState.Ready, 1, 1, 0),
                    new TerunTransportDirectionStatus(
                        TerunTransportDirection.Subscribe, true, TerunTransportObservedState.Ready, 1, 1, 0))
            };
    }
}
namespace Unity2Foxglove.Ros2Bridge
{
    public sealed class Ros2BridgeTransportProvider : UnityEngine.MonoBehaviour
    {
        public const string ProviderId = ""unity2foxglove.ros2bridge"";
        public Ros2BridgeStatsSnapshot GetStatsSnapshot()
            => new Ros2BridgeStatsSnapshot(true, true, false, 0, 1, 0, 0, string.Empty, 0, 0);
    }
}
namespace Unity2Foxglove
{
    public static class RunConfigurationAccess
    {
        public static string[] LoadManualPointer(string path) => Phase186RunConfiguration.LoadManualPointer(path).Topics;
    }
}
namespace Unity2Foxglove.ManualAcceptance
{
    public sealed partial class Phase186Ros2BridgeAcceptance
    {
        public string GeneratedHead;
        public string NextMessage;

        public void ConfigureTestScene() => ConfigureSceneReferences(
            new Unity.FoxgloveSDK.Components.FoxgloveManager(),
            new Unity2Foxglove.Ros2Bridge.Ros2BridgeTransportProvider());
        public void TestEnable() => OnEnable();
        public void TestUpdate() => Update();

        partial void Phase186Generated_Describe(ref GeneratedRunIdentity identity)
        {
            identity.Present = true;
            identity.RunId = RunId;
            identity.CaseId = CaseId;
            identity.TokenHash = TokenHash;
            identity.Head = GeneratedHead;
            identity.InterfaceDigest = InterfaceDigest;
            identity.Topics = _topics;
            identity.ContractKinds = new[] { ""standard-duplex"" };
        }

        partial void Phase186Generated_Tick(ref GeneratedEvidence evidence)
        {
            evidence.Generated = true;
            evidence.CanComplete = evidence.LocalMutations > 0;
            if (NextMessage == null)
                return;
            evidence.Received++;
            evidence.Applied++;
            evidence.LastStandardMessage = NextMessage;
        }

        partial void Phase186Generated_PublishLocalMutation(ref GeneratedEvidence evidence, ref bool published)
        {
            evidence.LocalMutations++;
            published = true;
        }
    }
}";
    }
}
