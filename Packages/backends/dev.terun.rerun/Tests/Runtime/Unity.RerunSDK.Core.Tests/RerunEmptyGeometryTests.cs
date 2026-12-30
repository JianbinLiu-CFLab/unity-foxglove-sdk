// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0

using Apache.Arrow;
using Apache.Arrow.Ipc;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Unity.RerunSDK.IO.Rrd;
using Xunit;
using ArrowMsg = Rerun.LogMsg.V1Alpha1.ArrowMsg;

public sealed class RerunEmptyGeometryTests
{
    [Fact]
    public void EmptyBatchesWriteExplicitEmptyComponentsAtTheReplacementTick()
    {
        var folder = Environment.GetEnvironmentVariable("RERUN_SENSOR_TEST_OUTPUT");
        var path = Path.Combine(folder ?? Path.GetTempPath(), $"replace-{Guid.NewGuid():N}.rrd");
        try
        {
            using var session = new RerunOutputSession(new RerunOutputSessionOptions
                { RrdPath = path, ShutdownTimeoutMilliseconds = 5000 });
            var time = RerunTimelineSnapshot.Create(120, 8);
            Assert.False(session.WriteBoxes3D("arm/boxes", null!, time));
            Assert.False(session.WriteLineStrips3D("arm/lines", null!, time));
            Assert.True(session.WriteBoxes3D("arm/boxes", System.Array.Empty<RerunBox3D>(), time));
            Assert.True(session.WriteLineStrips3D("arm/lines", System.Array.Empty<RerunLineStrip3D>(), time));
            session.Stop();
            Assert.Equal(2, session.Diagnostics.Written);
            Assert.Equal(2, session.Diagnostics.Dropped);
            Assert.True(RrdInspector.InspectFile(path).SawStreamFooter);
            using var reader = new BinaryReader(File.OpenRead(path));
            reader.BaseStream.Position = RrdConstants.StreamHeaderSize;
            int count = 0;
            while (true)
            {
                var kind = reader.ReadUInt64();
                var bytes = reader.ReadBytes(checked((int)reader.ReadUInt64()));
                if (kind == RrdConstants.MsgKindEnd) break;
                if (kind != RrdConstants.MsgKindArrowMsg) continue;
                using var ipc = new ArrowStreamReader(new MemoryStream(ArrowMsg.Parser.ParseFrom(bytes).Payload.ToByteArray()));
                using var row = ipc.ReadNextRecordBatch();
                Assert.Equal(count == 0 ? "arm/boxes" : "arm/lines", row.Schema.Metadata["rerun:entity_path"]);
                Assert.Equal(8, ((Int64Array)row.Column("log_tick")).Values[0]);
                var components = row.Arrays.OfType<ListArray>().ToArray();
                Assert.Equal(count++ == 0 ? 4 : 2, components.Length);
                foreach (var component in components)
                {
                    Assert.True(component.IsValid(0));
                    Assert.Equal(0, component.GetValueLength(0));
                }
            }
            Assert.Equal(2, count);
        }
        finally
        {
            if (folder == null) File.Delete(path);
        }
    }
}
