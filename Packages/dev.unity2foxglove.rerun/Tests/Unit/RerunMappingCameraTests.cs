// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using Google.Protobuf;
using Unity.FoxgloveSDK.Components;
using Unity.RerunSDK.IO.Rrd;
using Xunit;
using Msg = global::Foxglove;
using Rrd = global::Rerun.LogMsg.V1Alpha1;

namespace Unity.FoxgloveSDK.Rerun.UnitTests
{
    public sealed class RerunMappingCameraTests
    {
        private const long Source = 1700000000000000123L;
        private const string Frame = "frames/rig_2Fcam";
        private const string Lens = Frame + "/optical/pinhole";

        private static byte[] CameraFixtureJpeg() => Convert.FromBase64String(
                "/9j/4AAQSkZJRgABAQEAYABgAAD/2wBDAAgGBgcGBQgHBwcJCQgKDBQNDAsLDBkSEw8UHRofHh0aHBwgJC4nICIsIxwcKDcp"
                + "LDAxNDQ0Hyc5PTgyPC4zNDL/2wBDAQkJCQwLDBgNDRgyIRwhMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIy"
                + "MjIyMjIyMjIyMjIyMjL/wAARCAACAAIDASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAA"
                + "AgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6"
                + "Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXG"
                + "x8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREA"
                + "AgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5"
                + "OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPE"
                + "xcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwD5/ooooA//2Q==");

