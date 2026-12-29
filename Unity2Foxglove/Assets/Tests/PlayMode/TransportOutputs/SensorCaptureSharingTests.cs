using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.Camera;
using Unity.FoxgloveSDK.Schemas.Imu;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using UnityEngine;
using UnityEngine.TestTools;
using static Unity2Foxglove.Tests.PlayMode.TransportOutputHost;

namespace Unity2Foxglove.Tests.PlayMode
{
    [Category("TransportOutputs")]
    public sealed class SensorCaptureSharingTests
    {
        private const int WallLayer = 8;
        private float _timeScale;
        private SensorRig _rig;

        [SetUp]
        public void StopTheClock()
        {
            _timeScale = Time.timeScale;
            Time.timeScale = 0f;
        }

        [TearDown]
        public void RestoreTheClockAndTheScene()
        {
            Time.timeScale = _timeScale;
            _rig?.Dispose();
            _rig = null;
        }

        [UnityTest]
        [Category("GraphicsAcceptance")]
        public IEnumerator CameraFrameIsReadBackAndEncodedOnceForBothOutputs() => CaptureCamera(true, true);

        [UnityTest]
        [Category("GraphicsAcceptance")]
        public IEnumerator CameraCapturesForTheOtherOutputWithoutWebSocket() => CaptureCamera(false, true);

        [UnityTest]
        [Category("GraphicsAcceptance")]
        public IEnumerator CameraWithoutASelectedOutputStaysIdle() => CaptureCamera(false, false);

        [UnityTest]
        public IEnumerator ScanAndImuAreCapturedOnceForBothOutputs() => CaptureScanAndImu(true, true);

        [UnityTest]
        public IEnumerator ScanAndImuReachTheOtherOutputWithoutWebSocket() => CaptureScanAndImu(false, true);

        [UnityTest]
        public IEnumerator ScanAndImuWithoutASelectedOutputStayIdle() => CaptureScanAndImu(false, false);

        [UnityTest]
        public IEnumerator PackedScanIsSharedWithANativeListener() => CapturePackedScan(true, false);

        [UnityTest]
        public IEnumerator PackedScanNeedsNoNativeListener() => CapturePackedScan(false, false);

        [UnityTest]
        public IEnumerator MotionCompensatedScanIsSharedWithANativeListener() => CapturePackedScan(true, true);

        [UnityTest]
        public IEnumerator MotionCompensatedScanNeedsNoNativeListener() => CapturePackedScan(false, true);

        [UnityTest]
        public IEnumerator ScenePublishersSendOneValueWithTheRecordedTime()
        {
            var rig = StartRig(webSocket: true, selected: true);
            yield return null;
            var transform = rig.AddPublisher<FoxgloveTransformPublisher>("/tf");
            var lens = rig.AddPublisher<FoxgloveCameraCalibrationPublisher>("/lens");
            SetPrivate(lens, "_sourceCamera", rig.AddCamera());
            SetPrivate(lens, "_widthOverride", 64u);
            SetPrivate(lens, "_heightOverride", 48u);
            var cube = rig.AddPublisher<FoxgloveSceneCubePublisher>("/scene");
            var scan = rig.AddPublisher<FoxgloveLaserScanPublisher>("/scan");
            rig.Sensors.SetActive(true);
            yield return null;

            foreach (var publisher in new FoxglovePublisherBase[] { transform, lens, cube, scan })
                PublishOnce(publisher, "Update");

            rig.Stop();
            foreach (var topic in new[] { "/tf", "/lens", "/scene", "/scan" })
            {
                var delivered = rig.Delivered(topic).Single();
                Assert.That(delivered.Sequence, Is.EqualTo(1UL), topic);
                Assert.That(rig.Host.ReadRecording(topic).Single().LogTime, Is.EqualTo(delivered.Time), topic);
            }
        }

