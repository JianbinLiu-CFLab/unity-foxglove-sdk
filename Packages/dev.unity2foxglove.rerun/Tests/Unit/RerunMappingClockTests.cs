// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.Camera;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.IO.Rrd;
using Xunit;
using Log = global::Rerun.LogMsg.V1Alpha1;

namespace Unity.FoxgloveSDK.Rerun.UnitTests
{
    public sealed class RerunMappingClockTests
    {
        [Theory]
        [InlineData(RerunTimeDomain.UnixEpoch, "source_time")]
        [InlineData(RerunTimeDomain.RosSimulation, "sim_time")]
        [InlineData(RerunTimeDomain.UnityMonotonic, "unity_time")]
        public void SeekDoesNotChangeTheRecordedDomainOrSequence(RerunTimeDomain domain, string column)
        {
            var path = Path.GetTempFileName();
            try
            {
                using (var sink = new RerunOutputSession(new RerunOutputSessionOptions
                {
                    RrdPath = path, ShutdownTimeoutMilliseconds = 5000
                }))
                {
                    for (ulong tick = 0; tick < 3; tick++)
                    {
                        var time = tick == 0 ? 5000000003UL : tick - 1;
                        Assert.True(RerunTimelineBuilder.TryBuild(time, tick, domain, out var snapshot, out var reason), reason);
                        Assert.Equal((long)tick, snapshot.GetLogTick());
                        Assert.True(sink.WriteScalar("clock", tick, snapshot));
                    }
                }
                using var input = new BinaryReader(File.OpenRead(path));
                input.BaseStream.Position = RrdConstants.StreamHeaderSize;
                int index = 0;
                while (true)
                {
                    var kind = input.ReadUInt64();
                    var payload = input.ReadBytes(checked((int)input.ReadUInt64()));
                    if (kind == RrdConstants.MsgKindEnd) break;
                    if (kind != RrdConstants.MsgKindArrowMsg) continue;
                    using var reader = new ArrowStreamReader(new MemoryStream(Log.ArrowMsg.Parser.ParseFrom(payload).Payload.ToByteArray()));
                    using var row = reader.ReadNextRecordBatch();
                    var expected = index == 0 ? 5000000003L : index - 1L;
                    Assert.Equal(index, ((Int64Array)row.Column("log_tick")).Values[0]);
                    Assert.True(((TimestampArray)row.Column("log_time")).Values[0] > 0);
                    Assert.Single(row.Schema.FieldsList, f =>
                        f.Name == "sim_time" || f.Name == "source_time" || f.Name == "unity_time");
                    if (domain == RerunTimeDomain.UnixEpoch)
                        Assert.Equal(expected, Assert.IsType<TimestampArray>(row.Column(column)).Values[0]);
                    else
                        Assert.Equal(expected, Assert.IsType<DurationArray>(row.Column(column)).Values[0]);
                    index++;
                }
                Assert.Equal(3, index);
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public void SimulatedHeaderIsOptInAndNeverMasqueradesAsEpochTime()
        {
            var router = new FoxRunIngressRouter(new FoxRunTransportId("ros2.native"),
                new FoxRunTransportId("ros2.provider"), FoxRunIngressTimeDomain.RosSimulation);
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".rrd");
            var provider = new UnityEngine.GameObject("sim-router").AddComponent<RerunTransportProvider>();
            provider.ConfigureFileOnly("sim", path, shutdownTimeoutMilliseconds: 5000);
            var registry = new FoxRunTransportProviderRegistry();
            registry.Register(provider);
            var selection = new FoxRunTransportSelection(new[] { provider.Id.Value }, false, null);
            Assert.True(registry.TryCaptureSession(selection, 17, out var session, out _));
            Assert.True(session.TryGetPublishTransport(provider.Id, out var target));
            var output = Assert.IsType<RerunTransportSession>(target);
            try
            {
                using (session)
                {
                    var image = new SensorCompressedImageFrame(7, "camera", RerunIngressRecording.Png, "png");
                    Assert.Equal(1, router.Publish(session, "/image", image, 4096).Accepted);
                }
                using var input = new BinaryReader(File.OpenRead(output.RecordingPath));
                input.BaseStream.Position = RrdConstants.StreamHeaderSize;
                while (true)
                {
                    var kind = input.ReadUInt64();
                    var payload = input.ReadBytes(checked((int)input.ReadUInt64()));
                    Assert.NotEqual(RrdConstants.MsgKindEnd, kind);
                    if (kind != RrdConstants.MsgKindArrowMsg) continue;
                    using var reader = new ArrowStreamReader(new MemoryStream(Log.ArrowMsg.Parser.ParseFrom(payload).Payload.ToByteArray()));
                    using var row = reader.ReadNextRecordBatch();
                    Assert.DoesNotContain(row.Schema.FieldsList, field => field.Name == "source_time");
                    Assert.Equal(7, Assert.IsType<DurationArray>(row.Column("sim_time")).Values[0]);
                    return;
                }
            }
            finally
            {
                session.Dispose();
                File.Delete(output.RecordingPath);
            }
        }
    }
}
