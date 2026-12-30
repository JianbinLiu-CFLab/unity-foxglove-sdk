// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    [Trait("Phase", "213")]
    [Trait("Domain", "R2FU ownership")]
    public sealed class R2fuSensorLifecycleTests
    {
        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void SensorDisposesEachReplacedPublishedOrRetiredReading(string distro)
        {
            var assembly = R2fuSensorOwnershipTests.CompileSensorProbe(distro, SensorLifecycleHooks);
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
            var host = R2fuSensorOwnershipTests.CompileSensorProbe(distro);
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
        public void EmptyAcquisitionReturnsWithoutPublishing(string distro)
        {
            var assembly = R2fuSensorOwnershipTests.CompileSensorProbe(distro, SensorLifecycleHooks);
            var type = assembly.GetType("ROS2.EmptyReadingProbe", true);
            var sensor = Activator.CreateInstance(type);
            var component = Activator.CreateInstance(assembly.GetType("ROS2.ROS2UnityComponent", true));
            var node = Activator.CreateInstance(assembly.GetType("ROS2.ROS2Node", true));
            var hooks = assembly.GetType("ROS2.SensorTestHooks", true);
            using var release = (ManualResetEventSlim)hooks.GetField("ReleasePublish").GetValue(null);
            using var entered = (ManualResetEventSlim)hooks.GetField("PublishEntered").GetValue(null);
            release.Set();
            type.GetMethod("CreateROSParticipants").Invoke(sensor, new[] { component, node, "robot" });
            const BindingFlags lifecycle = BindingFlags.NonPublic | BindingFlags.Instance;
            try
            {
                type.BaseType.GetMethod("Update", lifecycle).Invoke(sensor, null);
                ((Action)component.GetType().GetProperty("Executable").GetValue(component))();
                Assert.Equal(1, type.GetProperty("Acquisitions").GetValue(sensor));
                Assert.False(entered.IsSet);
            }
            finally
            {
                type.BaseType.GetMethod("OnDestroy", lifecycle).Invoke(sensor, null);
            }
        }

        private const string SensorLifecycleHooks = @"
namespace ROS2
{
    public sealed class EmptyReadingProbe : Sensor<TestMessage>
    {
        public EmptyReadingProbe()
        {
            topicName = ""empty"";
            publishing = true;
        }

        public int Acquisitions { get; private set; }
        protected override TestMessage AcquireValue()
        {
            Acquisitions++;
            return null;
        }
        protected override bool HasNewData() => true;
    }

    public sealed partial class SensorProbe
    {
        public int DisableObservedDisposals { get; private set; }
        public int DestroyObservedDisposals { get; private set; }
        protected override void OnSensorDisable() => DisableObservedDisposals = LastReading?.Disposals ?? 0;
        protected override void OnSensorDestroy() => DestroyObservedDisposals = LastReading?.Disposals ?? 0;
    }
}";
    }
}
