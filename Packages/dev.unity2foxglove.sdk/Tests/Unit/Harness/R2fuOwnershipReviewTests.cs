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

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "187")]
    [Trait("Domain", "R2FU ownership")]
    public sealed class R2fuOwnershipReviewTests
    {
        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void SensorParticipantCreationRejectsAnExistingPublisher(string distro)
        {
            var method = Method(
                $"Packages/dev.unity2foxglove.ros2forunity.runtime.{distro}.win64/Runtime/Ros2ForUnity/Scripts/Sensor.cs",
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
                $"Packages/dev.unity2foxglove.ros2forunity.runtime.{distro}.win64/Runtime/Ros2ForUnity/Scripts/Sensor.cs",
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
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void SensorDisposesEachReplacedPublishedOrRetiredReading(string distro)
        {
            var assembly = CompileSensorProbe(distro);
            var sensorType = assembly.GetType("ROS2.SensorProbe", true);
            var componentType = assembly.GetType("ROS2.ROS2UnityComponent", true);
            var sensor = Activator.CreateInstance(sensorType);
            var component = Activator.CreateInstance(componentType);
            var node = Activator.CreateInstance(assembly.GetType("ROS2.ROS2Node", true));
            var create = sensorType.GetMethod("CreateROSParticipants");
            const BindingFlags lifecycle = BindingFlags.Instance | BindingFlags.NonPublic;
            var update = sensorType.BaseType.GetMethod("Update", lifecycle);
            var disable = sensorType.BaseType.GetMethod("OnDisable", lifecycle);
            var destroy = sensorType.BaseType.GetMethod("OnDestroy", lifecycle);
            var last = sensorType.GetProperty("LastReading");
            var disposals = assembly.GetType("ROS2.TestMessage", true).GetProperty("Disposals");
            var hooks = assembly.GetType("ROS2.SensorTestHooks", true);
            using var releasePublish = (ManualResetEventSlim)hooks.GetField("ReleasePublish").GetValue(null);
            using var enteredPublish = (ManualResetEventSlim)hooks.GetField("PublishEntered").GetValue(null);
            releasePublish.Set();
            try
            {
                create.Invoke(sensor, new[] { component, node, "robot" });
                update.Invoke(sensor, null);
                var first = last.GetValue(sensor);
                update.Invoke(sensor, null);
                var published = last.GetValue(sensor);
                Assert.NotSame(first, published);
                Assert.Equal(1, disposals.GetValue(first));
                Assert.Equal(0, disposals.GetValue(published));
                ((Action)componentType.GetProperty("Executable").GetValue(component))();
                Assert.True(enteredPublish.IsSet);
                Assert.Equal(1, disposals.GetValue(published));
                update.Invoke(sensor, null);
                var disabled = last.GetValue(sensor);
                disable.Invoke(sensor, null);
                Assert.Equal(1, disposals.GetValue(disabled));
                Assert.Equal(1, sensorType.GetProperty("DisableObservedDisposals").GetValue(sensor));
                create.Invoke(sensor, new[] { component, node, "robot" });
                update.Invoke(sensor, null);
                var destroyed = last.GetValue(sensor);
                Assert.NotSame(disabled, destroyed);
                destroy.Invoke(sensor, null);
                Assert.Equal(1, disposals.GetValue(destroyed));
                Assert.Equal(1, sensorType.GetProperty("DestroyObservedDisposals").GetValue(sensor));
                Assert.Equal(1, disposals.GetValue(disabled));
            }
            finally
            {
                destroy.Invoke(sensor, null);
            }
        }

        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public async Task SensorAcquiresOnUpdateAndRetriesFailedRemovalAfterUnregistering(string distro)
        {
            var host = CompileSensorProbe(distro);
            var sensor = Activator.CreateInstance(host.GetType("ROS2.SensorProbe", true));
            var component = Activator.CreateInstance(host.GetType("ROS2.ROS2UnityComponent", true));
            var node = Activator.CreateInstance(host.GetType("ROS2.ROS2Node", true));
            var type = sensor.GetType();
            var callbacks = component.GetType();
            var native = node.GetType();
            var hooks = host.GetType("ROS2.SensorTestHooks", true);
            using var release = (ManualResetEventSlim)hooks.GetField("ReleasePublish").GetValue(null);
            using var entered = (ManualResetEventSlim)hooks.GetField("PublishEntered").GetValue(null);
            const BindingFlags lifecycle = BindingFlags.NonPublic | BindingFlags.Instance;
            type.GetMethod("CreateROSParticipants").Invoke(sensor, new[] { component, node, "robot" });
            release.Set();
            var worker = (Action)callbacks.GetProperty("Executable").GetValue(component);
            await Task.Run(worker);
            Assert.Equal(0, type.GetProperty("Acquisitions").GetValue(sensor));
            var owner = Environment.CurrentManagedThreadId;
            type.BaseType.GetMethod("Update", lifecycle).Invoke(sensor, null);
            Assert.Equal(owner, type.GetProperty("ReadingThread").GetValue(sensor));
            await Task.Run(worker);
            Assert.True(entered.IsSet);
            Assert.Equal(1, type.GetProperty("Acquisitions").GetValue(sensor));

            native.GetProperty("RefuseRemoval").SetValue(node, true);
            type.BaseType.GetMethod("OnDisable", lifecycle).Invoke(sensor, null);
            Assert.Null(callbacks.GetProperty("Executable").GetValue(component));
            var retry = Assert.IsType<Func<bool>>(callbacks.GetProperty("Deferred").GetValue(component));
            Assert.False(retry());
            var removed = (IList)native.GetProperty("RemovedPublishers").GetValue(node);
            Assert.Empty(removed);
            native.GetProperty("RefuseRemoval").SetValue(node, false);
            Assert.True(retry());
            Assert.True(retry());
            var created = (IList)native.GetProperty("CreatedPublishers").GetValue(node);
            Assert.Same(Assert.Single(created.Cast<object>()), Assert.Single(removed.Cast<object>()));
        }

        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public async Task RuntimeSensorCanRebindWhileTheRetiredPublisherFinishes(string distro)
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
            var create = sensorType.GetMethod("CreateROSParticipants");
            var sensorBase = sensorType.BaseType;
            var dispose = sensorBase?.GetMethod(
                "OnDisable",
                BindingFlags.Instance | BindingFlags.NonPublic);

            try
            {
                create?.Invoke(sensor, new[] { component, node, "robot" });
                sensorBase.GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(sensor, null);
                var executable = Assert.IsType<Action>(
                    componentType.GetProperty("Executable")?.GetValue(component));
                var publishTask = Task.Run(executable);
                Assert.True(publishEntered.Wait(TimeSpan.FromSeconds(2)));

                dispose.Invoke(sensor, null);
                Assert.Empty((IList)nodeType.GetProperty("RemovedPublishers").GetValue(node));
                var rebindError = Record.Exception(
                    () => create?.Invoke(sensor, new[] { component, node, "robot" }));

                Assert.Null(rebindError);
                Assert.Equal(2, nodeType.GetProperty("CreateCount")?.GetValue(node));

                releasePublish.Set();
                var completed = await Task.WhenAny(
                    publishTask,
                    Task.Delay(TimeSpan.FromSeconds(2)));
                Assert.Same(publishTask, completed);
                await publishTask;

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
                    $"Packages/dev.unity2foxglove.ros2forunity.runtime.{distro}.win64/Runtime/Ros2ForUnity/Scripts/Sensor.cs"))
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
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/" + fileName,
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

        private static Assembly CompileSensorProbe(string distro)
        {
            var path =
                $"Packages/dev.unity2foxglove.ros2forunity.runtime.{distro}.win64/Runtime/Ros2ForUnity/Scripts/Sensor.cs";
            const string probe = @"
using System;
using System.Collections.Generic;
using System.Threading;

namespace UnityEngine
{
    public class MonoBehaviour { }
    public static class Debug
    {
        public static void LogWarning(object value) { }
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
    }

    public sealed class Publisher<T>
    {
        public bool IsDisposed { get; set; }
        public void Publish(T value)
        {
            SensorTestHooks.PublishEntered.Set();
            if (!SensorTestHooks.ReleasePublish.Wait(TimeSpan.FromSeconds(5)))
                throw new TimeoutException(""Timed out waiting to release the publisher probe."");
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
        public bool RefuseRemoval { get; set; }
        public List<object> CreatedPublishers { get; } = new List<object>();
        public List<object> RemovedPublishers { get; } = new List<object>();

        public Publisher<T> CreateSensorPublisher<T>(string topic)
        {
            var publisher = new Publisher<T>();
            CreateCount++;
            CreatedPublishers.Add(publisher);
            return publisher;
        }

        public bool TryUpdateROSTimestamp(ref MessageWithHeader value) => true;
        public bool RemovePublisher<T>(Publisher<T> publisher)
        {
            if (RefuseRemoval) return false;
            RemovedPublishers.Add(publisher);
            publisher.IsDisposed = true;
            return true;
        }
    }

    public sealed class SensorProbe : Sensor<TestMessage>
    {
        public SensorProbe()
        {
            topicName = ""topic"";
            publishing = true;
        }

        public TestMessage LastReading { get; private set; }
        public int DisableObservedDisposals { get; private set; }
        public int DestroyObservedDisposals { get; private set; }
        public int Acquisitions { get; private set; }
        public int ReadingThread { get; private set; }
        protected override TestMessage AcquireValue()
        {
            Acquisitions++;
            ReadingThread = Environment.CurrentManagedThreadId;
            return LastReading = new TestMessage();
        }
        protected override void OnSensorDisable() => DisableObservedDisposals = LastReading?.Disposals ?? 0;
        protected override void OnSensorDestroy() => DestroyObservedDisposals = LastReading?.Disposals ?? 0;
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
                    CSharpSyntaxTree.ParseText(probe)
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
