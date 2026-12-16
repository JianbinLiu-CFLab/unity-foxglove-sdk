// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using System.IO;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using Unity.RerunSDK.IO.Rrd;
using Xunit;
using RerunLogMsg = Rerun.LogMsg.V1Alpha1;

namespace Unity.FoxgloveSDK.Rerun.UnitTests
{
    internal sealed class RerunIngressRecording
    {
        internal static byte[] Png => System.Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

        internal string Entity;
        internal long Tick;
        internal long Time;
        internal double Scalar;
        internal float[] Values;
        internal uint[] Colors;
        internal string Mime;
        internal byte[] Bytes;

        internal static List<RerunIngressRecording> Decode(string path)
        {
            var rows = new List<RerunIngressRecording>();
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);
            stream.Position = RrdConstants.StreamHeaderSize;
            while (stream.Position < stream.Length)
            {
                var kind = reader.ReadUInt64();
                var length = checked((int)reader.ReadUInt64());
                if (kind == RrdConstants.MsgKindEnd)
                    return rows;
                var payload = reader.ReadBytes(length);
                if (kind != RrdConstants.MsgKindArrowMsg)
                    continue;
                var message = RerunLogMsg.ArrowMsg.Parser.ParseFrom(payload);
                using var ipc = new ArrowStreamReader(new MemoryStream(message.Payload.ToByteArray()));
                using var batch = ipc.ReadNextRecordBatch();
                Assert.Equal(1, batch.Length);
                var row = new RerunIngressRecording
                {
                    Entity = batch.Schema.Metadata["rerun:entity_path"],
                    Time = ((TimestampArray)batch.Column("source_time")).Values[0],
                    Tick = ((Int64Array)batch.Column("log_tick")).Values[0]
                };
                foreach (var field in batch.Schema.FieldsList)
                {
                    if (!(batch.Column(field.Name) is ListArray list))
                        continue;
                    switch (field.Name)
                    {
                        case "Points3D:positions":
                        case "Transform3D:quaternion":
                            row.Values = ((FloatArray)((FixedSizeListArray)list.Values).Values).Values.ToArray();
                            break;
                        case "Points3D:colors":
                            row.Colors = ((UInt32Array)list.Values).Values.ToArray();
                            break;
                        case "Scalars:scalars":
                            row.Scalar = ((DoubleArray)list.Values).Values[0];
                            break;
                        case "EncodedImage:blob":
                            row.Bytes = ((UInt8Array)((ListArray)list.Values).Values).Values.ToArray();
                            break;
                        case "EncodedImage:media_type":
                            row.Mime = ((StringArray)list.Values).GetString(0);
                            break;
                    }
                }
                rows.Add(row);
            }
            throw new InvalidDataException("Missing RRD footer.");
        }
    }
}
