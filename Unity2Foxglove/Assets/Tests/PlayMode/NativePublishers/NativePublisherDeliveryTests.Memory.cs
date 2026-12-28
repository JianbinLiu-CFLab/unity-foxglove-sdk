#if UNITY_EDITOR_WIN
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using NUnit.Framework;
using ROS2;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.Camera;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity2Foxglove.Ros2ForUnity.Native;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Unity2Foxglove.Tests.PlayMode.Ros2ForUnity
{
    public sealed partial class NativePublisherDeliveryTests
    {
        private const int MemoryWarmupMessages = 15;
        private const int MemoryMeasuredMessages = 40;
        private const long MaxPrivateMemoryGrowthBytes = 80L * 1024L * 1024L;
        private const double BytesPerMiB = 1024d * 1024d;

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryCounters
        {
            public uint Size, PageFaults;
            public UIntPtr PeakWorkingSet, WorkingSet, PeakPaged, Paged, PeakNonPaged, NonPaged, Pagefile, PeakPagefile, Private;
        }

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", EntryPoint = "K32GetProcessMemoryInfo")]
        private static extern bool GetProcessMemoryInfo(IntPtr process, out MemoryCounters counters, uint size);

        private static ulong ReadPrivateMemoryBytes()
        {
            var size = (uint)Marshal.SizeOf<MemoryCounters>();
            Assert.That(GetProcessMemoryInfo(GetCurrentProcess(), out var counters, size), Is.True,
                "K32GetProcessMemoryInfo failed.");
            return counters.Private.ToUInt64();
        }

        [UnityTest]
        [Category("NativeMessageMemory")]
        public IEnumerator PointCloud2PublishesDoNotLeakNativeMemory()
        {
            const uint pointStep = 16u;
            const uint width = 524_288u; // 524,288 * 16 = 8 MiB
            var payload = new byte[width * pointStep];
            var fields = new[]
            {
                new PointCloudPackedField("x", 0, PointCloudPackedNumericType.Float32),
                new PointCloudPackedField("y", 4, PointCloudPackedNumericType.Float32),
                new PointCloudPackedField("z", 8, PointCloudPackedNumericType.Float32),
                new PointCloudPackedField("intensity", 12, PointCloudPackedNumericType.Float32)
            };

            yield return RunNativeMessageMemoryTest(
                "PointCloud2",
                "Ros2ForUnityPackedPointCloudBridge",
                (host, prefix, frameId, setup) =>
                {
                    var topic = prefix + "/points";
                    var pointCloud = host.AddComponent<FoxglovePointCloudPublisher>();
                    SetNativeFixtureField(typeof(FoxglovePublisherBase), pointCloud, "_publishOnEnable", false);
                    SetNativeFixtureField(typeof(FoxglovePublisherBase), pointCloud, "_topic", topic);
                    SetNativeFixtureField(typeof(FoxglovePointCloudPublisher), pointCloud, "_enableMotionCompensation", false);
                    SetNativeFixtureField(typeof(FoxglovePointCloudPublisher), pointCloud, "_publishPackedPointCloudTfAnchor", false);
                    SetNativeFixtureField(typeof(FoxglovePointCloudPublisher), pointCloud, "_outputMode",
                        PointCloudOutputMode.PackedPointCloud);
                    setup.ConfigureReady = () =>
                    {
                        var handler = (Action<PackedPointCloudFrame>)typeof(FoxglovePointCloudPublisher)
                            .GetField(nameof(pointCloud.PackedPointCloudFrameReady), BindingFlags.Instance | BindingFlags.NonPublic)
                            .GetValue(pointCloud);
                        Assert.That(handler, Is.Not.Null, "The PointCloud2 binding is not subscribed.");
                        var frame = new PackedPointCloudFrame(1_702_345_678_000_000_000UL, frameId, 1u, width, fields, pointStep, payload, true);
                        setup.PublishOnce = () => handler.Invoke(frame);
                    };
                    setup.Subscribe = (node, onReceived) =>
                    {
                        using (var sensorQos = new QualityOfServiceProfile(QosPresetProfile.SENSOR_DATA))
                        {
                            node.CreateSubscription<sensor_msgs.msg.PointCloud2>(topic, message =>
                            {
                                if (message.Header.Frame_id == frameId && message.Data.Length == payload.Length)
                                    onReceived();
                            }, sensorQos);
                        }
                    };
                });
        }

        [UnityTest]
        [Category("NativeMessageMemory")]
        public IEnumerator RawImagePublishesDoNotLeakNativeMemory()
        {
            const int width = 2048;
            const int height = 1365; // 2048 * 1365 * 3 = 8,386,560 bytes (~8.00 MiB)
            var payload = new byte[width * height * 3];

            yield return RunNativeMessageMemoryTest(
                "Image",
                "Ros2ForUnityCameraNativeBridge",
                (host, prefix, frameId, setup) =>
                {
                    var rawTopic = prefix + "/image";
                    var compressedTopic = prefix + "/image/compressed";
                    var camera = host.AddComponent<HeadlessCameraEventSource>();
                    SetNativeFixtureField(typeof(FoxglovePublisherBase), camera, "_topic", compressedTopic);
                    SetNativeFixtureField(typeof(FoxgloveCameraPublisher), camera, "_sensorCameraRawImageTopic", rawTopic);
                    host.GetComponent<Camera>().enabled = false;
                    setup.ConfigureReady = () =>
                    {
                        var handler = CameraFrameHandler<SensorRawImageFrame>(camera, nameof(camera.SensorRawImageReady));
                        Assert.That(handler, Is.Not.Null, "The Camera Image binding is not subscribed.");
                        var frame = new SensorRawImageFrame(1_702_345_678_000_000_000UL, frameId, width, height, payload, "rgb8", false);
                        setup.PublishOnce = () => handler.Invoke(frame);
                    };
                    setup.Subscribe = (node, onReceived) =>
                    {
                        node.CreateSubscription<sensor_msgs.msg.Image>(rawTopic, message =>
                        {
                            if (message.Header.Frame_id == frameId && message.Data.Length == payload.Length)
                                onReceived();
                        });
                    };
                });
        }

        [UnityTest]
        [Category("NativeMessageMemory")]
        public IEnumerator CompressedImagePublishesDoNotLeakNativeMemory()
        {
            var payload = new byte[8 * 1024 * 1024]; // 8 MiB

            yield return RunNativeMessageMemoryTest(
                "CompressedImage",
                "Ros2ForUnityCameraNativeBridge",
                (host, prefix, frameId, setup) =>
                {
                    var rawTopic = prefix + "/image";
                    var compressedTopic = prefix + "/image/compressed";
                    var camera = host.AddComponent<HeadlessCameraEventSource>();
                    SetNativeFixtureField(typeof(FoxglovePublisherBase), camera, "_topic", compressedTopic);
                    SetNativeFixtureField(typeof(FoxgloveCameraPublisher), camera, "_sensorCameraRawImageTopic", rawTopic);
                    host.GetComponent<Camera>().enabled = false;
                    setup.ConfigureReady = () =>
                    {
                        var handler = CameraFrameHandler<SensorCompressedImageFrame>(camera, nameof(camera.SensorCompressedImageReady));
                        Assert.That(handler, Is.Not.Null, "The Camera CompressedImage binding is not subscribed.");
                        var frame = new SensorCompressedImageFrame(1_702_345_678_000_000_000UL, frameId, payload, "jpeg");
                        setup.PublishOnce = () => handler.Invoke(frame);
                    };
                    setup.Subscribe = (node, onReceived) =>
                    {
                        node.CreateSubscription<sensor_msgs.msg.CompressedImage>(compressedTopic, message =>
                        {
                            if (message.Header.Frame_id == frameId && message.Data.Length == payload.Length)
                                onReceived();
                        });
                    };
                });
        }

        [UnityTest]
        [Category("NativeMessageMemory")]
        public IEnumerator VirtualLidarSamplePointCloud2PublishesDoNotLeakNativeMemory()
        {
            const uint pointStep = 16u;
            const uint width = 524_288u; // 524,288 * 16 = 8 MiB
            var payload = new byte[width * pointStep];
            var fields = new[]
            {
                new PointCloudPackedField("x", 0, PointCloudPackedNumericType.Float32),
                new PointCloudPackedField("y", 4, PointCloudPackedNumericType.Float32),
                new PointCloudPackedField("z", 8, PointCloudPackedNumericType.Float32),
                new PointCloudPackedField("intensity", 12, PointCloudPackedNumericType.Float32)
            };

            yield return RunNativeMessageMemoryTest(
                "VirtualLidarSamplePointCloud2",
                null,
                (host, prefix, frameId, setup) =>
                {
                    var topic = prefix + "/sample_points";
                    var pointCloud = host.AddComponent<FoxglovePointCloudPublisher>();
                    SetNativeFixtureField(typeof(FoxglovePublisherBase), pointCloud, "_publishOnEnable", false);
                    SetNativeFixtureField(typeof(FoxglovePublisherBase), pointCloud, "_topic", prefix + "/bridge_points");
                    SetNativeFixtureField(typeof(FoxglovePointCloudPublisher), pointCloud, "_enableMotionCompensation", false);
                    SetNativeFixtureField(typeof(FoxglovePointCloudPublisher), pointCloud, "_publishPackedPointCloudTfAnchor", false);
                    SetNativeFixtureField(typeof(FoxglovePointCloudPublisher), pointCloud, "_outputMode",
                        PointCloudOutputMode.PackedPointCloud);

                    var sampleType = Type.GetType("Phase138VirtualLidarPointCloud2Smoke, Assembly-CSharp", throwOnError: true);
                    var sample = host.AddComponent(sampleType);
                    SetNativeFixtureField(sampleType, sample, "_topic", topic);
                    SetNativeFixtureField(sampleType, sample, "_publishIntervalSeconds", 0f);
                    SetNativeFixtureField(sampleType, sample, "_copyDataBeforePublish", false);
                    SetNativeFixtureField(sampleType, sample, "_pointCloudPublisher", pointCloud);

                    var nextPublishAtField = sampleType.GetField("_nextPublishAt", BindingFlags.Instance | BindingFlags.NonPublic);
                    var lastErrorField = sampleType.GetField("_lastError", BindingFlags.Instance | BindingFlags.NonPublic);
                    Assert.That(nextPublishAtField, Is.Not.Null);
                    Assert.That(lastErrorField, Is.Not.Null);

                    setup.ConfigureReady = () =>
                    {
                        var handler = (Action<PackedPointCloudFrame>)typeof(FoxglovePointCloudPublisher)
                            .GetField(nameof(pointCloud.PackedPointCloudFrameReady), BindingFlags.Instance | BindingFlags.NonPublic)
                            .GetValue(pointCloud);
                        Assert.That(handler, Is.Not.Null, "The Virtual LiDAR sample is not subscribed.");
                        var frame = new PackedPointCloudFrame(1_702_345_678_000_000_000UL, frameId, 1u, width, fields, pointStep, payload, true);
                        setup.PublishOnce = () =>
                        {
                            nextPublishAtField.SetValue(sample, 0f);
                            handler.Invoke(frame);
                            Assert.That((string)lastErrorField.GetValue(sample), Is.Empty,
                                "The Virtual LiDAR sample reported a publish error.");
                        };
                    };
                    setup.Subscribe = (node, onReceived) =>
                    {
                        using (var sensorQos = new QualityOfServiceProfile(QosPresetProfile.SENSOR_DATA))
                        {
                            node.CreateSubscription<sensor_msgs.msg.PointCloud2>(topic, message =>
                            {
                                if (message.Header.Frame_id == frameId && message.Data.Length == payload.Length)
                                    onReceived();
                            }, sensorQos);
                        }
                    };
                });
        }

        private sealed class MemoryTestBindingSetup
        {
            public Action ConfigureReady;
            public Action PublishOnce;
            public Action<ROS2Node, Action> Subscribe;
        }

        private IEnumerator RunNativeMessageMemoryTest(
            string label,
            string bridgeTypeName,
            Action<GameObject, string, string, MemoryTestBindingSetup> configureHost)
        {
            var suffix = Guid.NewGuid().ToString("N");
            var frameId = "mem_" + suffix;
            var prefix = "/u2f_test/mem_" + suffix;
            var originalScene = SceneManager.GetActiveScene();
            Scene fixtureScene = default;
            var createdBridges = new List<GameObject>();
            var activeBridges = new List<GameObject>();
            var suppressedManagers = new List<(
                FoxgloveManager Manager,
                bool ComponentEnabled,
                bool GameObjectActive)>();
            GameObject host = null;
            ROS2UnityComponent executor = null;
            ROS2Node node = null;
            var receivedCount = 0;

            try
            {
                _fixtureLoad = SceneManager.LoadSceneAsync(
                    FixtureScenePath,
                    new LoadSceneParameters(LoadSceneMode.Additive));
                Assert.That(_fixtureLoad, Is.Not.Null, FixtureScenePath);
                while (!_fixtureLoad.isDone)
                    yield return null;
                fixtureScene = SceneManager.GetSceneByPath(FixtureScenePath);
                Assert.That(fixtureScene.IsValid() && fixtureScene.isLoaded, Is.True, FixtureScenePath);
                DisableSceneCameras(fixtureScene);

                host = new GameObject(nameof(NativePublisherDeliveryTests) + "_" + label);
                host.SetActive(false);
                Assert.That(SceneManager.SetActiveScene(fixtureScene), Is.True);
                SceneManager.MoveGameObjectToScene(host, fixtureScene);
                foreach (var existingManager in Object.FindObjectsByType<FoxgloveManager>(
                    FindObjectsInactive.Include,
                    FindObjectsSortMode.None))
                {
                    suppressedManagers.Add((
                        existingManager,
                        existingManager.enabled,
                        existingManager.gameObject.activeSelf));
                    existingManager.enabled = false;
                    existingManager.gameObject.SetActive(false);
                }
                yield return null;

                var manager = host.AddComponent<FoxgloveManager>();
                SetNativeFixtureField(typeof(FoxgloveManager), manager, "_startOnEnable", false);
                var provider = host.AddComponent<TerunRos2TransportProvider>();
                provider.enabled = false;

                var setup = new MemoryTestBindingSetup();
                configureHost(host, prefix, frameId, setup);
                host.SetActive(true);

                var lifecycle = typeof(Ros2NativeOutputPolicy).Assembly.GetType(
                    "Unity2Foxglove.Ros2ForUnity.Native.Ros2ForUnityNativeBridgeLifecycleGate", throwOnError: true);
                const BindingFlags staticMembers = BindingFlags.Static | BindingFlags.NonPublic;
                var canBootstrap = lifecycle.GetProperty("CanBootstrapBridge", staticMembers);
                var sceneDeadline = Time.realtimeSinceStartupAsDouble + 5d;
                while (!(bool)canBootstrap.GetValue(null) && Time.realtimeSinceStartupAsDouble < sceneDeadline)
                    yield return null;
                Assert.That((bool)canBootstrap.GetValue(null), Is.True, fixtureScene.path);

                if (!string.IsNullOrEmpty(bridgeTypeName))
                    StartNativeBridge(bridgeTypeName, createdBridges, activeBridges);

                executor = host.GetComponent<ROS2UnityComponent>();
                if (executor == null)
                    executor = Object.FindFirstObjectByType<ROS2UnityComponent>();
                if (executor == null)
                    executor = host.AddComponent<ROS2UnityComponent>();
                var startupDeadline = Time.realtimeSinceStartupAsDouble + 15d;
                while (!executor.Ok() && Time.realtimeSinceStartupAsDouble < startupDeadline)
                    yield return null;
                Assert.That(executor.Ok(), Is.True, "The native R2FU executor did not initialize.");

                foreach (var bridge in activeBridges)
                    PrepareNativeBridge(bridge);
                setup.ConfigureReady();

                provider.enabled = true;
                Assert.That(Ros2NativeOutputPolicy.Enabled, Is.True);

                // Verify real DDS delivery before the measurement window, then remove the in-process subscriber:
                // ros2cs Subscription.ReadNativeMessage allocates a fresh managed byte[8 MiB] per received message,
                // which would grow Unity's non-compacting Boehm heap during the measured publish loop.
                node = executor.CreateNode("u2f_dds_mem_pre_" + suffix);
                setup.Subscribe(node, () => Interlocked.Increment(ref receivedCount));
                var matchDeadline = Time.realtimeSinceStartupAsDouble + 15d;
                var nextProbe = 0d;
                while (Volatile.Read(ref receivedCount) == 0 && Time.realtimeSinceStartupAsDouble < matchDeadline)
                {
                    var now = Time.realtimeSinceStartupAsDouble;
                    if (now >= nextProbe)
                    {
                        nextProbe = now + 0.1d;
                        setup.PublishOnce();
                    }
                    yield return null;
                }
                Assert.That(Volatile.Read(ref receivedCount), Is.GreaterThan(0),
                    label + " subscriber did not receive any message before the memory window.");
                executor.RemoveNode(node);
                node = null;

                for (var i = 0; i < MemoryWarmupMessages; i++)
                {
                    setup.PublishOnce();
                    yield return null;
                }

                GC.Collect();
                GC.WaitForPendingFinalizers();
                yield return null;

                var beforeBytes = ReadPrivateMemoryBytes();
                var beforeManaged = GC.GetTotalMemory(false);

                for (var i = 0; i < MemoryMeasuredMessages; i++)
                {
                    setup.PublishOnce();
                    yield return null;
                }

                GC.Collect();
                GC.WaitForPendingFinalizers();
                yield return null;

                var afterBytes = ReadPrivateMemoryBytes();
                var afterManaged = GC.GetTotalMemory(false);
                var growthBytes = checked((long)afterBytes) - checked((long)beforeBytes);
                var managedGrowthMiB = (afterManaged - beforeManaged) / BytesPerMiB;
                var beforeMiB = beforeBytes / BytesPerMiB;
                var afterMiB = afterBytes / BytesPerMiB;
                var growthMiB = growthBytes / BytesPerMiB;

                // Confirm the publisher is still live and delivering over DDS after the measured publishes.
                var postReceivedCount = 0;
                node = executor.CreateNode("u2f_dds_mem_post_" + suffix);
                setup.Subscribe(node, () => Interlocked.Increment(ref postReceivedCount));
                var postDeadline = Time.realtimeSinceStartupAsDouble + 15d;
                nextProbe = 0d;
                while (Volatile.Read(ref postReceivedCount) == 0 && Time.realtimeSinceStartupAsDouble < postDeadline)
                {
                    var now = Time.realtimeSinceStartupAsDouble;
                    if (now >= nextProbe)
                    {
                        nextProbe = now + 0.1d;
                        setup.PublishOnce();
                    }
                    yield return null;
                }

                var beforeText = beforeMiB.ToString("F2", CultureInfo.InvariantCulture);
                var afterText = afterMiB.ToString("F2", CultureInfo.InvariantCulture);
                var growthText = growthMiB.ToString("F2", CultureInfo.InvariantCulture);
                var managedGrowthText = managedGrowthMiB.ToString("F2", CultureInfo.InvariantCulture);
                var limitText = (MaxPrivateMemoryGrowthBytes / BytesPerMiB).ToString("F0", CultureInfo.InvariantCulture);

                Debug.Log(
                    "[NativeMessageMemory] " + label
                    + ": before=" + beforeText + " MiB"
                    + ", after=" + afterText + " MiB"
                    + ", growth=" + growthText + " MiB"
                    + ", managedGrowth=" + managedGrowthText + " MiB"
                    + ", receivedPre=" + Volatile.Read(ref receivedCount)
                    + ", receivedPost=" + Volatile.Read(ref postReceivedCount));

                Assert.That(Volatile.Read(ref postReceivedCount), Is.GreaterThan(0),
                    label + " subscriber did not receive any message after the memory window.");
                Assert.That(
                    growthBytes,
                    Is.LessThan(MaxPrivateMemoryGrowthBytes),
                    label + " private memory grew by " + growthText + " MiB"
                    + " (before=" + beforeText + " MiB, after=" + afterText
                    + " MiB, limit=" + limitText + " MiB).");
            }
            finally
            {
                if (node != null && executor != null)
                    executor.RemoveNode(node);
                if (host != null)
                {
                    host.SetActive(false);
                    Object.Destroy(host);
                }
                foreach (var bridge in createdBridges)
                {
                    bridge.SetActive(false);
                    Object.Destroy(bridge);
                }
                foreach (var suppressed in suppressedManagers)
                {
                    if (suppressed.Manager == null || suppressed.Manager.gameObject.scene == fixtureScene)
                        continue;
                    suppressed.Manager.gameObject.SetActive(suppressed.GameObjectActive);
                    suppressed.Manager.enabled = suppressed.ComponentEnabled;
                }
                if (originalScene.IsValid() && originalScene.isLoaded)
                    SceneManager.SetActiveScene(originalScene);
            }
        }
    }
}
#endif
