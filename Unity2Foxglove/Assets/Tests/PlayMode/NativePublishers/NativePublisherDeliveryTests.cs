#if UNITY_EDITOR_WIN
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using ROS2;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Schemas.Camera;
using Unity.FoxgloveSDK.Schemas.Imu;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity2Foxglove.Ros2ForUnity.Native;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Unity2Foxglove.Tests.PlayMode.Ros2ForUnity
{
    [Category("DirectoryValidationMigration")]
    public sealed partial class NativePublisherDeliveryTests
    {
        private const string FixtureScenePath = "Assets/Scenes/SampleScene.unity";
        private AsyncOperation _fixtureLoad;

        [UnityTearDown]
        public IEnumerator UnloadFixtureScene()
        {
            if (_fixtureLoad == null)
                yield break;
            while (!_fixtureLoad.isDone)
                yield return null;
            _fixtureLoad = null;
            var unload = SceneManager.UnloadSceneAsync(SceneManager.GetSceneByPath(FixtureScenePath));
            while (unload != null && !unload.isDone)
                yield return null;
            yield return null;
        }

        [UnityTest]
        [Category("NativeBridgeDelivery")]
        public IEnumerator OptionalProviderDeliversCameraAndTransformFrames()
        {
            var suffix = Guid.NewGuid().ToString("N");
            var cameraId = "camera_" + suffix;
            var transformId = "transform_" + suffix;
            var prefix = "/u2f_test/native_" + suffix;
            var compressedTopic = prefix + "/image/compressed";
            var rawTopic = prefix + "/image";
            var infoTopic = prefix + "/camera_info";
            var cloudId = "cloud_" + suffix;
            var cloudTopic = prefix + "/points";
            var deskewedTopic = prefix + "/points_deskewed";
            const string anchorParent = "test_vehicle";
            const ulong stamp = 1_702_345_678_456_000_000;
            var originalScene = SceneManager.GetActiveScene();
            Scene fixtureScene = default;
            var createdBridges = new List<GameObject>();
            var activeBridges = new List<GameObject>();
            var suppressedManagers = new List<(
                FoxgloveManager Manager,
                bool ComponentEnabled,
                bool GameObjectActive)>();
            GameObject host = null;

            var compressed = new ConcurrentQueue<(int Sec, string Format, byte[] Data)>();
            var raw = new ConcurrentQueue<(uint Width, uint Height, uint Step, byte Endian, string Encoding, byte[] Data)>();
            var calibration = new ConcurrentQueue<(uint Width, uint Height, double Fx, string Distortion)>();
            var transforms = new ConcurrentQueue<(string Parent, string Child, double W)>();
            var transformStamps = new ConcurrentQueue<(int Sec, uint Nanosec, double X)>();
            var clouds = new ConcurrentQueue<(string Topic, int Sec, uint Height, uint Width, uint PointStep, string Fields, byte[] Data)>();
            var cloudAnchors = new ConcurrentQueue<(string Parent, int Sec, Vector3 Translation, Quaternion Rotation)>();
            var clampWarnings = 0;
            Application.LogCallback countClampWarnings = (message, _, type) =>
                clampWarnings += type == LogType.Warning && message.Contains("Transform timestamp seconds exceeded") ? 1 : 0;
            ROS2UnityComponent executor = null;
            ROS2Node node = null;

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
                host = new GameObject(nameof(NativePublisherDeliveryTests));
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
                var provider = host.AddComponent<FoxRunRos2TransportProvider>();
                provider.enabled = false;

                var camera = host.AddComponent<HeadlessCameraEventSource>();
                SetNativeFixtureField(typeof(FoxglovePublisherBase), camera, "_topic", compressedTopic);
                SetNativeFixtureField(typeof(FoxgloveCameraPublisher), camera, "_sensorCameraRawImageTopic", rawTopic);
                host.GetComponent<Camera>().enabled = false;
                var info = host.AddComponent<FoxgloveCameraInfoPublisher>();
                SetNativeFixtureField(typeof(FoxglovePublisherBase), info, "_publishOnEnable", false);
                SetNativeFixtureField(typeof(FoxglovePublisherBase), info, "_topic", infoTopic);
                SetNativeFixtureField(typeof(FoxgloveCameraInfoPublisher), info, "_frameId", cameraId);
                SetNativeFixtureField(typeof(FoxgloveCameraInfoPublisher), info, "_cameraTfParentFrame", anchorParent);

                var transformSource = host.AddComponent<FoxgloveTransformPublisher>();
                SetNativeFixtureField(typeof(FoxglovePublisherBase), transformSource, "_manager", manager);
                SetNativeFixtureField(typeof(FoxgloveTransformPublisher), transformSource, "_childFrameId", transformId);
                var secondTransformId = transformId + "_second";
                var secondHost = new GameObject(secondTransformId);
                secondHost.transform.SetParent(host.transform);
                var secondTransformSource = secondHost.AddComponent<FoxgloveTransformPublisher>();
                SetNativeFixtureField(typeof(FoxglovePublisherBase), secondTransformSource, "_manager", manager);
                SetNativeFixtureField(typeof(FoxgloveTransformPublisher), secondTransformSource, "_childFrameId", secondTransformId);
                host.AddComponent<Rigidbody>().isKinematic = true;
                var imu = host.AddComponent<VirtualImu>();
                SetNativeFixtureField(typeof(VirtualImu), imu, "_topic", prefix + "/imu");
                var pointCloud = host.AddComponent<FoxglovePointCloudPublisher>();
                SetNativeFixtureField(typeof(FoxglovePublisherBase), pointCloud, "_publishOnEnable", false);
                SetNativeFixtureField(typeof(FoxglovePublisherBase), pointCloud, "_topic", cloudTopic);
                SetNativeFixtureField(typeof(FoxglovePointCloudPublisher), pointCloud, "_enableMotionCompensation", true);
                SetNativeFixtureField(typeof(FoxglovePointCloudPublisher), pointCloud, "_deskewedPackedPointCloudTopic", deskewedTopic);
                SetNativeFixtureField(typeof(FoxglovePointCloudPublisher), pointCloud, "_publishPackedPointCloudTfAnchor", true);
                SetNativeFixtureField(typeof(FoxglovePointCloudPublisher), pointCloud, "_packedPointCloudTfParentFrame", anchorParent);
                SetNativeFixtureField(typeof(FoxglovePointCloudPublisher), pointCloud, "_packedPointCloudTfChildFrame", cloudId);
                SetNativeFixtureField(typeof(FoxglovePointCloudPublisher), pointCloud, "_packedPointCloudTfTranslation",
                    new Vector3(0.25f, 0.5f, 0.75f));
                SetNativeFixtureField(typeof(FoxglovePointCloudPublisher), pointCloud, "_packedPointCloudTfRotationEuler",
                    new Vector3(10f, 20f, 30f));
                SetNativeFixtureField(typeof(FoxglovePointCloudPublisher), pointCloud, "_outputMode",
                    PointCloudOutputMode.PackedPointCloud);
                host.SetActive(true);
                Assert.That(Ros2NativeOutputPolicy.Enabled, Is.False);
                Assert.That(CameraFrameHandler<SensorRawImageFrame>(camera, nameof(camera.SensorRawImageReady)), Is.Null);

                var lifecycle = typeof(Ros2NativeOutputPolicy).Assembly.GetType(
                    "Unity2Foxglove.Ros2ForUnity.Native.Ros2ForUnityNativeBridgeLifecycleGate", throwOnError: true);
                const BindingFlags staticMembers = BindingFlags.Static | BindingFlags.NonPublic;
                var canBootstrap = lifecycle.GetProperty("CanBootstrapBridge", staticMembers);
                var sceneDeadline = Time.realtimeSinceStartupAsDouble + 5;
                while (!(bool)canBootstrap.GetValue(null) && Time.realtimeSinceStartupAsDouble < sceneDeadline)
                    yield return null;
                Assert.That((bool)canBootstrap.GetValue(null), Is.True, fixtureScene.path);

                StartNativeBridge("Ros2ForUnityCameraNativeBridge", createdBridges, activeBridges);
                StartNativeBridge("Ros2ForUnityTransformNativeBridge", createdBridges, activeBridges);
                StartNativeBridge("Ros2ForUnityImuNativeBridge", createdBridges, activeBridges);
                StartNativeBridge("Ros2ForUnityPackedPointCloudBridge", createdBridges, activeBridges);

                executor = Object.FindFirstObjectByType<ROS2UnityComponent>();
                if (executor == null)
                    executor = host.AddComponent<ROS2UnityComponent>();
                var startupDeadline = Time.realtimeSinceStartupAsDouble + 15;
                while (!executor.Ok() && Time.realtimeSinceStartupAsDouble < startupDeadline)
                    yield return null;
                Assert.That(executor.Ok(), Is.True, "The native R2FU executor did not initialize.");
                foreach (var bridge in activeBridges)
                    PrepareNativeBridge(bridge);
                Assert.That(CameraFrameHandler<SensorCompressedImageFrame>(
                    camera,
                    nameof(camera.SensorCompressedImageReady)), Is.Not.Null);
                Assert.That(CameraFrameHandler<SensorRawImageFrame>(
                    camera,
                    nameof(camera.SensorRawImageReady)), Is.Not.Null);
                Assert.That(CameraFrameHandler<SensorCameraInfoFrame>(
                    info,
                    nameof(info.SensorCameraInfoReady)), Is.Not.Null);
                Assert.That(transformSource.isActiveAndEnabled, Is.True);
                Assert.That(FrameTransformHandler(transformSource), Is.Not.Null);

                node = executor.CreateNode("u2f_dds_validation_" + suffix);
                node.CreateSubscription<sensor_msgs.msg.CompressedImage>(compressedTopic, message =>
                {
                    if (message.Header.Frame_id == cameraId)
                        compressed.Enqueue((message.Header.Stamp.Sec, message.Format, message.Data.ToArray()));
                });
                node.CreateSubscription<sensor_msgs.msg.Image>(rawTopic, message =>
                {
                    if (message.Header.Frame_id == cameraId)
                        raw.Enqueue((message.Width, message.Height, message.Step,
                            message.Is_bigendian, message.Encoding, message.Data.ToArray()));
                });
                node.CreateSubscription<sensor_msgs.msg.CameraInfo>(infoTopic, message =>
                {
                    if (message.Header.Frame_id == cameraId)
                        calibration.Enqueue((message.Width, message.Height, message.K[0], message.Distortion_model));
                });
                using (var sensorQos = new QualityOfServiceProfile(QosPresetProfile.SENSOR_DATA))
                {
                    foreach (var topic in new[] { cloudTopic, deskewedTopic })
                    {
                        node.CreateSubscription<sensor_msgs.msg.PointCloud2>(topic, message =>
                            clouds.Enqueue((topic, message.Header.Stamp.Sec, message.Height, message.Width, message.Point_step,
                                string.Join(",", message.Fields.Select(field => field.Name + field.Offset)), message.Data.ToArray())),
                            sensorQos);
                    }
                }
                node.CreateSubscription<tf2_msgs.msg.TFMessage>("/tf", message =>
                {
                    foreach (var pose in message.Transforms)
                    {
                        if (pose.Child_frame_id == cameraId || pose.Child_frame_id == transformId || pose.Child_frame_id == secondTransformId)
                            transforms.Enqueue((pose.Header.Frame_id, pose.Child_frame_id, pose.Transform.Rotation.W));
                        if (pose.Child_frame_id == transformId)
                            transformStamps.Enqueue((pose.Header.Stamp.Sec, pose.Header.Stamp.Nanosec, pose.Transform.Translation.X));
                        if (pose.Child_frame_id == cloudId)
                        {
                            var (translation, rotation) = (pose.Transform.Translation, pose.Transform.Rotation);
                            cloudAnchors.Enqueue((pose.Header.Frame_id, pose.Header.Stamp.Sec,
                                new Vector3((float)translation.X, (float)translation.Y, (float)translation.Z),
                                new Quaternion((float)rotation.X, (float)rotation.Y, (float)rotation.Z, (float)rotation.W)));
                        }
                    }
                });

                var jpg = new byte[] { 0xff, 0xd8, 0x33, 0xff, 0xd9 };
                var rgb = new byte[] { 1, 2, 3, 50, 51, 52 };
                var imageFrame = new SensorCompressedImageFrame(stamp, cameraId, jpg, "jpeg");
                var rawFrame = new SensorRawImageFrame(stamp, cameraId, 2, 1, rgb, "rgb8", true);
                var k = new[] { 125d, 0, 1, 0, 126, 0.5, 0, 0, 1 };
                var infoFrame = new SensorCameraInfoFrame(stamp, cameraId, 2, 1, "plumb_bob",
                    Array.Empty<double>(), k, new double[9], new double[12]);

                provider.enabled = true;
                Assert.That(Ros2NativeOutputPolicy.Enabled, Is.True);
                var deadline = Time.realtimeSinceStartupAsDouble + 20;
                var nextSample = 0d;
                while (Time.realtimeSinceStartupAsDouble < deadline)
                {
                    var now = Time.realtimeSinceStartupAsDouble;
                    if (now >= nextSample)
                    {
                        nextSample = now + 0.05;
                        CameraFrameHandler<SensorCompressedImageFrame>(camera, nameof(camera.SensorCompressedImageReady))?.Invoke(imageFrame);
                        CameraFrameHandler<SensorRawImageFrame>(camera, nameof(camera.SensorRawImageReady))?.Invoke(rawFrame);
                        CameraFrameHandler<SensorCameraInfoFrame>(info, nameof(info.SensorCameraInfoReady))?.Invoke(infoFrame);
                        InvokeTransformUpdate(transformSource);
                        InvokeTransformUpdate(secondTransformSource);
                    }
                    if (!compressed.IsEmpty && !raw.IsEmpty && !calibration.IsEmpty
                        && transforms.Any(frame => frame.Child == cameraId)
                        && transforms.Any(frame => frame.Child == transformId)
                        && transforms.Any(frame => frame.Child == secondTransformId))
                        break;
                    yield return null;
                }

                Assert.That(compressed.TryDequeue(out var compressedMessage), Is.True, compressedTopic);
                Assert.That((compressedMessage.Sec, compressedMessage.Format), Is.EqualTo((1702345678, "jpeg")));
                Assert.That(compressedMessage.Data, Is.EqualTo(jpg));
                Assert.That(raw.TryDequeue(out var rawMessage), Is.True, rawTopic);
                Assert.That((rawMessage.Width, rawMessage.Height, rawMessage.Step, rawMessage.Endian, rawMessage.Encoding),
                    Is.EqualTo((2u, 1u, 6u, (byte)1, "rgb8")));
                Assert.That(rawMessage.Data, Is.EqualTo(rgb));
                Assert.That(calibration.TryDequeue(out var infoMessage), Is.True, infoTopic);
                Assert.That(infoMessage, Is.EqualTo((2u, 1u, 125d, "plumb_bob")));
                Assert.That(transforms.Any(frame => frame == (anchorParent, cameraId, 1d)), Is.True,
                    "The CameraInfo binding did not publish its /tf anchor.");
                Assert.That(transforms.Any(frame => frame == ("unity_world", transformId, 1d)), Is.True,
                    "The Transform binding did not publish its /tf frame.");

                // ROS 2 stores the seconds as int32, so later times stay at the last value it can represent.
                Application.logMessageReceived += countClampWarnings;
                void PublishTime(FoxgloveTransformPublisher source, ulong seconds, double x)
                    => FrameTransformHandler(source).Invoke(new FrameTransformMessage
                    {
                        Timestamp = new FoxgloveTime { Sec = seconds, Nsec = 100 },
                        ParentFrameId = "unity_world",
                        ChildFrameId = transformId,
                        Translation = new FoxgloveVector3 { X = x },
                    });
                PublishTime(transformSource, int.MaxValue, 1);
                Assert.That(clampWarnings, Is.Zero);
                PublishTime(transformSource, int.MaxValue + 1UL, 2);
                PublishTime(secondTransformSource, int.MaxValue + 1UL, 3);
                Assert.That(clampWarnings, Is.EqualTo(1), "All bindings together warn once.");
                deadline = Time.realtimeSinceStartupAsDouble + 5;
                while (transformStamps.Count(stamped => stamped.X > 0) < 3 && Time.realtimeSinceStartupAsDouble < deadline)
                    yield return null;
                Assert.That(transformStamps.Where(stamped => stamped.X > 0).OrderBy(stamped => stamped.X), Is.EqualTo(new[]
                {
                    (int.MaxValue, 100u, 1d),
                    (int.MaxValue, 999_999_999u, 2d),
                    (int.MaxValue, 999_999_999u, 3d)
                }));

                var imuFrame = new ImuNativeFrame(stamp, "imu", System.Numerics.Vector3.Zero,
                    System.Numerics.Vector3.Zero, System.Numerics.Quaternion.Identity, true);
                var imuHandler = (Action<ImuNativeFrame>)typeof(VirtualImu)
                    .GetField(nameof(imu.ImuNativeFrameReady), BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(imu);
                Assert.That(imuHandler, Is.Not.Null, "The IMU binding is not subscribed.");
                imuHandler.Invoke(imuFrame);

                host.transform.SetPositionAndRotation(new Vector3(1f, 2f, 3f), Quaternion.Euler(40f, 50f, 60f));
                var fields = new[]
                {
                    new PointCloudPackedField("x", 0, PointCloudPackedNumericType.Float32),
                    new PointCloudPackedField("y", 4, PointCloudPackedNumericType.Float32)
                };
                var points = Enumerable.Range(1, 16).Select(value => (byte)value).ToArray();
                var deskewedPoints = points.Reverse().ToArray();
                var cloudHandler = (Action<PackedPointCloudFrame>)typeof(FoxglovePointCloudPublisher)
                    .GetField(nameof(pointCloud.PackedPointCloudFrameReady), BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(pointCloud);
                Assert.That(cloudHandler, Is.Not.Null, "The PointCloud2 binding is not subscribed.");
                deadline = Time.realtimeSinceStartupAsDouble + 10;
                while ((clouds.Select(cloud => cloud.Topic).Distinct().Count() < 2 || cloudAnchors.IsEmpty)
                    && Time.realtimeSinceStartupAsDouble < deadline)
                {
                    // A frame without a topic uses the configured one.
                    cloudHandler.Invoke(new PackedPointCloudFrame(stamp, cloudId, 1, 2, fields, 8, points, true));
                    cloudHandler.Invoke(new PackedPointCloudFrame(stamp, cloudId, 1, 2, fields, 8, deskewedPoints, true, deskewedTopic));
                    yield return new WaitForSecondsRealtime(0.05f);
                }
                foreach (var (topic, data) in new[] { (cloudTopic, points), (deskewedTopic, deskewedPoints) })
                {
                    var cloud = clouds.FirstOrDefault(received => received.Topic == topic);
                    Assert.That((cloud.Topic, cloud.Sec, cloud.Height, cloud.Width, cloud.PointStep, cloud.Fields),
                        Is.EqualTo((topic, 1702345678, 1u, 2u, 8u, "x0,y4")));
                    Assert.That(cloud.Data, Is.EqualTo(data), topic);
                }
                var (position, orientation) = (host.transform.position, host.transform.rotation);
                var (offset, turn) = (pointCloud.PackedPointCloudTfTranslation, pointCloud.PackedPointCloudTfRotationRos);
                var anchor = PackedPointCloudTfAnchorResolver.Resolve(
                    position.x, position.y, position.z, orientation.x, orientation.y, orientation.z, orientation.w,
                    offset.x, offset.y, offset.z, turn.x, turn.y, turn.z, turn.w);
                Assert.That(cloudAnchors.TryDequeue(out var cloudAnchor), Is.True, "The PointCloud2 binding did not publish its /tf anchor.");
                Assert.That(cloudAnchor, Is.EqualTo((anchorParent, 1702345678,
                    new Vector3(anchor.TranslationX, anchor.TranslationY, anchor.TranslationZ),
                    new Quaternion(anchor.RotationX, anchor.RotationY, anchor.RotationZ, anchor.RotationW))));

                var nativeNodes = NativeNodes(activeBridges, host);
                Assert.That(nativeNodes, Has.Length.EqualTo(6).And.None.Null);
                for (var scan = 0; scan < 3; scan++)
                {
                    Object.Destroy(new GameObject("NativeBridgeHierarchyChange"));
                    yield return new WaitForSecondsRealtime(0.6f);
                    Assert.That(NativeNodes(activeBridges, host), Is.EqualTo(nativeNodes),
                        "A scan or a hierarchy change replaced a native publisher that was in use.");
                }

                var settings = PointCloudPublishersFollowTheSettings(activeBridges, pointCloud, deskewedTopic, node, (topic, second) =>
                    cloudHandler.Invoke(new PackedPointCloudFrame((ulong)second * 1_000_000_000UL, cloudId, 1, 2, fields, 8, points, true, topic)));
                while (settings.MoveNext())
                    yield return settings.Current;

                provider.enabled = false;
                var retireDeadline = Time.realtimeSinceStartupAsDouble + 5;
                while (Time.realtimeSinceStartupAsDouble < retireDeadline
                    && CameraFrameHandler<SensorRawImageFrame>(camera, nameof(camera.SensorRawImageReady)) != null)
                    yield return null;
                Assert.That(Ros2NativeOutputPolicy.Enabled, Is.False);
                Assert.That(CameraFrameHandler<SensorRawImageFrame>(camera, nameof(camera.SensorRawImageReady)), Is.Null);
                Assert.That(CameraFrameHandler<SensorCompressedImageFrame>(camera, nameof(camera.SensorCompressedImageReady)), Is.Null);
                Assert.That(CameraFrameHandler<SensorCameraInfoFrame>(info, nameof(info.SensorCameraInfoReady)), Is.Null);
            }
            finally
            {
                Application.logMessageReceived -= countClampWarnings;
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

        private static void StartNativeBridge(
            string name,
            ICollection<GameObject> created,
            ICollection<GameObject> activeBridges)
        {
            var type = typeof(Ros2NativeOutputPolicy).Assembly.GetType(
                "Unity2Foxglove.Ros2ForUnity.Native." + name, throwOnError: true);
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var instance = type.GetField("_instance", flags);
            var existing = (Component)instance.GetValue(null);
            type.GetMethod("Bootstrap", flags).Invoke(null, null);
            var active = (Component)instance.GetValue(null);
            Assert.That(active != null && active.gameObject.activeInHierarchy, Is.True, name);
            activeBridges.Add(active.gameObject);
            if (existing == null)
                created.Add(active.gameObject);
        }

        private static void PrepareNativeBridge(GameObject bridge)
        {
            var type = bridge.GetComponent<MonoBehaviour>().GetType();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var ensure = type.GetMethod("EnsureRos2UnityReady", flags);
            var refresh = type.GetMethod("RefreshBindings", flags);
            Assert.That(ensure, Is.Not.Null, type.Name);
            Assert.That(refresh, Is.Not.Null, type.Name);
            Assert.That((bool)ensure.Invoke(bridge.GetComponent(type), null), Is.True, type.Name);
            refresh.Invoke(bridge.GetComponent(type), null);
        }

        private static object[] NativeNodes(IEnumerable<GameObject> bridges, GameObject host)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            return bridges.Select(bridge => bridge.GetComponent<MonoBehaviour>())
                .SelectMany(bridge => bridge.GetType().GetFields(flags).Select(field => field.GetValue(bridge)))
                .OfType<IDictionary>()
                .SelectMany(bindings => bindings.Values.Cast<object>())
                .Where(binding => ((Component)binding.GetType().GetField("_source", flags).GetValue(binding))
                    .gameObject == host)
                .Select(binding => (binding.GetType().GetField("_node", flags)
                    ?? binding.GetType().GetField("Node", flags)).GetValue(binding))
                .ToArray();
        }

        private static Action<FrameTransformMessage> FrameTransformHandler(
            FoxgloveTransformPublisher source)
        {
            var field = typeof(FoxgloveTransformPublisher).GetField(
                nameof(source.FrameTransformReady),
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, nameof(source.FrameTransformReady));
            return (Action<FrameTransformMessage>)field.GetValue(source);
        }

        private static void InvokeTransformUpdate(FoxgloveTransformPublisher source)
        {
            var update = typeof(FoxgloveTransformPublisher).GetMethod(
                "Update",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(update, Is.Not.Null);
            update.Invoke(source, null);
        }

        private static Action<T> CameraFrameHandler<T>(FoxglovePublisherBase source, string eventName)
        {
            var owner = source is FoxgloveCameraInfoPublisher
                ? typeof(FoxgloveCameraInfoPublisher)
                : typeof(FoxgloveCameraPublisher);
            var field = owner.GetField(eventName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, eventName);
            return (Action<T>)field.GetValue(source);
        }

        /// <summary>The native bridges would make the cameras of the scene render, which needs a graphics device.</summary>
        internal static void DisableSceneCameras(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var camera in root.GetComponentsInChildren<FoxgloveCameraPublisher>(true))
                    camera.enabled = false;
            }
        }

        private static void SetNativeFixtureField(Type owner, object target, string name, object value)
        {
            var field = owner.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, name);
            field.SetValue(target, value);
        }

        private sealed class HeadlessCameraEventSource : FoxgloveCameraPublisher
        {
            protected override void OnEnable() { }
            protected override void OnDisable() { }
        }
    }
}
#endif
