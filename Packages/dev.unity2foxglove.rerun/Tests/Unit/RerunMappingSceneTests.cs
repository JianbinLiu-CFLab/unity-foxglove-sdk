// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using Apache.Arrow;
using Unity.FoxgloveSDK.Components;
using Unity.RerunSDK.IO.Rrd;
using Xunit;
using Msg = global::Foxglove;

namespace Unity.FoxgloveSDK.Rerun.UnitTests
{
    public sealed class RerunMappingSceneTests
    {
        [Fact]
        public void UnlockedEntityRejectsTheWholeUpdateBeforeAttachingAnyGeometry()
        {
            var output = SceneSession();
            try
            {
                using (output)
                {
                    var unlocked = SceneFixture();
                    unlocked.Id = "unlocked";
                    unlocked.FrameLocked = false;
                    var scene = new Msg.SceneUpdate { Entities = { SceneFixture(), unlocked } };
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, scene, 1).Rejected);
                    Assert.Contains("frame_locked", output.CaptureStatus(FoxRunTransportCapabilities.Publish)
                        .Publish.Diagnostic.Value.Message);
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, 2.5, 2).Accepted);
                }
                Assert.Equal(2.5, Assert.Single(RerunIngressRecording.Decode(output.RecordingPath)).Scalar);
            }
            finally { File.Delete(output.RecordingPath); }
        }

        [Fact]
        public void SceneEntityUsesHalfExtentsAndRotatesAndTranslatesLineVerticesInFrameSpace()
        {
            var output = SceneSession();
            try
            {
                var entity = SceneFixture();
                using (output)
                {
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output,
                        new Msg.SceneUpdate { Entities = { entity } }, 9).Accepted);
                    entity.Cubes[0].Size.X = 88;
                    entity.Lines[0].Points.Clear();
                }
                var rows = RerunIngressRecording.Decode(output.RecordingPath);
                Assert.Equal(2, rows.Count);
                Assert.All(rows, row => Assert.Equal((109L, 9L), (row.Time, row.Tick)));
                Assert.Equal("frames/base/scene/front/arm_2F1/boxes", rows[0].Entity);
                Assert.Equal("frames/base/scene/front/arm_2F1/lines", rows[1].Entity);
                using var input = new BinaryReader(File.OpenRead(output.RecordingPath));
                input.BaseStream.Position = RrdConstants.StreamHeaderSize;
                using var box = RerunMappingCameraTests.ReadSensorBatch(input);
                using var line = RerunMappingCameraTests.ReadSensorBatch(input);
                Assert.Equal(new float[] { -2, 3, -1 }, RerunMappingCameraTests.SensorVector(box, "Boxes3D:centers"));
                Assert.Equal(new float[] { 2, 3, 1 }, RerunMappingCameraTests.SensorVector(box, "Boxes3D:half_sizes"));
                Assert.Equal(new float[] { 0, 1, 0, 0 }, RerunMappingCameraTests.SensorVector(box, "Boxes3D:quaternions"));
                Assert.Equal(0xff8000ff, ((UInt32Array)((ListArray)box.Column("Boxes3D:colors")).Values).Values[0]);
                Assert.Equal(new float[] { -2, 3, -1, -2, 3, 1 },
                    RerunMappingCameraTests.SensorVector(line, "LineStrips3D:strips"));
                RerunMappingRangeSensorTests.RetainRangeSensorEvidence(output.RecordingPath);
            }
            finally
            {
                File.Delete(output.RecordingPath);
            }
        }

        [Fact]
        public void UnsupportedOrMalformedSceneLeavesNoPartialShapesAndDoesNotStopNextSample()
        {
            var output = SceneSession();
            try
            {
                using (output)
                {
                    var invalid = SceneFixture();
                    invalid.Spheres.Add(new Msg.SpherePrimitive());
                    var scene = new Msg.SceneUpdate { Entities = { SceneFixture(), invalid } };
                    invalid.Id = "later";
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, scene, 1).Rejected);
                    Assert.Contains("primitive", output.CaptureStatus(FoxRunTransportCapabilities.Publish)
                        .Publish.Diagnostic.Value.Message);
                    invalid.Spheres.Clear();
                    invalid.Lines[0].Points[0].Y = double.NaN;
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, scene, 2).Rejected);
                    invalid.Lines.Clear();
                    invalid.Cubes[0].Size.Z = -1;
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, scene, 3).Rejected);
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, 2.5, 4).Accepted);
                }
                Assert.Equal(2.5, Assert.Single(RerunIngressRecording.Decode(output.RecordingPath)).Scalar);
            }
            finally
            {
                File.Delete(output.RecordingPath);
            }
        }

        [Fact]
        public void ReplacingBoxesAndLinesEmitsEmptyComponentsForRemovedGeometry()
        {
            var output = SceneSession();
            try
            {
                using (output)
                {
                    var entity = SceneFixture();
                    var scene = new Msg.SceneUpdate { Entities = { entity } };
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, scene, 1).Accepted);
                    entity.Lines.Clear();
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, scene, 2).Accepted);
                    entity.Cubes.Clear();
                    entity.Lines.Add(SceneFixture().Lines[0]);
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, scene, 3).Accepted);
                }
                Assert.Equal(6, output.Diagnostics.Written);
                using var input = new BinaryReader(File.OpenRead(output.RecordingPath));
                input.BaseStream.Position = RrdConstants.StreamHeaderSize;
                for (var tick = 1; tick <= 3; tick++)
                {
                    using var boxes = RerunMappingCameraTests.ReadSensorBatch(input);
                    using var lines = RerunMappingCameraTests.ReadSensorBatch(input);
                    VerifyReplacement(boxes, "boxes", "Boxes3D:half_sizes", tick, tick == 3 ? 0 : 1);
                    VerifyReplacement(lines, "lines", "LineStrips3D:strips", tick, tick == 2 ? 0 : 1);
                }
                RerunMappingRangeSensorTests.RetainRangeSensorEvidence(output.RecordingPath);
            }
            finally { File.Delete(output.RecordingPath); }
        }

        [Fact]
        public void SceneEntityKeepsItsFirstFrameAndRejectedUpdatesBindNoFrames()
        {
            var output = SceneSession();
            try
            {
                using (output)
                {
                    var moved = SceneFixture();
                    moved.FrameId = "map";
                    var twice = new Msg.SceneUpdate { Entities = { SceneFixture(), moved } };
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, twice, 1).Rejected);
                    Assert.Contains("Duplicate", output.CaptureStatus(FoxRunTransportCapabilities.Publish)
                        .Publish.Diagnostic.Value.Message);

                    var first = new Msg.SceneUpdate { Entities = { SceneFixture() } };
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, first, 2).Accepted);
                    var fresh = SceneFixture();
                    fresh.Id = "fresh";
                    fresh.FrameId = "map";
                    var mixed = new Msg.SceneUpdate { Entities = { fresh, moved } };
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, mixed, 3).Rejected);
                    Assert.Contains("must keep frame base", output.CaptureStatus(FoxRunTransportCapabilities.Publish)
                        .Publish.Diagnostic.Value.Message);

                    fresh.FrameId = "odom";
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output,
                        new Msg.SceneUpdate { Entities = { fresh } }, 4).Accepted);
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, first, 5).Accepted);
                }
                var rows = RerunIngressRecording.Decode(output.RecordingPath);
                Assert.Equal(new[]
                {
                    "frames/base/scene/front/arm_2F1/boxes", "frames/base/scene/front/arm_2F1/lines",
                    "frames/odom/scene/front/fresh/boxes", "frames/odom/scene/front/fresh/lines",
                    "frames/base/scene/front/arm_2F1/boxes", "frames/base/scene/front/arm_2F1/lines"
                }, rows.ConvertAll(row => row.Entity));
            }
            finally { File.Delete(output.RecordingPath); }
        }

        [Fact]
        public void SceneEntityThatNeverReachedTheQueueKeepsNoFrame()
        {
            var output = new RerunTransportSession(7, "shapes",
                Path.Combine(Path.GetTempPath(), "shapes-full.rrd"), 32, 512L, 5000);
            try
            {
                using (output)
                {
                    var entity = SceneFixture();
                    var scene = new Msg.SceneUpdate { Entities = { entity } };
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, scene, 1).Failed);
                    entity.FrameId = "map";
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, scene, 2).Failed);
                    Assert.Contains("capacity", output.CaptureStatus(FoxRunTransportCapabilities.Publish)
                        .Publish.Diagnostic.Value.Message);
                    Assert.Equal(0, output.Diagnostics.Written);
                }
            }
            finally { File.Delete(output.RecordingPath); }
        }

        [Fact]
        public void SensorDiagnosticClearsOnlyWhenTheSameValueTypeIsAccepted()
        {
            var output = SceneSession();
            try
            {
                using (output)
                {
                    string Diagnostic() => output.CaptureStatus(FoxRunTransportCapabilities.Publish)
                        .Publish.Diagnostic?.Message;
                    var scene = new Msg.SceneUpdate { Entities = { SceneFixture() } };
                    Assert.False(output.HasOrdinaryDemand(typeof(Msg.CompressedVideo)));
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, scene, 1).Accepted);
                    Assert.Contains("H.264", Diagnostic());

                    scene.Entities[0].FrameLocked = false;
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, scene, 2).Rejected);
                    Assert.Contains("frame_locked", Diagnostic());
                    scene.Entities[0].FrameLocked = true;
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, scene, 3).Accepted);
                    Assert.Null(Diagnostic());
                }
            }
            finally { File.Delete(output.RecordingPath); }
        }

        [Fact]
        public void SensorDiagnosticExpiresOnceTheRejectedModeStopsReporting()
        {
            var output = SceneSession();
            try
            {
                using (output)
                {
                    var now = 0L;
                    output.Clock = () => now;
                    string Diagnostic() => output.CaptureStatus(FoxRunTransportCapabilities.Publish)
                        .Publish.Diagnostic?.Message;
                    Assert.False(output.HasOrdinaryDemand(typeof(Msg.CompressedVideo)));
                    now += RerunTransportSession.SensorRejectionLifetime;
                    Assert.Contains("H.264", Diagnostic());

                    Assert.False(output.HasOrdinaryDemand(typeof(Msg.CompressedVideo)));
                    now += RerunTransportSession.SensorRejectionLifetime;
                    Assert.Contains("H.264", Diagnostic());

                    Assert.True(output.HasOrdinaryDemand(typeof(Msg.CompressedImage)));
                    now += 1;
                    Assert.Null(Diagnostic());
                }
            }
            finally { File.Delete(output.RecordingPath); }
        }

        [Fact]
        public void StaleClearKeepsANewerRejectionOfTheSameType()
        {
            var output = SceneSession();
            try
            {
                using (output)
                {
                    string Diagnostic() => output.CaptureStatus(FoxRunTransportCapabilities.Publish)
                        .Publish.Diagnostic?.Message;
                    var entity = SceneFixture();
                    entity.FrameLocked = false;
                    var scene = new Msg.SceneUpdate { Entities = { entity } };
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, scene, 1).Rejected);
                    var stale = output.CurrentSensorRejection;

                    entity.FrameLocked = true;
                    entity.Spheres.Add(new Msg.SpherePrimitive());
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, scene, 2).Rejected);
                    output.ClearSensorRejection(stale, typeof(Msg.SceneUpdate));
                    Assert.Contains("primitive", Diagnostic());

                    output.ClearSensorRejection(output.CurrentSensorRejection, typeof(Msg.CompressedVideo));
                    Assert.Contains("primitive", Diagnostic());
                    output.ClearSensorRejection(output.CurrentSensorRejection, typeof(Msg.SceneUpdate));
                    Assert.Null(Diagnostic());
                }
            }
            finally { File.Delete(output.RecordingPath); }
        }

        private static void VerifyReplacement(RecordBatch row, string path, string component, int tick, int count)
        {
            Assert.Equal("frames/base/scene/front/arm_2F1/" + path, row.Schema.Metadata["rerun:entity_path"]);
            Assert.Equal(tick, ((Int64Array)row.Column("log_tick")).Values[0]);
            Assert.Equal(100 + tick, ((TimestampArray)row.Column("source_time")).Values[0]);
            var batch = Assert.IsType<ListArray>(row.Column(component));
            Assert.True(batch.IsValid(0));
            Assert.Equal(count, batch.GetValueLength(0));
        }

        private static Msg.SceneEntity SceneFixture()
        {
            var pose = new Msg.Pose
            {
                Position = new Msg.Vector3 { X = 1, Y = 2, Z = 3 },
                Orientation = new Msg.Quaternion { Z = 1 }
            };
            var color = new Msg.Color { R = 1, G = 0.5, A = 1 };
            return new Msg.SceneEntity
            {
                Id = "arm/1", FrameId = "base", FrameLocked = true,
                Cubes = { new Msg.CubePrimitive
                {
                    Pose = pose, Color = color, Size = new Msg.Vector3 { X = 2, Y = 4, Z = 6 }
                } },
                Lines = { new Msg.LinePrimitive
                {
                    Pose = pose, Color = color, Points = { new Msg.Point3(), new Msg.Point3 { X = 2 } }
                } }
            };
        }

        private static RerunTransportSession SceneSession()
            => new RerunTransportSession(7, "shapes", Path.Combine(Path.GetTempPath(), "shapes.rrd"), 32, 4, 5000);
    }
}