        private IEnumerator CaptureCamera(bool webSocket, bool selected)
        {
            Assert.That(SystemInfo.supportsAsyncGPUReadback, Is.True, "A graphics device with GPU readback is required.");
            var rig = StartRig(webSocket, selected);
            yield return null;
            rig.AddCamera();
            var image = rig.AddPublisher<FoxgloveCameraPublisher>("/image");
            SetPrivate(image, "_width", 64);
            SetPrivate(image, "_height", 48);
            SetPrivate(image, "_useAsyncJpeg", webSocket);
            SetPrivate(image, "_mainLoopCaptureCooldownThresholdMs", 0f);
            var nativeFrames = new List<SensorCompressedImageFrame>();
            if (webSocket)
                image.SensorCompressedImageReady += nativeFrames.Add;
            rig.Sensors.SetActive(true);
            yield return null;

            PublishOnce(image, "LateUpdate");
            yield return WaitUntil(() => !selected || rig.Delivered("/image").Any());

            var resources = GetPrivate(image, "_captureResources");
            Assert.That(GetPrivate(resources, "_readbackCount"), Is.EqualTo(selected ? 1 : 0));
            var worker = GetPrivate(GetPrivate(image, "_jpegPublishPipeline"), "_jpegPipeline");
            Assert.That(GetPrivate(resources, "_synchronousEncodeCount"), Is.EqualTo(selected && !webSocket ? 1 : 0));
            Assert.That(worker == null ? 0 : GetPrivate(worker, "_workerEncodeCount"), Is.EqualTo(webSocket ? 1 : 0));
            rig.Stop();
            Assert.That(rig.Delivered("/image").Count(), Is.EqualTo(selected ? 1 : 0));
            Assert.That(nativeFrames, Has.Count.EqualTo(webSocket ? 1 : 0));
            if (!webSocket)
                yield break;
            var delivered = rig.Delivered("/image").Single();
            var recorded = rig.Host.ReadRecording("/image").Single();
            var message = Foxglove.CompressedImage.Parser.ParseFrom(recorded.Data);
            Assert.That(recorded.LogTime, Is.EqualTo(delivered.Time));
            Assert.That(nativeFrames[0].UnixNs, Is.EqualTo(delivered.Time));
            Assert.That(message.Data.ToByteArray(), Is.EqualTo(nativeFrames[0].Data));
            Assert.That(((Foxglove.CompressedImage)delivered.Value).Data, Is.EqualTo(message.Data));
        }

        private IEnumerator CaptureScanAndImu(bool webSocket, bool selected)
        {
            var rig = StartRig(webSocket, selected);
            yield return null;
            var cloud = rig.AddPublisher<FoxglovePointCloudPublisher>("/points");
            SetPrivate(cloud, "_outputMode", PointCloudOutputMode.Raw);
            SetPrivate(cloud, "_publishRateHz", 0f);
            var lidar = rig.AddLidar(cloud);
            rig.Sensors.AddComponent<Rigidbody>().isKinematic = true;
            var imu = rig.Sensors.AddComponent<VirtualImu>();
            SetPrivate(imu, "_manager", rig.Host.Manager);
            SetPrivate(imu, "_topic", "/imu");
            SetPrivate(imu, "_targetRateHz", 0);
            var nativeImu = new List<ImuNativeFrame>();
            if (webSocket)
                imu.ImuNativeFrameReady += nativeImu.Add;
            rig.Enclose(leaveFrontOpen: false);
            rig.Sensors.SetActive(true);
            yield return null;

            InvokePrivate(imu, "FixedUpdate");
            InvokePrivate(imu, "FixedUpdate");
            Assert.That(GetPrivate(imu, "_hasLastVelocity"), Is.EqualTo(selected), "An idle IMU must not sample the body.");
            InvokePrivate(imu, "Update");
            SetPrivate(cloud, "_publishOnEnable", true);
            yield return Scan(lidar, selected);
            if (!rig.Delivered("/points").Any())
                InvokePrivate(cloud, "Update");
            SetPrivate(cloud, "_publishOnEnable", false);

            Assert.That(GetPrivate(GetPrivate(lidar, "_scanScheduler"), "_nextPendingScanId"), Is.EqualTo(selected ? 1 : 0));
            rig.Stop();
            Assert.That(rig.Delivered("/points").Count(), Is.EqualTo(selected ? 1 : 0));
            var measurements = rig.Delivered(imu.ImuNativeTopic).ToArray();
            Assert.That(measurements, Has.Length.EqualTo(selected ? 1 : 0));
            Assert.That(nativeImu, Has.Count.EqualTo(webSocket ? 1 : 0));
            if (selected)
            {
                Assert.That(lidar.LastFrame.Points, Is.Not.Empty);
                Assert.That(rig.Delivered("/points").Single().Time, Is.EqualTo(lidar.LastFrame.UnixNs));
                Assert.That(((ImuNativeFrame)measurements[0].Value).UnixNs, Is.EqualTo(measurements[0].Time));
            }
            if (!webSocket)
                yield break;
            var recorded = rig.Host.ReadRecording("/points").Single();
            Assert.That(recorded.LogTime, Is.EqualTo(lidar.LastFrame.UnixNs));
            Assert.That(rig.Delivered("/points").Single().Value,
                Is.EqualTo(Foxglove.PointCloud.Parser.ParseFrom(recorded.Data)));
            Assert.That(nativeImu[0], Is.SameAs(measurements[0].Value));
            Assert.That(rig.Host.ReadRecording("/imu").Single().LogTime, Is.EqualTo(measurements[0].Time));
        }

