// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2ForUnity.Native;
using ROS2;
using sensor_msgs.msg;
using Xunit;

namespace UnityEngine
{
    public struct Color
    {
        public float r, g, b, a;
    }
}

namespace Unity.FoxgloveSDK.Rerun.UnitTests
{
    public sealed class RerunNativeIngressTests
    {
        [Fact]
        public void ThreeLiveSubscriptionsRecordWithoutEchoAndKeepDeliveringAfterStop()
        {
            var prefix = "/inbound_" + Guid.NewGuid().ToString("N");
            var manager = new FoxgloveManager();
            var ingress = new Ros2ForUnityIngressRouter();
            var unity = new ROS2UnityComponent();
            BridgeHarness cloud = null;
            var image = new Ros2ForUnityCompressedImageInboundBridge
                { gameObject = new UnityEngine.GameObject("image"), Topic = prefix + "/image" };
            var imu = new Ros2ForUnityImuInboundBridge
                { gameObject = new UnityEngine.GameObject("imu"), Topic = prefix + "/imu" };
            var imageCount = 0;
            var imuCount = 0;
            var observed = new int[3];
            var ready = new int[3];
            ROS2Node node = null;
            try
            {
                Ros2cs.Init();
                unity.StartExecutor();
                cloud = new BridgeHarness(unity, prefix + "/cloud");
                BindIngressMember(image, "_ros2Unity", unity);
                BindIngressMember(imu, "_ros2Unity", unity);
                BindIngressMember(ingress, "_manager", manager);
                BindIngressMember(ingress, "_points", cloud.Bridge);
                BindIngressMember(ingress, "_images", image);
                BindIngressMember(ingress, "_imu", imu);
                image.FrameReceived += _ => imageCount++;
                imu.FrameReceived += _ => imuCount++;
                cloud.Enable();
                DriveIngressLifecycle(image, "OnEnable");
                DriveIngressLifecycle(imu, "OnEnable");
                DriveIngressLifecycle(ingress, "OnEnable");
                void Pump()
                {
                    cloud.Update();
                    DriveIngressLifecycle(image, "Update");
                    DriveIngressLifecycle(imu, "Update");
                }
                Pump();
                node = unity.CreateNode("ingress_" + Environment.ProcessId);
                var qos = new QualityOfServiceProfile(QosPresetProfile.DEFAULT);
                var points = node.CreatePublisher<PointCloud2>(cloud.Bridge.Topic, qos);
                var images = node.CreatePublisher<CompressedImage>(image.Topic, qos);
                var samples = node.CreatePublisher<Imu>(imu.Topic, qos);
                node.CreateSubscription<PointCloud2>(cloud.Bridge.Topic, msg =>
                {
                    if (msg.Header.Stamp.Sec == 1) Interlocked.Exchange(ref ready[0], 1);
                    if (msg.Header.Stamp.Sec == 17) Interlocked.Increment(ref observed[0]);
                }, qos);
                node.CreateSubscription<CompressedImage>(image.Topic, msg =>
                {
                    if (msg.Header.Stamp.Sec == 1) Interlocked.Exchange(ref ready[1], 1);
                    if (msg.Header.Stamp.Sec == 17) Interlocked.Increment(ref observed[1]);
                }, qos);
                node.CreateSubscription<Imu>(imu.Topic, msg =>
                {
                    if (msg.Header.Stamp.Sec == 1) Interlocked.Exchange(ref ready[2], 1);
                    if (msg.Header.Stamp.Sec == 17) Interlocked.Increment(ref observed[2]);
                }, qos);
                void Emit(int sec)
                {
                    using var lidar = LidarSample(sec);
                    using var camera = new CompressedImage
                    {
                        Header = IngressHeader(sec, "camera", 22), Format = "rgb8; png compressed rgb8",
                        Data = RerunIngressRecording.Png
                    };
                    using var motion = new Imu
                    {
                        Header = IngressHeader(sec, "imu", 33),
                        Orientation = new geometry_msgs.msg.Quaternion { W = 1 },
                        Linear_acceleration = new geometry_msgs.msg.Vector3 { X = 2, Y = 3, Z = 4 },
                        Angular_velocity = new geometry_msgs.msg.Vector3 { Z = 92 }
                    };
                    motion.Angular_velocity_covariance[0] = -1;
                    points.Publish(lidar);
                    images.Publish(camera);
                    samples.Publish(motion);
                }
                string Diagnostics() => $"cloud {cloud.Delivered.Count} {cloud.Bridge.Stats.LastError}, "
                    + $"image {imageCount} {image.Stats.LastError}, imu {imuCount} {imu.Stats.LastError}, "
                    + $"observed {string.Join(",", observed)}, ingress {ingress.LastError}";
                var clock = Stopwatch.StartNew();
                while ((cloud.Delivered.Count == 0 || imageCount == 0 || imuCount == 0 || ready.Sum() < 3)
                       && clock.Elapsed < TimeSpan.FromSeconds(15))
                {
                    Emit(1);
                    Thread.Sleep(75);
                    Pump();
                }
                Assert.Equal(new[] { 1, 1, 1 }, ready);
                Assert.True(cloud.Delivered.Count > 0 && imageCount > 0 && imuCount > 0, Diagnostics());
                clock.Restart();
                while (clock.ElapsedMilliseconds < 350)
                {
                    Pump();
                    Thread.Sleep(10);
                }

                var folder = Environment.GetEnvironmentVariable("ROS2_INGRESS_RESULTS") ?? Path.GetTempPath();
                var output = new RerunTransportProvider { isActiveAndEnabled = true };
                output.ConfigureFileOnly("native", Path.Combine(folder, "native.rrd"));
                var echo = new IngressEchoProbe(() => Emit(17));
                var registry = new FoxRunTransportProviderRegistry();
                registry.Register(echo);
                registry.Register(output);
                var selected = new FoxRunTransportSelection(new[] { echo.Id.Value, output.Id.Value }, false, null);
                Assert.True(registry.TryCaptureSession(selected, 4, out var snapshot, out var failure), failure.Reason);
                using var recording = snapshot;
                manager.ActiveFoxRunTransportSession = snapshot;
                Assert.True(snapshot.TryGetPublishTransport(output.Id, out var receiver));
                var session = Assert.IsType<RerunTransportSession>(receiver);
                Assert.False(manager.IsRunning);
                void PublishOnce(int sec)
                {
                    int pc = cloud.Delivered.Count, ic = imageCount, mc = imuCount;
                    Emit(sec);
                    clock.Restart();
                    while ((cloud.Delivered.Count == pc || imageCount == ic || imuCount == mc)
                           && clock.Elapsed < TimeSpan.FromSeconds(5))
                    {
                        Thread.Sleep(10);
                        Pump();
                    }
                    Assert.True(cloud.Delivered.Count > pc && imageCount > ic && imuCount > mc, Diagnostics());
                }
                manager.SuppressLivePublishersForReplay = true;
                PublishOnce(16);
                Assert.Equal(0, ingress.LastResult.Matched);
                manager.SuppressLivePublishersForReplay = false;
                PublishOnce(17);
                Assert.True(ingress.LastResult.AllAccepted, Diagnostics());
                output.isActiveAndEnabled = false;
                PublishOnce(18);
                Assert.Equal(1, ingress.LastResult.Unavailable);
                recording.Dispose();
                PublishOnce(19);
                Assert.Equal(0, ingress.LastResult.Matched);
                clock.Restart();
                while (observed.Sum() < 3 && clock.ElapsedMilliseconds < 2000)
                    Thread.Sleep(10);
                Assert.Equal(0, echo.Attempts);
                Assert.Equal(new[] { 1, 1, 1 }, observed);
                var rows = RerunIngressRecording.Decode(session.RecordingPath);
                Assert.Equal(6, rows.Count);
                var root = "ros2" + prefix;
                var cloudRow = rows.Single(x => x.Entity == root + "/cloud/points/frame_lidar");
                Assert.Equal(17000000011, cloudRow.Time);
                Assert.Equal(new float[] { -2, 3, -1, -5, 6, -4 }, cloudRow.Values);
                Assert.Equal(new uint[] { 0x808080ff, 0xffffffff }, cloudRow.Colors);
                var cameraRow = rows.Single(x => x.Entity == root + "/image/image/frame_camera");
                Assert.Equal(17000000022, cameraRow.Time);
                Assert.Equal("image/png", cameraRow.Mime);
                Assert.Equal(RerunIngressRecording.Png, cameraRow.Bytes);
                var motionRows = rows.Where(x => x.Entity.StartsWith(root + "/imu/imu/frame_imu/", StringComparison.Ordinal)).ToList();
                Assert.Equal(4, motionRows.Count);
                Assert.All(motionRows, row => Assert.Equal(17000000033, row.Time));
                Assert.Equal(new[] { -3d, 4d, -2d }, motionRows.Where(x => x.Entity.Contains("linear_acceleration")).Select(x => x.Scalar));
                Assert.Equal(new float[] { 0, 0, 0, 1 }, motionRows.Single(x => x.Entity.EndsWith("/orientation")).Values);
                Assert.Equal(new long[] { 0, 1, 2 }, rows.Select(x => x.Tick).Distinct().OrderBy(x => x));
            }
            finally
            {
                unity.StopExecutor();
                DriveIngressLifecycle(ingress, "OnDisable");
                cloud?.Disable();
                DriveIngressLifecycle(image, "OnDisable");
                DriveIngressLifecycle(imu, "OnDisable");
                if (node != null) unity.RemoveNode(node);
                if (Ros2cs.Ok()) Ros2cs.Shutdown();
            }
        }

