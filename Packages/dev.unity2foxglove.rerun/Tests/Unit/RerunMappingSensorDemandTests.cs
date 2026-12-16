// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.Camera;
using Xunit;
using Msg = global::Foxglove;

namespace Unity.FoxgloveSDK.Rerun.UnitTests
{
    public sealed class RerunMappingSensorDemandTests
    {
        [Theory]
        [InlineData(typeof(Msg.CompressedVideo), "H.264/H.265")]
        [InlineData(typeof(Msg.CompressedPointCloud), "Draco")]
        [InlineData(typeof(Msg.RawImage), "Raw RGB")]
        public void UnsupportedEncodersDoNotRequestWorkAndOnlySelectedSessionsDiagnose(Type type, string format)
        {
            var output = NewDemandSession();
            var sessions = new IFoxRunTransportSession[] { output };
            try
            {
                using (var snapshot = new FoxRunTransportSessionSnapshot(11, sessions, null, sessions))
                {
                    var coordinator = new FoxRunTransportCoordinator();
                    coordinator.SetSession(snapshot, Array.Empty<FoxRunTransportId>());
                    Assert.False(FoxRunOrdinaryTransportFanout.HasDemand(snapshot, type));
                    Assert.Null(output.CaptureStatus(FoxRunTransportCapabilities.Publish).Publish.Diagnostic);
                    coordinator.SetSession(snapshot);
                    Assert.True(FoxRunOrdinaryTransportFanout.HasDemand(snapshot, typeof(Msg.CompressedImage)));
                    Assert.False(FoxRunOrdinaryTransportFanout.HasDemand(snapshot, type));
                    var status = output.CaptureStatus(FoxRunTransportCapabilities.Publish).Publish;
                    Assert.Equal(FoxRunTransportObservedState.Ready, status.State);
                    Assert.Equal("RERUN_SENSOR", status.Diagnostic.Value.Code);
                    Assert.Contains(format, status.Diagnostic.Value.Message);
                }
                Assert.Empty(RerunIngressRecording.Decode(output.RecordingPath));
            }
            finally
            {
                output.Dispose();
                File.Delete(output.RecordingPath);
            }
        }

        [Fact]
        public void CameraInfoAndLeftHandedUnityPoseUseTheSameFrameWithoutDoubleConversion()
        {
            var output = NewDemandSession();
            var sessions = new IFoxRunTransportSession[] { output };
            try
            {
                using (var snapshot = new FoxRunTransportSessionSnapshot(11, sessions, null, sessions))
                {
                    var coordinator = new FoxRunTransportCoordinator();
                    coordinator.SetSession(snapshot);
                    var info = new SensorCameraInfoFrame(12, "eye", 2, 2, "plumb_bob", null,
                        new double[] { 3, 0, 1, 0, 4, 1, 0, 0, 1 }, new double[9], new double[12]);
                    var pose = new Msg.FrameTransform
                    {
                        ParentFrameId = "base", ChildFrameId = "eye",
                        Translation = new Msg.Vector3 { X = -2, Y = 3, Z = 1 },
                        Rotation = new Msg.Quaternion { Z = -0.6, W = 0.8 }
                    };
                    Assert.Equal(1, coordinator.PublishOrdinary(new FoxRunOrdinaryPayloadRequest(
                        "eye", "/lens", "camera", info, 12, 1, FoxRunDeliveryPolicy.ProviderDefault)).Accepted);
                    Assert.Equal(1, coordinator.PublishOrdinary(new FoxRunOrdinaryPayloadRequest(
                        "eye", "/tf", "transform", pose, 13, 2, FoxRunDeliveryPolicy.ProviderDefault, true)).Accepted);
                }
                var rows = RerunIngressRecording.Decode(output.RecordingPath);
                Assert.Equal("frames/eye/optical/pinhole", rows[1].Entity);
                Assert.Equal("frames/eye", rows[2].Entity);
                Assert.Equal(new[] { 0f, 0f, -0.6f, 0.8f }, rows[2].Values);
                using var input = new BinaryReader(File.OpenRead(output.RecordingPath));
                input.BaseStream.Position = Unity.RerunSDK.IO.Rrd.RrdConstants.StreamHeaderSize;
                using var optical = RerunMappingCameraTests.ReadSensorBatch(input);
                using var lens = RerunMappingCameraTests.ReadSensorBatch(input);
                using var transform = RerunMappingCameraTests.ReadSensorBatch(input);
                Assert.Equal(new float[] { -2, 3, -1 }, RerunMappingCameraTests.SensorVector(transform, "Transform3D:translation"));
            }
            finally
            {
                output.Dispose();
                File.Delete(output.RecordingPath);
            }
        }

        private static RerunTransportSession NewDemandSession()
            => new RerunTransportSession(11, "demand", Path.Combine(Path.GetTempPath(), "demand.rrd"), 32, 4, 5000);
    }
}
