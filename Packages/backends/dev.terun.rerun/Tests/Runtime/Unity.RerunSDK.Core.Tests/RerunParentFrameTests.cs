// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0

using Apache.Arrow;
using Apache.Arrow.Ipc;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.IO.Rrd;
using Xunit;
using ArrowMsg = Rerun.LogMsg.V1Alpha1.ArrowMsg;

public sealed class RerunParentFrameTests
{
    [Fact]
    public void ChildCanPrecedeItsParentWithoutChangingEntityPath()
    {
        var directory = Environment.GetEnvironmentVariable("RERUN_SENSOR_TEST_OUTPUT");
        var path = Path.Combine(directory ?? Path.GetTempPath(), $"hierarchy-{Guid.NewGuid():N}.rrd");
        try
        {
            using var output = new RerunOutputSession(new RerunOutputSessionOptions
                { RrdPath = path, ShutdownTimeoutMilliseconds = 5000 });
            var time = RerunTimelineSnapshot.Create(1234567890, 1);
            Assert.True(output.WriteTransform3D("frames/camera", 1, 2, 3, 0, 0, 0, 1, time, "tf#/frames/base"));
            Assert.True(output.WriteTransform3D("frames/base", 0, 0, 0, 0, 0, 0, 1, time));
            output.Stop();
            Assert.Equal(2, output.Diagnostics.Written);
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);
            stream.Position = RrdConstants.StreamHeaderSize;
            var count = 0;
            while (true)
            {
                var kind = reader.ReadUInt64();
                if (kind == RrdConstants.MsgKindEnd) break;
                var payload = reader.ReadBytes(checked((int)reader.ReadUInt64()));
                if (kind != RrdConstants.MsgKindArrowMsg) continue;
                using var ipc = new ArrowStreamReader(new MemoryStream(ArrowMsg.Parser.ParseFrom(payload).Payload.ToByteArray()));
                using var row = ipc.ReadNextRecordBatch();
                Assert.NotNull(row);
                var entity = row.Schema.Metadata["rerun:entity_path"];
                if (count++ == 0)
                {
                    Assert.Equal("frames/camera", entity);
                    var parent = (ListArray)row.Column("Transform3D:parent_frame");
                    Assert.Equal("tf#/frames/base", ((StringArray)parent.Values).GetString(0));
                }
                else
                {
                    Assert.Equal("frames/base", entity);
                    Assert.DoesNotContain(row.Schema.FieldsList, field => field.Name == "Transform3D:parent_frame");
                }
            }
            Assert.Equal(2, count);
        }
        finally
        {
            if (directory == null) File.Delete(path);
        }
    }
}
