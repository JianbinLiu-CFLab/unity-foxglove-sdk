// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using UnityEngine;
using UnityEngine.TestTools;

namespace Unity.FoxgloveSDK.Rerun.PlayModeTests
{
    public sealed class RerunSensorPlayModeTests
    {
        [UnityTest]
        public IEnumerator DualOutputSharesOneSensorCapture() => CaptureSensors(true, true);

        [UnityTest]
        public IEnumerator RerunOnlyCapturesWithoutSubscribers() => CaptureSensors(false, true);

        [UnityTest]
        public IEnumerator UnselectedSensorsStayIdle() => CaptureSensors(false, false);

        [UnityTest]
        public IEnumerator PackedLidarSharesNativeReturns() => CaptureSensors(false, true, true);

        [UnityTest]
        public IEnumerator SourceDrivenPackedLidarNeedsNoNativeSubscriber()
            => CaptureSensors(false, true, true, true);

        internal static IEnumerator CaptureSensors(bool paired, bool selected, bool packed = false,
            bool providerOnly = false, bool replace = false)
        {
            Assert.That(SystemInfo.supportsAsyncGPUReadback, Is.True, "A graphics device with GPU readback is required.");
            var destination = Environment.GetEnvironmentVariable("RERUN_SENSOR_CAPTURE_DIR");
            var root = Path.Combine(destination ?? Application.temporaryCachePath,
                (replace ? (providerOnly ? "replace-" : "shared-") : providerOnly ? "source-" : packed ? "packed-" : paired ? "paired-" : selected ? "solo-" : "idle-") + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var host = new GameObject("sensor-manager");
            var rig = new GameObject("rig");
            host.SetActive(false);
            rig.SetActive(false);
            var originalScale = Time.timeScale;
            try
            {
                Time.timeScale = 0;
                var manager = host.AddComponent<FoxgloveManager>();
                var unityFrame = !paired && !packed;
                if (unityFrame)
                {
                    AssignSensor(manager, "_outputCoordinateMode", CoordinateMode.LeftHand);
                    rig.transform.position = Vector3.forward;
                }
                var provider = host.AddComponent<RerunTransportProvider>();
                provider.ConfigureFileOnly("unity-sensors", Path.Combine(root, "sensors.rrd"), 128, 8, 5000);
                var ids = new List<string>();
                if (paired) ids.Add(FoxgloveWebSocketTransport.Id);
                if (selected) ids.Add(provider.Id.Value);
#if RERUN_SENSOR_BRIDGE_TEST
                var bridge = paired ? new RerunSensorBridgeProbe(host.transform) : null;
                if (bridge != null)
                {
                    manager.RegisterFoxRunTransportProvider(bridge);
                    ids.Add(bridge.Id.Value);
                }
#endif
                manager.ConfigureFoxRunTransports(ids, false, null);
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                AssignSensor(manager, "_port", ((IPEndPoint)listener.LocalEndpoint).Port);
                listener.Stop();
                AssignSensor(manager, "_foxgloveOutputEnabled", paired);
                AssignSensor(manager, "_enableRecording", paired);
                AssignSensor(manager, "_recordingDirectory", root);
                host.SetActive(true);
                yield return null;
                Assert.That(manager.LastFoxRunTransportSessionCaptureError, Is.Null);
                Assert.That(manager.ActiveFoxRunTransportSession, Is.Not.Null);
                Assert.That(manager.IsRunning, Is.EqualTo(paired));

                var camera = rig.AddComponent<Camera>();
                camera.enabled = false;
                var image = AttachPublisher<FoxgloveCameraPublisher>(rig, manager, "/image");
                AssignSensor(image, "_width", 64);
                AssignSensor(image, "_height", 48);
                AssignSensor(image, "_useAsyncJpeg", paired);
                AssignSensor(image, "_mainLoopCaptureCooldownThresholdMs", 0f);
                AssignSensor(image, "_frameId", "eye");
                var lens = AttachPublisher<FoxgloveCameraCalibrationPublisher>(rig, manager, "/lens");
                AssignSensor(lens, "_sourceCamera", camera);
                AssignSensor(lens, "_widthOverride", 64u);
                AssignSensor(lens, "_heightOverride", 48u);
                AssignSensor(lens, "_frameId", "eye");
                var tf = AttachPublisher<FoxgloveTransformPublisher>(rig, manager, "/tf");
                AssignSensor(tf, "_childFrameId", "eye");
                var cube = AttachPublisher<FoxgloveSceneCubePublisher>(rig, manager, "/scene");
                AssignSensor(cube, "_frameId", "eye");
                AssignSensor(cube, "_entityId", "target");
                AssignSensor(cube, "_frameLocked", true);
                AssignSensor(cube, "_size", new Vector3(2, 4, 6));
                var scan = AttachPublisher<FoxgloveLaserScanPublisher>(rig, manager, "/scan");
                AssignSensor(scan, "_frameId", "eye");
                var cloud = AttachPublisher<FoxglovePointCloudPublisher>(rig, manager, "/points");
                AssignSensor(cloud, "_outputMode", packed ? PointCloudOutputMode.PackedPointCloud : PointCloudOutputMode.Raw);
                if (replace)
                {
                    AssignSensor(cloud, "_enableMotionCompensation", true);
                    AssignSensor(cloud, "_motionCompensationOutputPolicy", PointCloudMotionCompensationOutputPolicy.ReplaceOutput);
                    AssignSensor(cloud, "_motionCompensationReferenceTime", PointCloudMotionCompensationReferenceTime.ScanEnd);
                }
                var nativeCloud = new List<float>();
                var nativeFrames = 0;
                ulong nativeCloudTime = 0;
                bool nativeDeskewed = false;
                if (packed && !providerOnly)
                {
                    cloud.PackedPointCloudFrameReady += frame =>
                    {
                        nativeFrames++;
                        nativeCloudTime = frame.UnixNs;
                        nativeDeskewed = frame.IsMotionCompensatedVisualization;
                        nativeCloud.AddRange(CloudPositions(frame.Data, checked((int)frame.PointStep)));
                    };
                }
                AssignSensor(cloud, "_publishRateHz", 0f);
                var lidar = rig.AddComponent<VirtualLidar>();
                AssignSensor(lidar, "_manager", manager);
                AssignSensor(lidar, "_pointCloudPublisher", cloud);
                AssignSensor(lidar, "_frameId", "eye");
                AssignSensor(lidar, "_profileSource", VirtualLidar.ProfileSource.Custom);
                AssignSensor(lidar, "_customPixelsPerColumn", 2);
                AssignSensor(lidar, "_customColumnsPerFrame", 16);
                AssignSensor(lidar, "_customScanRateHz", 10f);
                AssignSensor(lidar, "_columnStep", 1);
                AssignSensor(lidar, "_layerMask", (LayerMask)(1 << 8));
                rig.AddComponent<Rigidbody>().isKinematic = true;
                var imu = rig.AddComponent<VirtualImu>();
                AssignSensor(imu, "_manager", manager);
                AssignSensor(imu, "_frameId", "eye");
                AssignSensor(imu, "_topic", "/imu");
                AssignSensor(imu, "_targetRateHz", 0);
                var images = new List<byte[]>();
                var nativeImu = new List<ulong>();
                if (paired)
                {
                    image.SensorCompressedImageReady += frame => images.Add(frame.Data);
                    imu.ImuNativeFrameReady += frame => nativeImu.Add(frame.UnixNs);
                }

                EncloseRig(host, packed);
                rig.SetActive(true);
                yield return null;
                TickOnce(tf);
                TickOnce(lens);
                TickOnce(cube);
                TickOnce(scan);
                TickOnce(image, "LateUpdate");
                RunSensorTick(imu, "FixedUpdate");
                RunSensorTick(imu, "FixedUpdate");
                RunSensorTick(imu, "Update");

                AssignSensor(cloud, "_publishOnEnable", !providerOnly);
                RunSensorTick(lidar, "FixedUpdate");
                AssignSensor(lidar, "_prevFixedTime", Time.fixedTimeAsDouble - 0.11);
                RunSensorTick(lidar, "FixedUpdate");
                var scheduler = SensorValue(lidar, "_scanScheduler");
                Assert.That(SensorValue(scheduler, "_nextPendingScanId"), Is.EqualTo(selected ? 1 : 0));
                var deadline = Time.realtimeSinceStartupAsDouble + 15;
                while (selected && lidar.LastFrame == null && Time.realtimeSinceStartupAsDouble < deadline)
                {
                    yield return null;
                    RunSensorTick(lidar, "FixedUpdate");
                }
                if (selected)
                {
                    Assert.That(lidar.LastFrame, Is.Not.Null);
                    if (!packed)
                        Assert.That(lidar.LastFrame.Points.Count, Is.Positive);
                    Assert.That(SensorValue(scheduler, "_nextPendingScanId"), Is.EqualTo(1));
                }
                if (packed)
                {
                    while ((ulong)SensorValue(cloud, "_ordinaryTransportSequence") == 0
                        && Time.realtimeSinceStartupAsDouble < deadline)
                        yield return null;
                    Assert.That(nativeFrames, Is.EqualTo(providerOnly ? 0 : 1));
                    if (!providerOnly)
                    {
                        Assert.That(nativeDeskewed, Is.EqualTo(replace));
                        if (replace)
                            Assert.That(nativeCloudTime, Is.GreaterThan(lidar.LastFrame.UnixNs));
                        else
                            Assert.That(nativeCloudTime, Is.EqualTo(lidar.LastFrame.UnixNs));
                        Assert.That(nativeCloud.Count, Is.Positive);
                    }
                }
                else if ((ulong)SensorValue(cloud, "_ordinaryTransportSequence") == 0)
                    RunSensorTick(cloud, "Update");
                Assert.That(SensorValue(cloud, "_ordinaryTransportSequence"), Is.EqualTo(selected ? 1UL : 0UL));
                AssignSensor(cloud, "_publishOnEnable", false);
                while (selected && (ulong)SensorValue(image, "_lastPublishedCaptureUnixNs") == 0
                    && Time.realtimeSinceStartupAsDouble < deadline)
                    yield return null;

                var resources = SensorValue(image, "_captureResources");
                Assert.That(SensorValue(resources, "_readbackCount"), Is.EqualTo(selected ? 1 : 0));
                var worker = SensorValue(SensorValue(image, "_jpegPublishPipeline"), "_jpegPipeline");
                var syncCount = (int)SensorValue(resources, "_synchronousEncodeCount");
                var asyncCount = worker == null ? 0 : (int)SensorValue(worker, "_workerEncodeCount");
                Assert.That(syncCount, Is.EqualTo(selected && !paired ? 1 : 0));
                Assert.That(asyncCount, Is.EqualTo(paired ? 1 : 0));
                Assert.That(images.Count, Is.EqualTo(paired ? 1 : 0));
                Assert.That(nativeImu.Count, Is.EqualTo(paired ? 1 : 0));
                if (paired)
                {
                    var contracts = (JToken)typeof(FoxgloveManager).GetMethod("HandleTopicContractRequest", Flags)
                        .Invoke(manager, new object[] { new JObject { ["topic"] = "/imu" } });
                    Assert.That((string)contracts["claims"].Single()["ownerKind"], Is.EqualTo("VirtualImu"));
                }
                Assert.That(SensorValue(imu, "_providerSequence"), Is.EqualTo(selected ? 1UL : 0UL));
#if RERUN_SENSOR_BRIDGE_TEST
                if (paired) bridge.VerifyBridgeCloud(root, lidar.LastFrame.UnixNs);
#endif
                rig.SetActive(false);
                host.SetActive(false);
                if (selected)
                    RerunSensorRecordings.Verify(root, paired, images.SingleOrDefault(), nativeImu.SingleOrDefault(),
                        packed && !providerOnly ? nativeCloud.ToArray() : null, nativeCloudTime, unityFrame,
                        replace ? lidar.LastFrame.UnixNs : 0);
                else
                    Assert.That(Directory.GetFiles(root), Is.Empty);
            }
            finally
            {
                Time.timeScale = originalScale;
                UnityEngine.Object.DestroyImmediate(rig);
                UnityEngine.Object.DestroyImmediate(host);
                if (destination == null)
                    Directory.Delete(root, true);
            }
        }

        private static T AttachPublisher<T>(GameObject rig, FoxgloveManager manager, string topic)
            where T : FoxglovePublisherBase
        {
            var publisher = rig.AddComponent<T>();
            AssignSensor(publisher, "_manager", manager);
            AssignSensor(publisher, "_topic", topic);
            AssignSensor(publisher, "_publishOnEnable", false);
            AssignSensor(publisher, "_encodingOverride", PublisherEncodingOverride.Protobuf);
            AssignSensor(publisher, "_publishRateSource", PublisherRateSource.OverrideLocal);
            AssignSensor(publisher, "_publishRateHz", 1000f);
            return publisher;
        }

        private static void TickOnce(FoxglovePublisherBase publisher, string method = "Update")
        {
            AssignSensor(publisher, "_publishOnEnable", true);
            RunSensorTick(publisher, method);
            AssignSensor(publisher, "_publishOnEnable", false);
        }

        internal static IEnumerable<float> CloudPositions(byte[] data, int stride)
        {
            Assert.That(stride, Is.GreaterThanOrEqualTo(12));
            Assert.That(data.Length % stride, Is.Zero);
            for (int i = 0; i < data.Length; i += stride)
            {
                var x = BitConverter.ToSingle(data, i);
                var y = BitConverter.ToSingle(data, i + 4);
                var z = BitConverter.ToSingle(data, i + 8);
                if (float.IsNaN(x) && float.IsNaN(y) && float.IsNaN(z)) continue;
                yield return -y;
                yield return z;
                yield return -x;
            }
        }

        private static void EncloseRig(GameObject host, bool leaveOpenSide)
        {
            foreach (var axis in new[] { Vector3.right, Vector3.up, Vector3.forward })
            foreach (var side in new[] { -1, 1 })
            {
                if (leaveOpenSide && axis == Vector3.forward && side > 0)
                    continue;
                var wall = new GameObject("range-target");
                wall.layer = 8;
                wall.transform.SetParent(host.transform);
                wall.transform.position = axis * (5 * side);
                wall.AddComponent<BoxCollider>().size = Vector3.one * 11 - axis * 10.9f;
            }
            Physics.SyncTransforms();
        }

        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;

        private static void RunSensorTick(object source, string name)
            => source.GetType().GetMethod(name, Flags).Invoke(source, null);

        private static FieldInfo SensorMember(object source, string name)
        {
            for (var type = source.GetType(); type != null; type = type.BaseType)
            {
                var field = type.GetField(name, Flags);
                if (field != null) return field;
            }
            throw new MissingFieldException(source.GetType().FullName, name);
        }

        private static void AssignSensor(object source, string name, object value)
            => SensorMember(source, name).SetValue(source, value);

        private static object SensorValue(object source, string name) => SensorMember(source, name).GetValue(source);
    }
}
