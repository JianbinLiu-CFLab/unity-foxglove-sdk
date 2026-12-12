using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using ROS2;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.Camera;
using Unity2Foxglove.Ros2ForUnity.Native;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Unity2Foxglove.Tests.PlayMode.Ros2ForUnity
{
    [Category("DirectoryValidationMigration")]
    public sealed class NativePublisherDeliveryTests
    {
        [UnityTest]
        public IEnumerator OptionalProviderDeliversCameraAndTransformFrames()
        {
            var suffix = Guid.NewGuid().ToString("N");
            var cameraId = "camera_" + suffix;
            var transformId = "transform_" + suffix;
            var prefix = "/u2f_test/native_" + suffix;
            var compressedTopic = prefix + "/image/compressed";
            var rawTopic = prefix + "/image";
            var infoTopic = prefix + "/camera_info";
            const string anchorParent = "test_vehicle";
            const ulong stamp = 1_702_345_678_456_000_000;
            var host = new GameObject(nameof(NativePublisherDeliveryTests));
            host.SetActive(false);

            var compressed = new ConcurrentQueue<(int Sec, string Format, byte[] Data)>();
            var raw = new ConcurrentQueue<(uint Width, uint Height, uint Step, byte Endian, string Encoding, byte[] Data)>();
            var calibration = new ConcurrentQueue<(uint Width, uint Height, double Fx, string Distortion)>();
            var transforms = new ConcurrentQueue<(string Parent, string Child, double W)>();
            ROS2UnityComponent executor = null;
            ROS2Node node = null;

            try
            {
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
                host.SetActive(true);
                Assert.That(Ros2NativeOutputPolicy.Enabled, Is.False);
                Assert.That(CameraFrameHandler<SensorRawImageFrame>(camera, nameof(camera.SensorRawImageReady)), Is.Null);

                executor = Object.FindFirstObjectByType<ROS2UnityComponent>();
                if (executor == null)
                    executor = host.AddComponent<ROS2UnityComponent>();
                var startupDeadline = Time.realtimeSinceStartupAsDouble + 15;
                while (!executor.Ok() && Time.realtimeSinceStartupAsDouble < startupDeadline)
                    yield return null;
                Assert.That(executor.Ok(), Is.True, "The native R2FU executor did not initialize.");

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
                node.CreateSubscription<tf2_msgs.msg.TFMessage>("/tf", message =>
                {
                    foreach (var pose in message.Transforms)
                    {
                        if (pose.Child_frame_id == cameraId || pose.Child_frame_id == transformId)
                            transforms.Enqueue((pose.Header.Frame_id, pose.Child_frame_id, pose.Transform.Rotation.W));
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
                    }
                    if (!compressed.IsEmpty && !raw.IsEmpty && !calibration.IsEmpty
                        && transforms.Any(frame => frame.Child == cameraId)
                        && transforms.Any(frame => frame.Child == transformId))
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
                if (node != null && executor != null)
                    executor.RemoveNode(node);
                host.SetActive(false);
                Object.Destroy(host);
            }

            yield return null;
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
            protected override void Update() { }
        }
    }
}
