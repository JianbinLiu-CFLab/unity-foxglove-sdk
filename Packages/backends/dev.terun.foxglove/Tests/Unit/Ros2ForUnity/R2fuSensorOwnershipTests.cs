// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Keep native R2FU bridge and sensor ownership fail-closed.

using System;
using System.Collections;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

using Unity.FoxgloveSDK.UnitTests.Harness;
namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    [Trait("Phase", "187")]
    [Trait("Domain", "R2FU ownership")]
    public sealed class R2fuSensorOwnershipTests
    {
        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void SensorPublisherUsesTheConfiguredAgentNamespace(string distro)
        {
            var assembly = CompileSensorProbe(distro);
            foreach (var (agent, topic) in new[] { ((string)null, "/topic"), ("", "/topic"),
                         ("robot", "robot/topic"), ("left robot", "left_robot/topic") })
            {
                var sensor = Activator.CreateInstance(assembly.GetType("ROS2.SensorProbe", true));
                var component = Activator.CreateInstance(assembly.GetType("ROS2.ROS2UnityComponent", true));
                var node = Activator.CreateInstance(assembly.GetType("ROS2.ROS2Node", true));
                sensor.GetType().GetMethod("CreateROSParticipants").Invoke(sensor, new[] { component, node, agent });
                Assert.Equal(topic, node.GetType().GetProperty("LastPublisherTopic").GetValue(node));
            }
        }

        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void SensorClampsTheFrameIntervalAndKeepsTheRequestedFrequency(string distro)
        {
            var assembly = CompileSensorProbe(distro);
            var sensor = Activator.CreateInstance(assembly.GetType("ROS2.SensorProbe", true));
            var frequency = sensor.GetType().GetField("desiredUpdateFreq");
            var validate = sensor.GetType().GetMethod("ValidateInspectorFrequency");
            foreach (var (requested, interval) in new[] { (100.0, 0.02), (0.0, 1000.0), (25.0, 0.04) })
            {
                frequency.SetValue(sensor, requested);
                Assert.Equal(interval, (double)validate.Invoke(sensor, null), 6);
                Assert.Equal(requested, (double)frequency.GetValue(sensor));
            }
        }

        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void SensorCleanupWarnsAndRebindingUsesTheNewFrameOwner(string distro)
        {
            var assembly = CompileSensorProbe(distro);
            var sensorType = assembly.GetType("ROS2.SensorProbe", true);
            var nodeType = assembly.GetType("ROS2.ROS2Node", true);
            var host = Activator.CreateInstance(assembly.GetType("ROS2.ROS2UnityComponent", true));
            var node = Activator.CreateInstance(nodeType);
            var sensor = Activator.CreateInstance(sensorType);
            var bind = sensorType.GetMethod("CreateROSParticipants");
            var frame = sensorType.GetMethod("frameName");
            const BindingFlags lifecycle = BindingFlags.Instance | BindingFlags.NonPublic;
            var disable = sensorType.BaseType.GetMethod("OnDisable", lifecycle);
            var destroy = sensorType.BaseType.GetMethod("OnDestroy", lifecycle);
            var removed = (IList)nodeType.GetProperty("RemovedPublishers").GetValue(node);
            bind.Invoke(sensor, new[] { host, node, "first" });
            Assert.Equal("first/sensor", frame.Invoke(sensor, null));

            var beforeRemoval = nodeType.GetField("BeforePublisherRemoval");
            beforeRemoval.SetValue(node, (Action)(() => throw new InvalidOperationException("test removal")));
            disable.Invoke(sensor, null);
            var warning = assembly.GetType("UnityEngine.Debug", true).GetField("LastWarning");
            Assert.Equal("Failed to remove ROS2 sensor publisher during cleanup: test removal", warning.GetValue(null));
            Assert.Null(host.GetType().GetProperty("Executable").GetValue(host));
            Assert.Empty(removed);
            beforeRemoval.SetValue(node, null);
            var retry = (Func<bool>)host.GetType().GetProperty("Deferred").GetValue(host);
            Assert.True(retry());
            disable.Invoke(sensor, null);
            Assert.Single(removed);

            bind.Invoke(sensor, new[] { host, node, "second" });
            Assert.Equal("second/sensor", frame.Invoke(sensor, null));
            destroy.Invoke(sensor, null);
            destroy.Invoke(sensor, null);
            Assert.Equal(2, removed.Count);
        }

        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void SensorParticipantCreationRejectsAnExistingPublisher(string distro)
        {
            var method = Method(
                $"Packages/ros2/runtimes/dev.terun.ros2.runtime.{distro}.win64/Runtime/Ros2ForUnity/Scripts/Sensor.cs",
                "CreateROSParticipants");
            var publisherCreation = method.DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .Single(invocation => invocation.Expression.ToString().Contains("CreateSensorPublisher", StringComparison.Ordinal));
            var ownershipGuard = method.DescendantNodes()
                .OfType<IfStatementSyntax>()
                .FirstOrDefault(statement =>
                    statement.Condition.ToString().Contains("publisher", StringComparison.Ordinal)
                    && statement.Statement.DescendantNodesAndSelf().OfType<ThrowStatementSyntax>().Any());

            Assert.NotNull(ownershipGuard);
            Assert.True(ownershipGuard.SpanStart < publisherCreation.SpanStart);
        }

        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void SensorPublishNeverExecutesInsideReadingsLock(string distro)
        {
            var method = Method(
                $"Packages/ros2/runtimes/dev.terun.ros2.runtime.{distro}.win64/Runtime/Ros2ForUnity/Scripts/Sensor.cs",
                "ExecutorThreadSensorPublishAction");
            var publish = method.DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .Single(invocation =>
                    invocation.Expression.ToString().EndsWith(
                        ".Publish",
                        StringComparison.Ordinal));

            Assert.Empty(publish.Ancestors().OfType<LockStatementSyntax>());
        }

        [Theory]
        [InlineData("humble", false)]
        [InlineData("humble", true)]
        [InlineData("jazzy", false)]
        [InlineData("jazzy", true)]
        [InlineData("lyrical", false)]
        [InlineData("lyrical", true)]
        public async Task RuntimeSensorCanRebindWhileTheRetiredPublisherFinishes(string distro, bool publishFails)
        {
            var assembly = CompileSensorProbe(distro);
            var sensorType = assembly.GetType("ROS2.SensorProbe", throwOnError: true);
            var componentType = assembly.GetType("ROS2.ROS2UnityComponent", throwOnError: true);
            var nodeType = assembly.GetType("ROS2.ROS2Node", throwOnError: true);
            var hooksType = assembly.GetType("ROS2.SensorTestHooks", throwOnError: true);
            var sensor = Activator.CreateInstance(sensorType);
            var component = Activator.CreateInstance(componentType);
            var node = Activator.CreateInstance(nodeType);
            var releasePublish = Assert.IsType<ManualResetEventSlim>(
                hooksType.GetField("ReleasePublish")?.GetValue(null));
            var publishEntered = Assert.IsType<ManualResetEventSlim>(
                hooksType.GetField("PublishEntered")?.GetValue(null));
            var removalEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var releaseRemoval = new ManualResetEventSlim();
            hooksType.GetField("FailPublication").SetValue(null, publishFails);
            var create = sensorType.GetMethod("CreateROSParticipants");
            var sensorBase = sensorType.BaseType;
            var dispose = sensorBase.GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic);
            var update = sensorBase.GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic);
            Task publication = null;
            Task<Exception> duplicateBind = null;

            try
            {
                create.Invoke(sensor, new[] { component, node, "robot" });
                update.Invoke(sensor, null);
                var executable = Assert.IsType<Action>(
                    componentType.GetProperty("Executable")?.GetValue(component));
                publication = Task.Factory.StartNew(executable, CancellationToken.None,
                    TaskCreationOptions.LongRunning, TaskScheduler.Default);
                Assert.True(publishEntered.Wait(TimeSpan.FromSeconds(2)));

                dispose.Invoke(sensor, null);
                Assert.Empty((IList)nodeType.GetProperty("RemovedPublishers").GetValue(node));
                create.Invoke(sensor, new[] { component, node, "robot" });
                Assert.Equal(2, nodeType.GetProperty("CreateCount")?.GetValue(node));

                nodeType.GetField("BeforePublisherRemoval").SetValue(node, (Action)(() =>
                {
                    removalEntered.TrySetResult(true);
                    releaseRemoval.Wait();
                }));
                releasePublish.Set();
                await removalEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                duplicateBind = Task.Factory.StartNew(
                    () => Record.Exception(() => { create.Invoke(sensor, new[] { component, node, "robot" }); }),
                    CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                var duplicate = Assert.IsType<TargetInvocationException>(
                    await duplicateBind.WaitAsync(TimeSpan.FromSeconds(5)));
                Assert.IsType<InvalidOperationException>(duplicate.InnerException);
                releaseRemoval.Set();
                var error = await Record.ExceptionAsync(() => publication.WaitAsync(TimeSpan.FromSeconds(5)));
                if (publishFails)
                    Assert.Equal("sensor publication failed", Assert.IsType<InvalidOperationException>(error).Message);
                else
                    Assert.Null(error);

                var created = Assert.IsAssignableFrom<IList>(
                    nodeType.GetProperty("CreatedPublishers")?.GetValue(node));
                var removed = Assert.IsAssignableFrom<IList>(
                    nodeType.GetProperty("RemovedPublishers")?.GetValue(node));
                Assert.Equal(2, created.Count);
                Assert.Single(removed.Cast<object>());
                Assert.Same(created[0], removed[0]);
                Assert.NotSame(created[1], removed[0]);
            }
            finally
            {
                releasePublish.Set();
                releaseRemoval.Set();
                if (publication != null)
                    await Record.ExceptionAsync(() => publication.WaitAsync(TimeSpan.FromSeconds(5)));
                if (duplicateBind != null)
                    await duplicateBind.WaitAsync(TimeSpan.FromSeconds(5));
                dispose?.Invoke(sensor, null);
                releasePublish.Dispose();
                publishEntered.Dispose();
            }
        }

        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void SensorFrameNameCacheTracksOwnerAndFrameId(string distro)
        {
            var assembly = CompileSensorProbe(distro);
            var sensorType = assembly.GetType("ROS2.SensorProbe", throwOnError: true);
            var componentType = assembly.GetType("ROS2.ROS2UnityComponent", throwOnError: true);
            var nodeType = assembly.GetType("ROS2.ROS2Node", throwOnError: true);
            var sensor = Activator.CreateInstance(sensorType);
            var component = Activator.CreateInstance(componentType);
            var node = Activator.CreateInstance(nodeType);
            var create = sensorType.GetMethod("CreateROSParticipants");
            var frameName = sensorType.GetMethod("frameName");
            var frameId = sensorType.GetField("frameID", BindingFlags.Instance | BindingFlags.Public);
            var dispose = sensorType.BaseType?.GetMethod(
                "OnDisable",
                BindingFlags.Instance | BindingFlags.NonPublic);

            try
            {
                create?.Invoke(sensor, new[] { component, node, "robot" });
                Assert.Equal("robot/sensor", frameName?.Invoke(sensor, null));

                frameId?.SetValue(sensor, "updated");

                Assert.Equal("robot/updated", frameName?.Invoke(sensor, null));
            }
            finally
            {
                dispose?.Invoke(sensor, null);
            }
        }

        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void SensorBufferedReadingCanBeClearedDuringTeardown(string distro)
        {
            var root = CSharpSyntaxTree.ParseText(TestSources.Text(
                    $"Packages/ros2/runtimes/dev.terun.ros2.runtime.{distro}.win64/Runtime/Ros2ForUnity/Scripts/Sensor.cs"))
                .GetCompilationUnitRoot();
            var sensor = root.DescendantNodes()
                .OfType<ClassDeclarationSyntax>()
                .Single(declaration => declaration.Identifier.ValueText == "Sensor");
            var constraints = sensor.ConstraintClauses.Single().ToFullString();
            var probe = $@"
namespace ROS2
{{
    public interface MessageWithHeader {{ }}

    public sealed class SensorProbe<T> {constraints}
    {{
        private T readings;

        public void Clear()
        {{
            readings = null;
        }}
    }}
}}";
            var trusted = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES");
            Assert.False(string.IsNullOrEmpty(trusted));
            var compilation = CSharpCompilation.Create(
                $"{distro}-sensor-teardown-probe",
                new[] { CSharpSyntaxTree.ParseText(probe) },
                trusted.Split(Path.PathSeparator)
                    .Select(path => MetadataReference.CreateFromFile(path)),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var errors = compilation.GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .ToArray();

            Assert.True(
                errors.Length == 0,
                string.Join(Environment.NewLine, errors.Select(error => error.ToString())));
        }

        [Theory]
        [InlineData("Ros2ForUnityCameraNativeBridge.cs")]
        [InlineData("Ros2ForUnityImuNativeBridge.cs")]
        [InlineData("Ros2ForUnityPackedPointCloudBridge.cs")]
        [InlineData("Ros2ForUnityTransformNativeBridge.cs")]
        public void NativeBridgeNeverRebindsToAnUnrelatedRos2Component(string fileName)
        {
            var method = Method(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/" + fileName,
                "TryGetExistingRos2Unity");
            var source = method.ToFullString();

            Assert.DoesNotContain("FindFirstObjectByType", source, StringComparison.Ordinal);
            Assert.Contains("GetComponent<ROS2UnityComponent>()", source, StringComparison.Ordinal);
            Assert.Contains("BeginShutdown()", source, StringComparison.Ordinal);
        }

        private static MethodDeclarationSyntax Method(string path, string name)
        {
            var parseOptions = CSharpParseOptions.Default.WithPreprocessorSymbols(
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                "UNITY_EDITOR_WIN");
            var root = CSharpSyntaxTree.ParseText(TestSources.Text(path), parseOptions)
                .GetCompilationUnitRoot();
            return root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Single(method => method.Identifier.ValueText == name && method.Body != null);
        }

        internal static Assembly CompileSensorProbe(string distro, string lifecycleProbe = "")
        {
            var path =
                $"Packages/ros2/runtimes/dev.terun.ros2.runtime.{distro}.win64/Runtime/Ros2ForUnity/Scripts/Sensor.cs";
            const string probe = @"
using System;
using System.Collections.Generic;
using System.Threading;

namespace UnityEngine
{
    public class MonoBehaviour { }
    public static class Debug
    {
        public static string LastWarning;
        public static void LogWarning(object value) => LastWarning = value.ToString();
        public static void LogException(Exception value) { }
    }
    public static class Time { public static float fixedDeltaTime = 0.02f; }
}

namespace ROS2
{
    public interface MessageWithHeader : IDisposable { void SetHeaderFrame(string value); }
    public sealed class TestMessage : MessageWithHeader
    {
        public int Disposals { get; private set; }
        public void SetHeaderFrame(string value) { }
        void IDisposable.Dispose() => Disposals++;
    }

    public static class SensorTestHooks
    {
        public static readonly ManualResetEventSlim PublishEntered = new ManualResetEventSlim(false);
        public static readonly ManualResetEventSlim ReleasePublish = new ManualResetEventSlim(false);
        public static bool FailPublication;
    }

    public sealed class Publisher<T>
    {
        public bool IsDisposed { get; set; }
        public void Publish(T value)
        {
            SensorTestHooks.PublishEntered.Set();
            if (!SensorTestHooks.ReleasePublish.Wait(TimeSpan.FromSeconds(5)))
                throw new TimeoutException(""Timed out waiting to release the publisher probe."");
            if (SensorTestHooks.FailPublication) throw new InvalidOperationException(""sensor publication failed"");
        }
    }

    public sealed class ROS2UnityComponent
    {
        public Action Executable { get; private set; }
        public Func<bool> Deferred { get; private set; }
        internal void DeferParticipantRemoval(Func<bool> retry) => Deferred = retry;
        public bool Ok() => true;
        public void RegisterExecutable(Action executable) => Executable = executable;
        public void UnregisterExecutable(Action executable)
        {
            if (Executable == executable)
                Executable = null;
        }
    }

    public sealed class ROS2Node
    {
        public bool IsDisposed { get; set; }
        public int CreateCount { get; private set; }
        public string LastPublisherTopic { get; private set; }
        public bool RefuseRemoval { get; set; }
        public Action BeforePublisherRemoval;
        public List<object> CreatedPublishers { get; } = new List<object>();
        public List<object> RemovedPublishers { get; } = new List<object>();

        public Publisher<T> CreateSensorPublisher<T>(string topic)
        {
            LastPublisherTopic = topic;
            var publisher = new Publisher<T>();
            CreateCount++;
            CreatedPublishers.Add(publisher);
            return publisher;
        }

        public bool TryUpdateROSTimestamp(ref MessageWithHeader value) => true;
        public bool RemovePublisher<T>(Publisher<T> publisher)
        {
            BeforePublisherRemoval?.Invoke();
            if (RefuseRemoval) return false;
            RemovedPublishers.Add(publisher);
            publisher.IsDisposed = true;
            return true;
        }
    }

    public sealed partial class SensorProbe : Sensor<TestMessage>
    {
        public double ValidateInspectorFrequency()
        {
            OnValidate();
            return desiredFrameTime;
        }

        public SensorProbe()
        {
            topicName = ""topic"";
            publishing = true;
        }

        public TestMessage LastReading { get; private set; }
        public int Acquisitions { get; private set; }
        public int ReadingThread { get; private set; }
        protected override TestMessage AcquireValue()
        {
            Acquisitions++;
            ReadingThread = Environment.CurrentManagedThreadId;
            return LastReading = new TestMessage();
        }
        protected override bool HasNewData() => true;
    }
}
";
            var trusted = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES");
            Assert.False(string.IsNullOrEmpty(trusted));
            var compilation = CSharpCompilation.Create(
                distro + "-sensor-ownership-" + Guid.NewGuid().ToString("N"),
                new[]
                {
                    CSharpSyntaxTree.ParseText(TestSources.Text(path)),
                    CSharpSyntaxTree.ParseText(probe + lifecycleProbe)
                },
                trusted.Split(Path.PathSeparator)
                    .Select(reference => MetadataReference.CreateFromFile(reference)),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var image = new MemoryStream();
            var emit = compilation.Emit(image);
            Assert.True(
                emit.Success,
                string.Join(
                    Environment.NewLine,
                    emit.Diagnostics
                        .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                        .Select(diagnostic => diagnostic.ToString())));
            return Assembly.Load(image.ToArray());
        }
    }
}