        private static std_msgs.msg.Header IngressHeader(int sec, string id, uint ns)
            => new std_msgs.msg.Header
            {
                Frame_id = id, Stamp = new builtin_interfaces.msg.Time { Sec = sec, Nanosec = ns }
            };

        private static PointCloud2 LidarSample(int sec)
        {
            var data = new byte[40];
            var samples = new[] { 1f, 2f, 3f, 128f, 0f, 4f, 5f, 6f, 255f, 0f };
            Buffer.BlockCopy(samples, 0, data, 0, data.Length);
            return new PointCloud2
            {
                Header = IngressHeader(sec, "lidar", 11),
                Fields = new[] { "x", "y", "z", "intensity" }.Select((name, i) =>
                    new PointField { Name = name, Datatype = 7, Count = 1, Offset = (uint)i * 4 }).ToArray(),
                Height = 2, Width = 1, Point_step = 16, Row_step = 20, Data = data, Is_dense = true
            };
        }

        private static void BindIngressMember(object target, string name, object value)
            => target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(target, value);

        private static void DriveIngressLifecycle(object target, string method)
            => target.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(target, null);

        private sealed class IngressEchoProbe : IFoxRunTransportProvider, IFoxRunIngressSession
        {
            private readonly Action _echo;
            internal int Attempts;
            internal IngressEchoProbe(Action echo) => _echo = echo;
            public FoxRunTransportId Id => new FoxRunTransportId(FoxRunRos2TransportProvider.IdValue);
            public FoxRunTransportCapabilities Capabilities => FoxRunTransportCapabilities.Publish;
            public FoxRunTransportLifecycleState LifecycleState => FoxRunTransportLifecycleState.Available;
            public ulong Generation { get; private set; }

            public bool TryCaptureSession(ulong generation, out IFoxRunTransportSession session, out string reason)
            {
                Generation = generation;
                session = this;
                reason = null;
                return true;
            }

            public FoxRunTransportPublishResult PublishIngress(in FoxRunIngressFrame frame)
            {
                if (++Attempts == 1) _echo();
                return FoxRunTransportPublishResult.Accepted();
            }
            public FoxRunTransportPublishResult Publish(in FoxRunTransportPublishRoute route)
                => throw new NotSupportedException();
            public FoxRunTransportSubscribeResult Subscribe(in FoxRunTransportSubscribeRoute route)
                => throw new NotSupportedException();
            void IDisposable.Dispose() { }
        }
    }
}
