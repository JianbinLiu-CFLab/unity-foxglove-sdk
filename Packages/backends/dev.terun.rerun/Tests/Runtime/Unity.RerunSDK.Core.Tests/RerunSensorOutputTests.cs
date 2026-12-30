// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0

using Apache.Arrow;
using Apache.Arrow.Ipc;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Unity.RerunSDK.IO.Rrd;
using Xunit;
using ArrowMsg = Rerun.LogMsg.V1Alpha1.ArrowMsg;

public sealed class RerunSensorOutputTests
{
    private const long CaptureTime = 1_700_000_000_000_000_123;

    [Fact]
    public void SensorRowsKeepIntrinsicsGeometryAndSourceTime()
    {
        var directory = Environment.GetEnvironmentVariable("RERUN_SENSOR_TEST_OUTPUT");
        var path = Path.Combine(directory ?? Path.GetTempPath(), $"sensor-{Guid.NewGuid():N}.rrd");
        try
        {
            using var output = new RerunOutputSession(new RerunOutputSessionOptions
                { RrdPath = path, ShutdownTimeoutMilliseconds = 5000 });
            var time = RerunTimelineSnapshot.Create(CaptureTime, 7);
            var center = new RerunVec3(1, 2, 3);
            var half = new RerunVec3(4, 5, 6);
            var boxes = new[] { new RerunBox3D(center, half, new RerunQuat(0, 0, 0, 1), 0x123456ff) };
            var vertices = new[] { center, half };
            var strips = new[] { new RerunLineStrip3D(vertices, 0xff0000ff) };
            Assert.True(output.WritePinhole("camera", new RerunPinhole(640, 480, 390, 395, 300, 241), time));
            Assert.True(output.WriteBoxes3D("world/box", boxes, time));
            Assert.True(output.WriteLineStrips3D("world/path", strips, time));
            boxes[0] = default;
            vertices[0] = default;
            output.Stop();
            Assert.Equal(3, output.Diagnostics.Written);
            Assert.Equal(0, output.Diagnostics.Faulted);
            Assert.True(RrdInspector.InspectFile(path).SawStreamFooter);
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);
            stream.Position = RrdConstants.StreamHeaderSize;
            using var lens = ReadSensorRow(reader, "camera");
            Assert.Equal(new float[] { 390, 0, 0, 0, 395, 0, 300, 241, 1 }, VectorValues(lens, "Pinhole:image_from_camera"));
            Assert.Equal(new float[] { 640, 480 }, VectorValues(lens, "Pinhole:resolution"));
            Assert.False(lens.Schema.GetFieldByName("Pinhole:resolution").Metadata.ContainsKey("rerun:is_static"));
            using var box = ReadSensorRow(reader, "world/box");
            Assert.Equal(new float[] { 1, 2, 3 }, VectorValues(box, "Boxes3D:centers"));
            Assert.Equal(new float[] { 4, 5, 6 }, VectorValues(box, "Boxes3D:half_sizes"));
            Assert.Equal(new float[] { 0, 0, 0, 1 }, VectorValues(box, "Boxes3D:quaternions"));
            using var line = ReadSensorRow(reader, "world/path");
            Assert.Equal(new float[] { 1, 2, 3, 4, 5, 6 }, VectorValues(line, "LineStrips3D:strips"));
        }
        finally
        {
            if (directory == null) File.Delete(path);
        }
    }

    [Fact]
    public void InvalidStoppedAndOverBudgetInputsDoNotEnterTheEncoder()
    {
        var path = Path.Combine(Path.GetTempPath(), $"rejected-{Guid.NewGuid():N}.rrd");
        try
        {
            using var output = new RerunOutputSession(new RerunOutputSessionOptions
                { RrdPath = path, MaximumQueueBytes = 2048 });
            var time = RerunTimelineSnapshot.Create(CaptureTime, 1);
            Assert.False(output.WritePinhole("camera", default, time));
            Assert.False(output.WritePinhole("camera", new RerunPinhole(32, 24, 3, 4, float.NaN, 0), time));
            Assert.False(output.WriteLineStrips3D("path", new RerunLineStrip3D[1], time));
            Assert.False(output.WriteBoxes3D("boxes", new RerunBox3D[1024], time));
            var strips = new[] { new RerunLineStrip3D(new UnreadableVertices(), 0xffffffff) };
            Assert.False(output.WriteLineStrips3D("path", strips, time));
            output.Stop();
            Assert.False(output.WriteLineStrips3D("path", strips, time));
            Assert.Equal(0, output.Diagnostics.Written);
            Assert.Equal(0, output.Diagnostics.Faulted);
            Assert.Equal(6, output.Diagnostics.Dropped);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static RecordBatch ReadSensorRow(BinaryReader reader, string expectedPath)
    {
        while (true)
        {
            var kind = reader.ReadUInt64();
            var payload = reader.ReadBytes(checked((int)reader.ReadUInt64()));
            Assert.NotEqual(RrdConstants.MsgKindEnd, kind);
            if (kind != RrdConstants.MsgKindArrowMsg) continue;
            var message = ArrowMsg.Parser.ParseFrom(payload);
            using var ipc = new ArrowStreamReader(new MemoryStream(message.Payload.ToByteArray()));
            var batch = ipc.ReadNextRecordBatch();
            Assert.NotNull(batch);
            Assert.Equal(expectedPath, batch.Schema.Metadata["rerun:entity_path"]);
            Assert.Equal(CaptureTime, ((TimestampArray)batch.Column("source_time")).Values[0]);
            Assert.Equal(7, ((Int64Array)batch.Column("log_tick")).Values[0]);
            return batch;
        }
    }

    private static float[] VectorValues(RecordBatch row, string name)
    {
        var values = ((ListArray)row.Column(name)).Values;
        if (values is ListArray lines) values = lines.Values;
        return ((FloatArray)((FixedSizeListArray)values).Values).Values.ToArray();
    }

    private sealed class UnreadableVertices : IReadOnlyList<RerunVec3>
    {
        public int Count => int.MaxValue;
        public RerunVec3 this[int index] => throw new InvalidOperationException();
        public IEnumerator<RerunVec3> GetEnumerator() => throw new InvalidOperationException();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
