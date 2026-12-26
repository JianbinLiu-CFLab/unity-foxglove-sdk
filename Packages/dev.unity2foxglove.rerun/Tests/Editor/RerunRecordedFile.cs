// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor
// Purpose: Reads the rows of a finished recording for the tests in this folder.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using NUnit.Framework;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.IO.Rrd;
using Unity.RerunSDK.Unity;
using UnityEngine;
using Log = Rerun.LogMsg.V1Alpha1;

namespace Unity.RerunSDK.Editor.Tests
{
    /// <summary>One row of an uncompressed recording.</summary>
    internal sealed class RerunRecordedRow
    {
        private readonly RecordBatch _batch;

        private RerunRecordedRow(RecordBatch batch, bool isStatic)
        {
            _batch = batch;
            IsStatic = isStatic;
        }

        internal bool IsStatic { get; }
        internal string Path => _batch.Schema.Metadata["rerun:entity_path"];
        internal long Tick => ((Int64Array)_batch.Column("log_tick")).Values[0];
        internal long SourceTime => ((TimestampArray)_batch.Column("source_time")).Values[0];

        internal bool HasColumn(string name) => _batch.Schema.FieldsList.Any(field => field.Name == name);

        internal int CountOf(string column) => ((ListArray)_batch.Column(column)).GetValueLength(0);

        internal bool FlagOf(string column) => ((BooleanArray)((ListArray)_batch.Column(column)).Values).GetValue(0).Value;

        internal double NumberOf(string column) => ((DoubleArray)((ListArray)_batch.Column(column)).Values).GetValue(0).Value;

        internal string TextOf(string column) => ((StringArray)((ListArray)_batch.Column(column)).Values).GetString(0);

        internal float[] VectorOf(string column)
        {
            var values = _batch.Column(column);
            while (values is ListArray list) values = list.Values;
            return ((FloatArray)((FixedSizeListArray)values).Values).Values.ToArray();
        }

        internal byte[] AxesOf(string column)
            => ((UInt8Array)((FixedSizeListArray)((ListArray)_batch.Column(column)).Values).Values).Values.ToArray();

        internal static List<RerunRecordedRow> RowsIn(string file)
        {
            var rows = new List<RerunRecordedRow>();
            using var input = new BinaryReader(File.OpenRead(file));
            input.BaseStream.Position = RrdConstants.StreamHeaderSize;
            while (true)
            {
                var kind = input.ReadUInt64();
                var payload = input.ReadBytes(checked((int)input.ReadUInt64()));
                if (kind == RrdConstants.MsgKindEnd) return rows;
                if (kind != RrdConstants.MsgKindArrowMsg) continue;
                var arrow = Log.ArrowMsg.Parser.ParseFrom(payload);
                using var reader = new ArrowStreamReader(new MemoryStream(arrow.Payload.ToByteArray()));
                rows.Add(new RerunRecordedRow(reader.ReadNextRecordBatch(), arrow.IsStatic));
            }
        }
    }

    /// <summary>The last pose of every entity in a recording.</summary>
    internal static class RerunRecordedPoses
    {
        internal static Dictionary<string, Matrix4x4> In(string file) => RerunRecordedRow.RowsIn(file)
            .Where(row => row.HasColumn("Transform3D:translation"))
            .GroupBy(row => row.Path).ToDictionary(rows => rows.Key, rows =>
            {
                var row = rows.Last();
                var t = row.VectorOf("Transform3D:translation");
                var q = row.VectorOf("Transform3D:quaternion");
                return Matrix4x4.TRS(new Vector3(t[0], t[1], t[2]), new Quaternion(q[0], q[1], q[2], q[3]), Vector3.one);
            });

        /// Combines the poses along the path like the Viewer does.
        internal static Matrix4x4 PlaceOf(Dictionary<string, Matrix4x4> poses, string path)
        {
            var place = Matrix4x4.identity;
            for (var end = path.IndexOf('/'); end >= 0; end = path.IndexOf('/', end + 1))
                if (poses.TryGetValue(path.Substring(0, end), out var above)) place *= above;
            return poses.TryGetValue(path, out var pose) ? place * pose : place;
        }

        internal static void AssertEndsUpAt(Dictionary<string, Matrix4x4> poses, Transform part, string path = null)
        {
            path ??= RerunEntityPath.FromGameObject(part.gameObject).Value;
            Assert.IsTrue(poses.ContainsKey(path), path + " is not in " + string.Join(", ", poses.Keys));
            var pose = PlaceOf(poses, path);
            Assert.Less(Vector3.Distance(RerunCoordinateConverter.ToRerunPosition(part.position), pose.GetColumn(3)), 1e-4f);
            Assert.Less(Quaternion.Angle(RerunCoordinateConverter.ToRerunRotation(part.rotation), pose.rotation), 0.05f);
        }
    }
}