        private IEnumerator CapturePackedScan(bool nativeListener, bool motionCompensated)
        {
            var rig = StartRig(webSocket: false, selected: true);
            yield return null;
            var cloud = rig.AddPublisher<FoxglovePointCloudPublisher>("/points");
            SetPrivate(cloud, "_outputMode", PointCloudOutputMode.PackedPointCloud);
            SetPrivate(cloud, "_publishRateHz", 0f);
            if (motionCompensated)
            {
                SetPrivate(cloud, "_enableMotionCompensation", true);
                SetPrivate(cloud, "_motionCompensationOutputPolicy", PointCloudMotionCompensationOutputPolicy.ReplaceOutput);
                SetPrivate(cloud, "_motionCompensationReferenceTime", PointCloudMotionCompensationReferenceTime.ScanEnd);
            }
            var nativeFrames = new List<(ulong Time, byte[] Data, bool Compensated)>();
            if (nativeListener)
                cloud.PackedPointCloudFrameReady += frame => nativeFrames.Add(
                    (frame.UnixNs, (byte[])frame.Data.Clone(), frame.IsMotionCompensatedVisualization));
            var lidar = rig.AddLidar(cloud);
            rig.Enclose(leaveFrontOpen: true);
            rig.Sensors.SetActive(true);
            yield return null;

            SetPrivate(cloud, "_publishOnEnable", nativeListener);
            yield return Scan(lidar, true);
            yield return WaitUntil(() => rig.Delivered("/points").Any());

            Assert.That(GetPrivate(GetPrivate(lidar, "_scanScheduler"), "_nextPendingScanId"), Is.EqualTo(1));
            rig.Stop();
            var delivered = rig.Delivered("/points").Single();
            var points = (PackedPointCloudFrame)delivered.Value;
            Assert.That(points.ValidCount, Is.Positive);
            Assert.That(points.IsMotionCompensatedVisualization, Is.EqualTo(motionCompensated));
            Assert.That(delivered.Time, Is.EqualTo(points.UnixNs));
            if (motionCompensated)
                Assert.That(points.UnixNs, Is.GreaterThan(lidar.LastFrame.UnixNs));
            else
                Assert.That(points.UnixNs, Is.EqualTo(lidar.LastFrame.UnixNs));
            Assert.That(nativeFrames, Has.Count.EqualTo(nativeListener ? 1 : 0));
            if (!nativeListener)
                yield break;
            Assert.That(nativeFrames[0].Time, Is.EqualTo(points.UnixNs));
            Assert.That(nativeFrames[0].Data, Is.EqualTo(points.Data));
            Assert.That(nativeFrames[0].Compensated, Is.EqualTo(motionCompensated));
        }

        private SensorRig StartRig(bool webSocket, bool selected)
        {
            _rig = new SensorRig(webSocket, selected);
            _rig.Host.Start();
            Assert.That(_rig.Host.Manager.IsRunning, Is.EqualTo(webSocket));
            Assert.That(_rig.Host.Manager.ActiveTerunTransportSession, Is.Not.Null);
            return _rig;
        }

        private static void PublishOnce(FoxglovePublisherBase publisher, string tick)
        {
            SetPrivate(publisher, "_publishOnEnable", true);
            InvokePrivate(publisher, tick);
            SetPrivate(publisher, "_publishOnEnable", false);
        }