        [Fact]
        public void EarlierJpegHasAnOpticalTransformAtItsCaptureTime()
        {
            var output = OpenCameraOutput();
            try
            {
                using (output)
                {
                    var lens = new Msg.CameraCalibration
                    {
                        FrameId = "rig/cam", Width = 2, Height = 2, K = { 3, 0, 1, 0, 4, 1, 0, 0, 1 }
                    };
                    var image = new Msg.CompressedImage
                    {
                        FrameId = lens.FrameId, Format = "jpeg", Data = ByteString.CopyFrom(CameraFixtureJpeg())
                    };
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, lens, 3).Accepted);
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, image, 1).Accepted);
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, image, 2).Accepted);
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, lens, 1).Accepted);
                    lens.K[0] = 6;
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, lens, 2).Accepted);
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, lens, 4).Accepted);
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, lens, 5).Accepted);
                }
                var rows = RerunIngressRecording.Decode(output.RecordingPath);
                var lenses = rows.FindAll(row => row.Entity == Lens);
                Assert.Equal(new long[] { 103, 101, 102, 104, 105 }, lenses.ConvertAll(row => row.Time));
                var frames = rows.FindAll(row => row.Entity == Frame + "/optical");
                Assert.Equal(new long[] { 103, 101 }, frames.ConvertAll(row => row.Time));
                Assert.All(frames, row => Assert.Equal(new float[] { 1, 0, 0, 0 }, row.Values));
                var images = rows.FindAll(row => row.Entity == Lens + "/image/front");
                Assert.Equal(new long[] { 101, 102 }, images.ConvertAll(row => row.Time));
            }
            finally { File.Delete(output.RecordingPath); }
        }

        [Fact]
        public void ImageBeforeExtrinsicsKeepsItsBytesAndEveryCalibrationTimestamp()
        {
            var jpeg = CameraFixtureJpeg();
            var camera = new Msg.CompressedImage
            {
                FrameId = "rig/cam", Format = "jpeg", Data = ByteString.CopyFrom(jpeg)
            };
            var lens = new Msg.CameraCalibration
            {
                FrameId = camera.FrameId, Width = 2, Height = 2, DistortionModel = "plumb_bob",
                K = { 3, 0, 1, 0, 4, 1, 0, 0, 1 }
            };
            var transform = new Msg.FrameTransform
            {
                ChildFrameId = camera.FrameId, ParentFrameId = "base",
                Translation = new Msg.Vector3 { X = 1, Y = 2, Z = 3 },
                Rotation = new Msg.Quaternion { X = 0.6, W = 0.8 }
            };
            var output = OpenCameraOutput();
            try
            {
                var sessions = new IFoxRunTransportSession[] { output };
                using (var snapshot = new FoxRunTransportSessionSnapshot(9, sessions, null, sessions))
                {
                    var coordinator = new FoxRunTransportCoordinator();
                    coordinator.SetSession(snapshot);
                    Assert.Equal(1, SendSensor(coordinator, camera, 1).Accepted);
                    camera.Data = ByteString.Empty;
                    Assert.Equal(1, SendSensor(coordinator, lens, 2).Accepted);
                    Assert.Equal(1, SendSensor(coordinator, lens.Clone(), 3).Accepted);
                    lens.K[0] = 6;
                    Assert.Equal(1, SendSensor(coordinator, lens, 4).Accepted);
                    Assert.Equal(1, SendSensor(coordinator, transform, 5).Accepted);
                }

                var rows = RerunIngressRecording.Decode(output.RecordingPath);
                Assert.Equal(6, rows.Count);
                Assert.Equal(Frame + "/optical", rows[0].Entity);
                Assert.Equal(new float[] { 1, 0, 0, 0 }, rows[0].Values);
                Assert.Equal(Lens + "/image/front", rows[1].Entity);
                Assert.Equal("image/jpeg", rows[1].Mime);
                Assert.Equal(jpeg, rows[1].Bytes);
                Assert.Equal(Lens, rows[2].Entity);
                Assert.Equal(Lens, rows[3].Entity);
                Assert.Equal(Lens, rows[4].Entity);
                Assert.Equal(Frame, rows[5].Entity);
                Assert.Equal(new[] { 0f, 0f, -0.6f, 0.8f }, rows[5].Values);
                Assert.Equal(new long[] { 1, 1, 2, 3, 4, 5 }, rows.ConvertAll(row => row.Tick));
                Assert.All(rows, row => Assert.Equal(Source + row.Tick, row.Time));
                using var input = new BinaryReader(File.OpenRead(output.RecordingPath));
                input.BaseStream.Position = RrdConstants.StreamHeaderSize;
                using var optical = ReadSensorBatch(input);
                using var image = ReadSensorBatch(input);
                using var initial = ReadSensorBatch(input);
                using var repeated = ReadSensorBatch(input);
                using var changed = ReadSensorBatch(input);
                using var pose = ReadSensorBatch(input);
                Assert.Equal(new float[] { 3, 0, 0, 0, 4, 0, 1, 1, 1 }, SensorVector(initial, "Pinhole:image_from_camera"));
                Assert.Equal(SensorVector(initial, "Pinhole:image_from_camera"), SensorVector(repeated, "Pinhole:image_from_camera"));
                Assert.Equal(6, SensorVector(changed, "Pinhole:image_from_camera")[0]);
                Assert.Equal(new float[] { -2, 3, -1 }, SensorVector(pose, "Transform3D:translation"));
                var parents = (ListArray)pose.Column("Transform3D:parent_frame");
                Assert.Equal("tf#/frames/base", ((StringArray)parents.Values).GetString(0));
                var evidence = Environment.GetEnvironmentVariable("RERUN_SENSOR_EVIDENCE");
                if (!string.IsNullOrEmpty(evidence))
                    File.Copy(output.RecordingPath, Path.Combine(evidence, Path.GetFileName(output.RecordingPath)));
            }
            finally
            {
                output.Dispose();
                File.Delete(output.RecordingPath);
            }
        }

        [Fact]
        public void InvalidSensorDataIsRejectedBeforeAnyPartialCameraWrite()
        {
            var output = OpenCameraOutput();
            try
            {
                var sessions = new IFoxRunTransportSession[] { output };
                using (var snapshot = new FoxRunTransportSessionSnapshot(9, sessions, null, sessions))
                {
                    var coordinator = new FoxRunTransportCoordinator();
                    coordinator.SetSession(snapshot);
                    var lens = new Msg.CameraCalibration
                    {
                        FrameId = "cam", Width = 2, Height = 2, D = { 0.02 },
                        K = { 3, 0, 1, 0, 4, 1, 0, 0, 1 }
                    };
                    Assert.Equal(1, SendSensor(coordinator, lens, 1).Rejected);
                    lens.D.Clear();
                    lens.K[0] = double.NaN;
                    Assert.Equal(1, SendSensor(coordinator, lens, 2).Rejected);
                    var bad = new Msg.CompressedImage { FrameId = "cam", Format = "h264", Data = ByteString.CopyFromUtf8("bad") };
                    Assert.Equal(1, SendSensor(coordinator, bad, 3).Rejected);
                    Assert.Equal(1, SendSensor(coordinator, new Msg.FrameTransform(), 4).Rejected);
                }
                Assert.Empty(RerunIngressRecording.Decode(output.RecordingPath));
            }
            finally
            {
                output.Dispose();
                File.Delete(output.RecordingPath);
            }
        }

        private static RerunTransportSession OpenCameraOutput()
            => new RerunTransportSession(9, "camera", Path.Combine(Path.GetTempPath(), "sensor.rrd"), 32, 4, 5000);

        private static FoxRunOrdinaryTransportFanoutResult SendSensor(
            FoxRunTransportCoordinator coordinator, IMessage sample, ulong tick)
            => coordinator.PublishOrdinary(new FoxRunOrdinaryPayloadRequest("camera", "/front",
                sample.Descriptor.FullName, sample, (ulong)Source + tick, tick, FoxRunDeliveryPolicy.ProviderDefault));

        internal static RecordBatch ReadSensorBatch(BinaryReader input)
        {
            while (true)
            {
                var kind = input.ReadUInt64();
                var bytes = input.ReadBytes(checked((int)input.ReadUInt64()));
                Assert.NotEqual(RrdConstants.MsgKindEnd, kind);
                if (kind != RrdConstants.MsgKindArrowMsg)
                    continue;
                var arrow = Rrd.ArrowMsg.Parser.ParseFrom(bytes);
                using var reader = new ArrowStreamReader(new MemoryStream(arrow.Payload.ToByteArray()));
                return reader.ReadNextRecordBatch();
            }
        }

        internal static float[] SensorVector(RecordBatch row, string component)
        {
            var values = ((ListArray)row.Column(component)).Values;
            if (values is ListArray nested)
                values = nested.Values;
            return ((FloatArray)((FixedSizeListArray)values).Values).Values.ToArray();
        }
    }
}
