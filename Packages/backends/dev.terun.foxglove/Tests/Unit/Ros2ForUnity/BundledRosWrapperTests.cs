// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

using Unity.FoxgloveSDK.UnitTests.Harness;
namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    public sealed class BundledRosWrapperTests
    {
        private const string Scripts =
            "Packages/ros2/runtimes/dev.terun.ros2.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/";

        [Fact]
        public void JazzyAssemblyAndSensorStayPlatformAndPublisherBound()
        {
            using var asmdef = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(TestSources.RepoRoot,
                Scripts, "Unity2Foxglove.Ros2ForUnity.Runtime.JazzyWin64.asmdef")));
            Assert.Equal("Unity2Foxglove.Ros2ForUnity.Runtime", asmdef.RootElement.GetProperty("name").GetString());
            Assert.Equal(new[] { "Editor", "WindowsStandalone64" }, asmdef.RootElement
                .GetProperty("includePlatforms").EnumerateArray().Select(value => value.GetString()).Order());

            var sensor = WrapperTree("Sensor");
            var field = sensor.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "publishing"));
            Assert.True(field.Modifiers.Any(SyntaxKind.PublicKeyword));
            Assert.True(field.Declaration.Variables.Single().Initializer.Value.IsKind(SyntaxKind.FalseLiteralExpression));
            var awake = WrapperMethod(sensor, "Awake");
            var initialize = WrapperMethod(sensor, "CreateROSParticipants");
            var assignments = sensor.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Where(a => a.Left is IdentifierNameSyntax id && id.Identifier.ValueText == "publishing").ToArray();
            Assert.Contains(assignments, a => awake.Span.Contains(a.Span) && a.Right.IsKind(SyntaxKind.FalseLiteralExpression));
            var enable = Assert.Single(assignments, a => !a.Right.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.True(enable.Right.IsKind(SyntaxKind.TrueLiteralExpression));
            Assert.Same(initialize.Body, enable.Parent.Parent);
            var create = WrapperInvocation(initialize, "CreateSensorPublisher");
            var register = WrapperInvocation(initialize, "RegisterExecutable");
            Assert.True(create.Span.End < register.SpanStart && register.Span.End < enable.SpanStart);
            Assert.All(register.Ancestors().OfType<TryStatementSyntax>().First().Catches,
                clause => Assert.IsType<ThrowStatementSyntax>(clause.Block.Statements.Last()));
        }

        [Fact]
        public void JazzyRuntimeUsesMetadataBeforeClaimingStandaloneEnvironment()
        {
            var wrapper = WrapperTree("ROS2ForUnity");
            var lifecycle = WrapperTree("ROS2ForUnity.Lifecycle");
            var constructor = lifecycle.DescendantNodes().OfType<ConstructorDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "ROS2ForUnity" && !c.Modifiers.Any(SyntaxKind.StaticKeyword));
            var version = WrapperInvocation(constructor, "GetROSVersion");
            var local = version.Ancestors().OfType<VariableDeclaratorSyntax>().First().Identifier.ValueText;
            var support = WrapperInvocation(constructor, "CheckROSSupport");
            var integrity = WrapperInvocation(constructor, "CheckIntegrity");
            var owner = WrapperInvocation(constructor, "SetStandaloneRosDistro");
            Assert.True(WrapperInvocation(constructor, "LoadMetadata").Span.End < version.SpanStart);
            Assert.True(version.Span.End < support.SpanStart && support.Span.End < integrity.SpanStart
                && integrity.Span.End < owner.SpanStart);
            foreach (var call in new[] { support, owner })
                Assert.Equal(local, Assert.IsType<IdentifierNameSyntax>(call.ArgumentList.Arguments.Single().Expression).Identifier.ValueText);
            Assert.Contains(WrapperMethod(wrapper, "CheckIntegrity").DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => WrapperMatches(i, "GetMetadataValue(ros2csMetadata, \"/ros2cs/ros2\")"));
            Assert.Contains(WrapperInvocation(constructor, "SetEnvPathVariable").Ancestors().OfType<IfStatementSyntax>(),
                branch => WrapperMatches(branch.Condition, "!pathConfigured"));
            var dispose = WrapperMethod(lifecycle, "Dispose");
            Assert.True(WrapperMatches(WrapperInvocation(dispose, "SuppressFinalize"), "GC.SuppressFinalize(this)"));
            Assert.Empty(new[] { wrapper, lifecycle }.SelectMany(tree => tree.DescendantNodes()).OfType<DestructorDeclarationSyntax>());
        }

        [Fact]
        public void WindowsPluginPathAndMetadataUseIsolatedProcessInputs()
        {
            var wrapper = WrapperTree("ROS2ForUnity");
            var members = new[] { "SetEnvPathVariable", "GetMetadataValue", "LoadMetadata",
                "GetRos2ForUnityPath", "ComputeRos2ForUnityPath" }.Select(name => WrapperMethod(wrapper, name));
            var fields = wrapper.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Where(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText is
                    "ros2ForUnityAssetFolderName" or "unity2FoxgloveRuntimePackageName" or "ros2ForUnityPath" or "pathConfigured"));
            var host = SyntaxFactory.ParseCompilationUnit(WrapperHost);
            var type = host.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.ValueText == "Probe");
            var program = host.ReplaceNode(type, type.AddMembers(fields.Cast<MemberDeclarationSyntax>().Concat(members).ToArray()));
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator)
                .Where(path => !Path.GetFileName(path).StartsWith("Foxglove", StringComparison.OrdinalIgnoreCase)
                    && !Path.GetFileName(path).StartsWith("Unity", StringComparison.OrdinalIgnoreCase))
                .Select(path => MetadataReference.CreateFromFile(path));
            var compilation = CSharpCompilation.Create("RosWrapperProbe_" + Guid.NewGuid().ToString("N"),
                new[] { program.SyntaxTree }, references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var buffer = new MemoryStream();
            var emitted = compilation.Emit(buffer);
            Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
            var probe = Assembly.Load(buffer.ToArray()).GetType("Probe", true);
            var configure = probe.GetMethod("Configure").CreateDelegate<Func<string, (string, int, bool)>>();
            Assert.Equal(("Plugin", 1, true), configure(""));
            Assert.Equal(("bin; pLugIn ;end", 0, true), configure("bin; pLugIn ;end"));
            Assert.Equal(("Plugin;bin;Plugin2", 1, true), configure("bin;Plugin2"));
            var read = probe.GetMethod("Read").CreateDelegate<Func<string, string>>();
            Assert.Equal("jazzy", read("<ros2cs><ros2>jazzy</ros2></ros2cs>"));
            Assert.Contains("/ros2cs/ros2", Assert.Throws<InvalidOperationException>(() => read("<ros2cs/>")).Message);
            Assert.Throws<InvalidOperationException>(() => read(null));
            var load = probe.GetMethod("Load").CreateDelegate<Action<string>>();
            var root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N")));
            try
            {
                var assets = root.CreateSubdirectory("Ros2ForUnity");
                File.WriteAllText(Path.Combine(assets.FullName, "metadata_ros2cs.xml"), "<broken>");
                var failure = Assert.Throws<InvalidOperationException>(() => load(root.FullName));
                Assert.IsType<System.Xml.XmlException>(failure.InnerException);
                Assert.Contains("metadata", failure.Message);
            }
            finally { root.Delete(true); }
        }

        [Theory]
        [InlineData("ROS2UnityComponent", "Shutdown")]
        [InlineData("ROS2UnityCore", "Dispose")]
        public void ExecutorStopsBeforeOwnerDetachesAndTimeoutKeepsNodes(string type, string shutdown)
        {
            var root = WrapperTree(type);
            var start = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(i => WrapperMatches(i, "executor.Start()"));
            Assert.Empty(start.Ancestors().OfType<LockStatementSyntax>());
            var lifecycle = Assert.Single(root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                node => node.Type is IdentifierNameSyntax id && id.Identifier.ValueText == "ROS2ExecutorLifecycle");
            Assert.True(WrapperMatches(Assert.IsType<AssignmentExpressionSyntax>(lifecycle.Parent).Left, "executor"));
            if (type == "ROS2UnityCore")
            {
                Assert.Same(lifecycle.Ancestors().OfType<ConstructorDeclarationSyntax>().Single(),
                    start.Ancestors().OfType<ConstructorDeclarationSyntax>().Single());
                Assert.True(lifecycle.Span.End < start.SpanStart);
            }
            var method = WrapperMethod(root, shutdown);
            var stop = WrapperInvocation(method, "StopExecutor").Ancestors().OfType<VariableDeclaratorSyntax>().First();
            var sequence = stop.Ancestors().OfType<BlockSyntax>().First().Statements;
            var failure = Assert.Single(sequence.OfType<IfStatementSyntax>(),
                branch => WrapperMatches(branch.Condition, "!" + stop.Identifier.ValueText));
            Assert.True(stop.Span.End < failure.SpanStart);
            var failureBody = Assert.IsType<BlockSyntax>(failure.Statement);
            Assert.IsType<ReturnStatementSyntax>(failureBody.Statements.Last());
            Assert.NotNull(WrapperInvocation(failureBody, "QuarantineNodesAfterExecutorTimeout"));
            Assert.NotNull(WrapperInvocation(failureBody, "LogError"));
            var detach = WrapperInvocation(method, "TryDetachRuntimeState");
            Assert.True(failure.Span.End < detach.SpanStart);
            Assert.True(WrapperMatches(detach.ArgumentList.Arguments[0].Expression, stop.Identifier.ValueText));
            var release = WrapperInvocation(method, "DestroyROS2ForUnity");
            Assert.True(detach.Span.End < release.SpanStart);
            var quarantine = WrapperMethod(root, "QuarantineNodesAfterExecutorTimeout");
            var blocked = WrapperInvocation(quarantine, "TryEnter").Ancestors().OfType<IfStatementSyntax>().First();
            Assert.NotNull(WrapperInvocation(blocked, "LogError"));
            Assert.IsType<ReturnStatementSyntax>(Assert.IsType<BlockSyntax>(blocked.Statement).Statements.Last());
            var update = Assert.Single(quarantine.DescendantNodes().OfType<AssignmentExpressionSyntax>());
            Assert.True(WrapperMatches(update, "cachedOk = false"));
            Assert.DoesNotContain(quarantine.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                access => access.Name.Identifier.ValueText == "Clear");
        }

        [Fact]
        public void ComponentConstructionAndExecutorSnapshotsRespectAvailability()
        {
            var component = WrapperTree("ROS2UnityComponent");
            var type = component.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "ROS2UnityComponent");
            Assert.Contains(type.AttributeLists.SelectMany(list => list.Attributes),
                a => a.Name is IdentifierNameSyntax id && id.Identifier.ValueText == "DisallowMultipleComponent");
            var ok = WrapperMethod(type, "Ok");
            var fast = Assert.Single(ok.DescendantNodes().OfType<IfStatementSyntax>(),
                branch => WrapperMatches(branch.Condition, "initialized && cachedOk && nodes != null && ros2forUnity != null"));
            Assert.True(Assert.IsType<ReturnStatementSyntax>(fast.Statement).Expression.IsKind(SyntaxKind.TrueLiteralExpression));
            var test = ok.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Single(a => WrapperMatches(a, "needsConstruct = ros2forUnity == null"));
            var lazy = WrapperInvocation(ok, "LazyConstruct");
            Assert.Contains(lazy.Ancestors().OfType<IfStatementSyntax>(), i => WrapperMatches(i.Condition, "needsConstruct"));
            var refresh = ok.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Single(a => WrapperMatches(a, "cachedOk = ros2forUnity.Ok()"));
            Assert.True(test.Span.End < lazy.SpanStart && lazy.Span.End < refresh.SpanStart);
            var snapshot = WrapperMethod(type, "CaptureSnapshot");
            var ready = snapshot.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == "canRun");
            Assert.True(WrapperMatches(ready.Initializer.Value,
                "!disposed && ros2forUnity != null && nodes != null && executableActions != null && ros2csNodes != null && ros2forUnity.Ok()"));
            Assert.Contains(snapshot.DescendantNodes().OfType<AssignmentExpressionSyntax>(), a => WrapperMatches(a, "cachedOk = canRun"));
            var unavailable = snapshot.DescendantNodes().OfType<IfStatementSyntax>().Single(i => WrapperMatches(i.Condition, "!canRun"));
            Assert.Contains(unavailable.Statement.DescendantNodes().OfType<ReturnStatementSyntax>(),
                ret => ret.Expression.IsKind(SyntaxKind.NullLiteralExpression));
        }

        [Theory]
        [InlineData("jazzy")]
        [InlineData("humble")]
        [InlineData("lyrical")]
        public void NodeReleaseClaimsBothResourcesUnderTheDisposalGuard(string distro)
        {
            var node = WrapperTree("ROS2Node", distro);
            var flags = node.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "disposed"));
            Assert.True(flags.Modifiers.Any(SyntaxKind.VolatileKeyword));
            var method = WrapperMethod(node, "TryRelease");
            var snapshot = method.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Single(a => WrapperMatches(a, "nodeToDispose = node"));
            var gate = snapshot.Ancestors().OfType<LockStatementSyntax>().First();
            Assert.True(WrapperMatches(gate.Expression, "mutex"));
            Assert.Contains(gate.DescendantNodes().OfType<AssignmentExpressionSyntax>(), a => WrapperMatches(a, "clockToDispose = clock"));
            var guard = gate.DescendantNodes().OfType<IfStatementSyntax>().Single(i => WrapperMatches(i.Condition, "disposed"));
            Assert.IsType<ReturnStatementSyntax>(guard.Statement);
            Assert.True(guard.Span.End < snapshot.SpanStart);
            var property = node.DescendantNodes().OfType<PropertyDeclarationSyntax>().Single(p => p.Identifier.ValueText == "IsDisposed");
            Assert.Contains(property.DescendantNodes().OfType<LockStatementSyntax>(), l => WrapperMatches(l.Expression, "mutex"));
            var stamp = WrapperMethod(node, "TryUpdateROSTimestamp");
            Assert.Contains(stamp.DescendantNodes().OfType<IfStatementSyntax>(),
                i => WrapperMatches(i.Condition, "disposed || clock == null") &&
                    i.Ancestors().OfType<LockStatementSyntax>().Any(l => WrapperMatches(l.Expression, "mutex")));
        }

        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void CreateSensorPublisherMapsSensorDataQosProfileAcrossAllBundledDistros(string distro)
        {
            var node = WrapperTree("ROS2Node", distro);
            var createSensor = WrapperMethod(node, "CreateSensorPublisher");
            var host = SyntaxFactory.ParseCompilationUnit(SensorQosProbeHost);
            var probeType = host.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "SensorQosProbe");
            var program = host.ReplaceNode(probeType, probeType.AddMembers(createSensor));
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator)
                .Where(path => !Path.GetFileName(path).StartsWith("Foxglove", StringComparison.OrdinalIgnoreCase)
                    && !Path.GetFileName(path).StartsWith("Unity", StringComparison.OrdinalIgnoreCase))
                .Select(path => MetadataReference.CreateFromFile(path));
            var compilation = CSharpCompilation.Create("RosSensorQosProbe_" + distro + "_" + Guid.NewGuid().ToString("N"),
                new[] { program.SyntaxTree }, references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var buffer = new MemoryStream();
            var emitted = compilation.Emit(buffer);
            Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
            var exercise = Assembly.Load(buffer.ToArray()).GetType("SensorQosProbe", true)
                .GetMethod("Exercise").CreateDelegate<Func<string, (string, string, bool)>>();
            var (topic, preset, disposed) = exercise("/sensor/imu");
            Assert.Equal("/sensor/imu", topic);
            Assert.Equal("SENSOR_DATA", preset);
            Assert.True(disposed);
        }

        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void SensorFrameNameCacheInvalidatesAndCoreOkAndSnapshotContractsHold(string distro)
        {
            var sensor = WrapperTree("Sensor", distro);
            var frameName = WrapperMethod(sensor, "frameName");
            var host = SyntaxFactory.ParseCompilationUnit(@"
                using System;
                public class SensorBase { public virtual string frameName() => """"; }
                public class SensorFrameProbe : SensorBase
                {
                    public string ownerAgentName;
                    public string frameID;
                    private string cachedOwnerAgentName;
                    private string cachedFrameID;
                    private string cachedFrameName;
                    public static string[] Exercise()
                    {
                        var p = new SensorFrameProbe { ownerAgentName = ""robotA"", frameID = ""lidar"" };
                        var first = p.frameName();
                        p.ownerAgentName = ""robotB"";
                        var second = p.frameName();
                        p.frameID = ""imu"";
                        var third = p.frameName();
                        p.ownerAgentName = """";
                        var fourth = p.frameName();
                        return new[] { first, second, third, fourth };
                    }
                }");
            var probeType = host.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.ValueText == "SensorFrameProbe");
            var program = host.ReplaceNode(probeType, probeType.AddMembers(frameName));
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator)
                .Where(path => !Path.GetFileName(path).StartsWith("Foxglove", StringComparison.OrdinalIgnoreCase)
                    && !Path.GetFileName(path).StartsWith("Unity", StringComparison.OrdinalIgnoreCase))
                .Select(path => MetadataReference.CreateFromFile(path));
            var compilation = CSharpCompilation.Create("RosSensorFrameProbe_" + distro + "_" + Guid.NewGuid().ToString("N"),
                new[] { program.SyntaxTree }, references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var buffer = new MemoryStream();
            var emitted = compilation.Emit(buffer);
            Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
            var exercise = Assembly.Load(buffer.ToArray()).GetType("SensorFrameProbe", true)
                .GetMethod("Exercise").CreateDelegate<Func<string[]>>();
            Assert.Equal(new[] { "robotA/lidar", "robotB/lidar", "robotB/imu", "imu" }, exercise());

            var core = WrapperTree("ROS2UnityCore", distro);
            var ok = WrapperMethod(core, "Ok");
            Assert.Contains(ok.DescendantNodes().OfType<IfStatementSyntax>(), b => WrapperMatches(b.Condition, "cachedOk"));
            Assert.Contains(ok.DescendantNodes().OfType<AssignmentExpressionSyntax>(), a => WrapperMatches(a, "cachedOk = ros2forUnity.Ok()"));
            Assert.Contains(WrapperMethod(core, "CaptureSnapshot").DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => WrapperMatches(a, "cachedOk = canRun"));

            foreach (var owner in new[] { "ROS2UnityComponent", "ROS2UnityCore" })
            {
                var capture = WrapperMethod(WrapperTree(owner, distro), "CaptureSnapshot");
                Assert.Contains(capture.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                    b => SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("snapshotVersion != collectionVersion")));
                Assert.Contains(capture.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("executableActions.ToArray()")));
                Assert.Contains(capture.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                    c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("new List<INode>(ros2csNodes)")));
                Assert.Contains(capture.DescendantNodes().OfType<ReturnStatementSyntax>(),
                    r => WrapperMatches(r.Expression, "cachedSnapshot"));
            }
        }

        private const string SensorQosProbeHost = @"
            using System;
            public enum QosPresetProfile { DEFAULT, SENSOR_DATA }
            public class Message {}
            public class SampleSensorMessage : Message {}
            public sealed class Publisher<T> where T : Message, new() {}
            public sealed class QualityOfServiceProfile : IDisposable
            {
                public QosPresetProfile Preset { get; }
                public bool Disposed { get; private set; }
                public QualityOfServiceProfile(QosPresetProfile preset) { Preset = preset; }
                public void Dispose() { Disposed = true; }
            }
            public class SensorQosProbe
            {
                private string _capturedTopic;
                private QualityOfServiceProfile _capturedQos;
                public Publisher<T> CreatePublisher<T>(string topicName, QualityOfServiceProfile qos = null) where T : Message, new()
                {
                    _capturedTopic = topicName;
                    _capturedQos = qos;
                    return new Publisher<T>();
                }
                public static (string, string, bool) Exercise(string topic)
                {
                    var probe = new SensorQosProbe();
                    probe.CreateSensorPublisher<SampleSensorMessage>(topic);
                    return (probe._capturedTopic, probe._capturedQos?.Preset.ToString(), probe._capturedQos?.Disposed == true);
                }
            }
            ";

        private const string WrapperHost = @"
            using System;
            using System.IO;
            using System.Xml;
            public class Probe
            {
                enum Platform { Windows }
                static Platform GetOS() => Platform.Windows;
                static bool InEditor() => false;
                static class Application
                {
                    public static string dataPath = """";
                    public static string streamingAssetsPath;
                    public static void Quit(int status) {}
                }
                static string current;
                static int writes;
                static string GetEnvPathVariableValue() => current;
                static string GetEnvPathVariableName() => ""PATH"";
                static string GetPluginPath() => ""Plugin"";
                static void SetProcessEnvironmentVariable(string name, string value)
                {
                    if (name != ""PATH"") throw new ArgumentException();
                    current = value;
                    writes++;
                }
                public static (string, int, bool) Configure(string value)
                {
                    current = value;
                    writes = 0;
                    pathConfigured = false;
                    SetEnvPathVariable();
                    return (current, writes, pathConfigured);
                }
                XmlDocument ros2csMetadata = new XmlDocument();
                XmlDocument ros2ForUnityMetadata = new XmlDocument();
                public static string Read(string xml)
                {
                    var probe = new Probe();
                    if (xml != null) probe.ros2csMetadata.LoadXml(xml);
                    return probe.GetMetadataValue(probe.ros2csMetadata, ""/ros2cs/ros2"");
                }
                public static void Load(string directory)
                {
                    Application.streamingAssetsPath = directory;
                    new Probe().LoadMetadata();
                }
            }
            ";

        private static CompilationUnitSyntax WrapperTree(string script, string distro = "jazzy")
            => SyntaxFactory.ParseCompilationUnit(File.ReadAllText(Path.Combine(TestSources.RepoRoot,
                Scripts.Replace(".jazzy.", "." + distro + "."), script + ".cs")));

        private static MethodDeclarationSyntax WrapperMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name && m.Body != null);

        private static InvocationExpressionSyntax WrapperInvocation(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<InvocationExpressionSyntax>().Single(i => i.Expression switch
            {
                SimpleNameSyntax simple => simple.Identifier.ValueText == name,
                MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText == name,
                _ => false
            });

        private static bool WrapperMatches(ExpressionSyntax actual, string expression)
            => SyntaxFactory.AreEquivalent(actual, SyntaxFactory.ParseExpression(expression));
    }
}
