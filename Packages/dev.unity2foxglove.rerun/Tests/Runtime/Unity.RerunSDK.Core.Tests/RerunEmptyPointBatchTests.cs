// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.IO.Rrd;
using Xunit;
using Log = Rerun.LogMsg.V1Alpha1;

public sealed class RerunEmptyPointBatchTests
{
    [Fact]
    public void EmptyPointBatchClearsEachComponentAtItsOwnTimestamp()
    {
        var path = Path.GetTempFileName();
        try
        {
            using (var output = new RerunOutputSession(new RerunOutputSessionOptions
                   { RrdPath = path, ShutdownTimeoutMilliseconds = 5000 }))
            {
                var hit = new[] { new RerunPoint3DValue(1, 2, 3, 0xffffffff, 0.1f) };
                for (int i = 1; i <= 3; i++)
                    Assert.True(output.WritePoints3D("scan", i == 2 ? System.Array.Empty<RerunPoint3DValue>() : hit,
                        RerunTimelineSnapshot.Create(100 + i, i)));
            }

            Assert.True(RrdInspector.InspectFile(path).SawStreamFooter);
            using var input = new BinaryReader(File.OpenRead(path));
            input.BaseStream.Position = RrdConstants.StreamHeaderSize;
            Assert.Equal(RrdConstants.MsgKindSetStoreInfo, input.ReadUInt64());
            input.BaseStream.Seek(checked((long)input.ReadUInt64()), SeekOrigin.Current);
            Assert.Equal(RrdConstants.MsgKindArrowMsg, input.ReadUInt64());
            var arrow = Log.ArrowMsg.Parser.ParseFrom(input.ReadBytes(checked((int)input.ReadUInt64())));
            using var reader = new ArrowStreamReader(new MemoryStream(arrow.Payload.ToByteArray()));
            using var rows = reader.ReadNextRecordBatch();
            Assert.Equal("scan", rows.Schema.Metadata["rerun:entity_path"]);
            Assert.Equal(3, rows.Length);
            for (int i = 1; i <= 3; i++)
            {
                Assert.Equal(100L + i, ((TimestampArray)rows.Column("source_time")).Values[i - 1]);
                foreach (var field in new[] { "positions", "colors", "radii" })
                {
                    var data = Assert.IsType<ListArray>(rows.Column("Points3D:" + field));
                    Assert.True(data.IsValid(i - 1));
                    Assert.Equal(i == 2 ? 0 : 1, data.GetValueLength(i - 1));
                }
            }
            Assert.Equal(RrdConstants.MsgKindEnd, input.ReadUInt64());
        }
        finally { File.Delete(path); }
    }
}
