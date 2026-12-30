// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2ForUnity
// Purpose: Verifies the component that forwards ROS 2 frames to the outputs of the Manager session.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.Camera;
using Unity.FoxgloveSDK.Schemas.Imu;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity2Foxglove.Ros2ForUnity.Native;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    public sealed class Ros2ForUnityIngressRouterTests
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic;

        [Fact]
        public void PointsImagesAndImuReachTheSelectedOutputButNotTheRos2Output()
        {
            using var rig = new IngressRig();
            rig.Enable();

            rig.EmitPoints(11);
            Assert.Equal(1, rig.Router.LastResult.Accepted);
            rig.EmitImage(12);
            rig.EmitImu(13);

            Assert.Equal(1, rig.Router.LastResult.Matched);
            Assert.Empty(rig.Ros2Output.Frames);
            Assert.Equal(new[] { "/lidar", "/camera", "/imu" }, rig.Output.Frames.ConvertAll(frame => frame.Topic));
            Assert.Equal(new[] { 11UL, 12UL, 13UL }, rig.Output.Frames.ConvertAll(frame => frame.SourceTimeNs));
            Assert.Equal(new[] { 0UL, 1UL, 2UL }, rig.Output.Frames.ConvertAll(frame => frame.Sequence));
            Assert.All(rig.Output.Frames, frame =>
            {
                Assert.Equal("ros2.native", frame.SourceTransportId.Value);
                Assert.Equal(TerunRos2TransportProvider.IdValue, frame.OriginProviderId.Value);
            });
        }

        [Fact]
        public void FrameLimitOfTheBridgeAppliesToForwardedFrames()
        {
            using var rig = new IngressRig();
            rig.Points.MaxFrameBytes = 11;
            rig.Images.MaxFrameBytes = 1;
            rig.Enable();

            rig.EmitPoints(1);
            Assert.Equal(1, rig.Router.LastResult.Rejected);
            rig.EmitImage(2);
            Assert.Equal(1, rig.Router.LastResult.Rejected);

            Assert.Empty(rig.Output.Frames);
            Assert.NotEmpty(rig.Router.LastError);
        }

        [Fact]
        public void ReplayAndDisabledComponentForwardNothing()
        {
            using var rig = new IngressRig();
            rig.Enable();
            rig.Manager.SuppressLivePublishersForReplay = true;
            rig.EmitAll();
            Assert.Equal(0, rig.Router.LastResult.Matched);
            Assert.Empty(rig.Output.Frames);

            rig.Manager.SuppressLivePublishersForReplay = false;
            rig.EmitAll();
            Assert.Equal(3, rig.Output.Frames.Count);

            rig.Disable();
            rig.EmitAll();
            Assert.Equal(3, rig.Output.Frames.Count);
        }

        [Fact]
        public void ReenabledComponentUsesTheNewTimeDomainAndKeepsTheSequence()
        {
            using var rig = new IngressRig();
            rig.Enable();
            rig.EmitImage(10);
            rig.Disable();
            rig.Enable();
            rig.EmitImage(9);
            rig.Disable();
            SetField(rig.Router, "_timeDomain", TerunIngressTimeDomain.RosSimulation);
            rig.Enable();
            rig.EmitImage(8);

            Assert.Equal(new[] { 0UL, 1UL, 2UL }, rig.Output.Frames.ConvertAll(frame => frame.Sequence));
            Assert.Equal(new[] { 10UL, 9UL, 8UL }, rig.Output.Frames.ConvertAll(frame => frame.SourceTimeNs));
            Assert.Equal(new[]
            {
                TerunIngressTimeDomain.RosHeader,
                TerunIngressTimeDomain.RosHeader,
                TerunIngressTimeDomain.RosSimulation
            }, rig.Output.Frames.ConvertAll(frame => frame.TimeDomain));
        }

        private static void SetField(object target, string name, object value)
            => target.GetType().GetField(name, Members).SetValue(target, value);

        private sealed class IngressRig : IDisposable
        {
            private readonly TerunTransportSessionSnapshot _session;

            internal IngressRig()
            {
                var sessions = new ITerunTransportSession[] { Ros2Output, Output };
                _session = new TerunTransportSessionSnapshot(4, sessions, null, sessions);
                Manager.ActiveTerunTransportSession = _session;
                typeof(Ros2ForUnityImuInboundBridge)
                    .GetProperty(nameof(Ros2ForUnityImuInboundBridge.SubscriptionTopic), Members)
                    .SetValue(Imu, "/imu");
                SetField(Router, "_manager", Manager);
                SetField(Router, "_points", Points);
                SetField(Router, "_images", Images);
                SetField(Router, "_imu", Imu);
            }

            internal FoxgloveManager Manager { get; } = new FoxgloveManager();
            internal Ros2ForUnityIngressRouter Router { get; } = new Ros2ForUnityIngressRouter();
            internal Ros2ForUnityPointCloud2InboundBridge Points { get; } = new Ros2ForUnityPointCloud2InboundBridge();
            internal Ros2ForUnityCompressedImageInboundBridge Images { get; } =
                new Ros2ForUnityCompressedImageInboundBridge();
            internal Ros2ForUnityImuInboundBridge Imu { get; } = new Ros2ForUnityImuInboundBridge();
            internal IngressRecorder Ros2Output { get; } = new IngressRecorder(TerunRos2TransportProvider.IdValue);
            internal IngressRecorder Output { get; } = new IngressRecorder("test.output");

            internal void Enable() => Invoke("OnEnable");
            internal void Disable() => Invoke("OnDisable");

            internal void EmitAll()
            {
                EmitPoints(1);
                EmitImage(2);
                EmitImu(3);
            }

            internal void EmitPoints(ulong time)
                => Raise(Points, new PackedPointCloudFrame(time, "laser", 1, 1,
                    new[] { new PointCloudPackedField("x", 0, PointCloudPackedNumericType.Float32) },
                    12, new byte[12], true, "/lidar"));

            internal void EmitImage(ulong time)
                => Raise(Images, new SensorCompressedImageFrame(time, "camera", new byte[] { 1, 2 }, "png", "/camera"));

            internal void EmitImu(ulong time)
                => Raise(Imu, new ImuNativeFrame(
                    time, "imu", Vector3.UnitX, Vector3.UnitY, Quaternion.Identity, true, true, true));

            public void Dispose() => _session.Dispose();

            private void Invoke(string method) => Router.GetType().GetMethod(method, Members).Invoke(Router, null);

            private static void Raise<T>(object bridge, T frame)
                => ((Action<T>)bridge.GetType().GetField("FrameReceived", Members).GetValue(bridge))?.Invoke(frame);
        }

        private sealed class IngressRecorder : ITerunIngressSession
        {
            internal IngressRecorder(string id) => Id = new TerunTransportId(id);

            internal List<TerunIngressFrame> Frames { get; } = new List<TerunIngressFrame>();
            public TerunTransportId Id { get; }
            public ulong Generation => 4;
            public TerunTransportCapabilities Capabilities => TerunTransportCapabilities.Publish;

            public TerunTransportPublishResult PublishIngress(in TerunIngressFrame frame)
            {
                Frames.Add(frame);
                return TerunTransportPublishResult.Accepted();
            }

            public TerunTransportPublishResult Publish(in TerunTransportPublishRoute route)
                => throw new NotSupportedException();

            public TerunTransportSubscribeResult Subscribe(in TerunTransportSubscribeRoute route)
                => throw new NotSupportedException();

            public void Dispose()
            {
            }
        }
    }
}
#endif
