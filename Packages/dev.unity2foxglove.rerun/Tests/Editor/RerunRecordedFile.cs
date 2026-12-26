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
using Apache.Arrow.Types;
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
        private readonly int _row;

        private RerunRecordedRow(RecordBatch batch, int row, bool isStatic)
        {
            _batch = batch;
            _row = row;
            IsStatic = isStatic;
        }

        internal bool IsStatic { get; }
        internal string Path => _batch.Schema.Metadata["rerun:entity_path"];
        internal long Tick => ((Int64Array)_batch.Column("log_tick")).Values[_row];
        internal long SourceTime => ((TimestampArray)_batch.Column("source_time")).Values[_row];

        internal bool HasColumn(string name) => _batch.Schema.FieldsList.Any(field => field.Name == name);

        internal long SequenceOf(string timeline) => ((Int64Array)_batch.Column(timeline)).Values[_row];

        internal int CountOf(string column) => ((ListArray)_batch.Column(column)).GetValueLength(_row);

        internal bool FlagOf(string column) => ((BooleanArray)ItemsOf(column)).GetValue(0).Value;

        internal double NumberOf(string column) => ((DoubleArray)ItemsOf(column)).GetValue(0).Value;

        internal string TextOf(string column) => ((StringArray)ItemsOf(column)).GetString(0);

        internal float[] VectorOf(string column)
            => ((FloatArray)TuplesOf(column, out var start, out var length)).Values.Slice(start, length).ToArray();

        internal byte[] AxesOf(string column)
            => ((UInt8Array)TuplesOf(column, out var start, out var length)).Values.Slice(start, length).ToArray();

        private IArrowArray ItemsOf(string column) => ((ListArray)_batch.Column(column)).GetSlicedValues(_row);

        /// Returns the numbers of all rows, and the part that belongs to this row.
        private IArrowArray TuplesOf(string column, out int start, out int length)
        {
            var items = _batch.Column(column);
            var (first, end) = (_row, _row + 1);
            // Line strips are lists in a list.
            while (items is ListArray list)
            {
                (first, end) = (list.ValueOffsets[first], list.ValueOffsets[end]);
                items = list.Values;
            }
            var tuples = (FixedSizeListArray)items;
            var size = ((FixedSizeListType)tuples.Data.DataType).ListSize;
            start = first * size;
            length = (end - first) * size;
            return tuples.Values;
        }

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
                var batch = reader.ReadNextRecordBatch();
                for (var row = 0; row < batch.Length; row++)
                    rows.Add(new RerunRecordedRow(batch, row, arrow.IsStatic));
            }
        }
    }

    /// <summary>The last pose of every entity in a recording, or in the part of it up to a source time.</summary>
    internal static class RerunRecordedPoses
    {
        internal static Dictionary<string, Matrix4x4> In(string file) => In(RerunRecordedRow.RowsIn(file), long.MaxValue);

        internal static Dictionary<string, Matrix4x4> In(IEnumerable<RerunRecordedRow> recorded, long until) => recorded
            .Where(row => row.HasColumn("Transform3D:translation") && (row.IsStatic || row.SourceTime <= until))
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
            for (var current = path; current.Length > 0; current = RerunEntityPath.ParentOf(current))
                if (poses.TryGetValue(current, out var pose)) place = pose * place;
            return place;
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