        private static IEnumerator Scan(VirtualLidar lidar, bool expectFrame)
        {
            InvokePrivate(lidar, "FixedUpdate");
            SetPrivate(lidar, "_prevFixedTime", Time.fixedTimeAsDouble - 0.11);
            InvokePrivate(lidar, "FixedUpdate");
            if (!expectFrame)
                yield break;
            yield return WaitUntil(() =>
            {
                if (lidar.LastFrame == null)
                    InvokePrivate(lidar, "FixedUpdate");
                return lidar.LastFrame != null;
            });
        }

        private static IEnumerator WaitUntil(Func<bool> condition)
        {
            var deadline = Time.realtimeSinceStartupAsDouble + 15;
            while (!condition())
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline), "The capture did not finish.");
                yield return null;
            }
        }

        private sealed class SensorRig : IDisposable
        {
            private readonly TransportOutputProbe _probe = new TransportOutputProbe();

            internal SensorRig(bool webSocket, bool selected)
            {
                Host = new TransportOutputHost("sensor-output-manager", webSocket);
                Host.Manager.RegisterTerunTransportProvider(_probe);
                var ids = new List<string>();
                if (webSocket)
                    ids.Add(FoxgloveWebSocketTransport.Id);
                if (selected)
                    ids.Add(_probe.Id.Value);
                Host.Select(ids.ToArray());
                Sensors = new GameObject("sensor-output-rig");
                Sensors.SetActive(false);
            }

            internal TransportOutputHost Host { get; }
            internal GameObject Sensors { get; }

            internal IEnumerable<TransportOutputSample> Delivered(string topic)
                => _probe.Sessions.SelectMany(session => session.Samples).Where(sample => sample.Topic == topic);

            internal Camera AddCamera()
            {
                var camera = Sensors.AddComponent<Camera>();
                camera.enabled = false;
                return camera;
            }

            internal T AddPublisher<T>(string topic) where T : FoxglovePublisherBase
            {
                var publisher = Sensors.AddComponent<T>();
                SetPrivate(publisher, "_manager", Host.Manager);
                SetPrivate(publisher, "_topic", topic);
                SetPrivate(publisher, "_publishOnEnable", false);
                SetPrivate(publisher, "_encodingOverride", PublisherEncodingOverride.Protobuf);
                SetPrivate(publisher, "_publishRateSource", PublisherRateSource.OverrideLocal);
                SetPrivate(publisher, "_publishRateHz", 1000f);
                return publisher;
            }

            internal VirtualLidar AddLidar(FoxglovePointCloudPublisher cloud)
            {
                var lidar = Sensors.AddComponent<VirtualLidar>();
                SetPrivate(lidar, "_manager", Host.Manager);
                SetPrivate(lidar, "_pointCloudPublisher", cloud);
                SetPrivate(lidar, "_profileSource", VirtualLidar.ProfileSource.Custom);
                SetPrivate(lidar, "_customPixelsPerColumn", 2);
                SetPrivate(lidar, "_customColumnsPerFrame", 16);
                SetPrivate(lidar, "_customScanRateHz", 10f);
                SetPrivate(lidar, "_columnStep", 1);
                SetPrivate(lidar, "_layerMask", (LayerMask)(1 << WallLayer));
                return lidar;
            }

            internal void Enclose(bool leaveFrontOpen)
            {
                foreach (var axis in new[] { Vector3.right, Vector3.up, Vector3.forward })
                foreach (var side in new[] { -1, 1 })
                {
                    if (leaveFrontOpen && axis == Vector3.forward && side > 0)
                        continue;
                    var wall = new GameObject("sensor-output-wall") { layer = WallLayer };
                    wall.transform.SetParent(Host.Root.transform);
                    wall.transform.position = axis * (5 * side);
                    wall.AddComponent<BoxCollider>().size = Vector3.one * 11 - axis * 10.9f;
                }
                Physics.SyncTransforms();
            }

            internal void Stop()
            {
                Sensors.SetActive(false);
                Host.Root.SetActive(false);
            }

            public void Dispose()
            {
                UnityEngine.Object.DestroyImmediate(Sensors);
                Host.Dispose();
            }
        }
    }
}
