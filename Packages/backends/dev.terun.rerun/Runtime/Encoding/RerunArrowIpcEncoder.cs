// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Encoding
// Purpose: Defines managed Rerun encoding primitives used by RRD files and live transport.

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Apache.Arrow;
using Apache.Arrow.Arrays;
using Apache.Arrow.Ipc;
using Apache.Arrow.Types;
using Unity.RerunSDK.Core;

namespace Unity.RerunSDK.Encoding
{
    /// Produces Arrow IPC stream bytes for Rerun archetype chunks.
    internal static partial class RerunArrowIpcEncoder
    {
        /// <summary>Unity2Rerun currently writes each encoded component batch as a single Rerun row.</summary>
        private const int RowCount = 1;
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        public static byte[] EncodeTextLogArrowIpc(
            string entityPath, string text, string level,
            RerunTuid rowId, RerunTuid chunkId,
            IReadOnlyList<RerunTimelineEntry> timelines)
        {
            return Serialize(BuildTextLogRow(entityPath, text, level, rowId, chunkId, timelines));
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        internal static RecordBatch BuildTextLogRow(
            string entityPath, string text, string level,
            RerunTuid rowId, RerunTuid chunkId,
            IReadOnlyList<RerunTimelineEntry> timelines)
        {
            var fields = new List<Field> { CreateRowIdField() };
            foreach (var t in timelines)
                fields.Add(CreateTimelineFieldFor(t.Kind, t.Name));
            var textType = new ListType(new Field("item", StringType.Default, true));
            fields.Add(CreateComponentField("TextLog:text", "rerun.archetypes.TextLog", "rerun.components.Text", textType));
            var levelType = new ListType(new Field("item", StringType.Default, true));
            fields.Add(CreateComponentField("TextLog:level", "rerun.archetypes.TextLog", "rerun.components.TextLogLevel", levelType));
            var schema = new Schema(fields, MakeBatchMetadata(entityPath, chunkId));

            var arrays = new List<IArrowArray> { CreateTuidColumn(rowId) };
            AppendTimelineValues(arrays, timelines);
            arrays.Add(CreateStringComponentColumn(text ?? ""));
            arrays.Add(CreateStringComponentColumn(level ?? "INFO"));
            return new RecordBatch(schema, arrays, RowCount);
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        public static byte[] EncodeScalarArrowIpc(
            string entityPath, double value,
            RerunTuid rowId, RerunTuid chunkId,
            IReadOnlyList<RerunTimelineEntry> timelines)
        {
            return Serialize(BuildScalarRow(entityPath, value, rowId, chunkId, timelines));
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        internal static RecordBatch BuildScalarRow(
            string entityPath, double value,
            RerunTuid rowId, RerunTuid chunkId,
            IReadOnlyList<RerunTimelineEntry> timelines)
        {
            var fields = new List<Field> { CreateRowIdField() };
            foreach (var t in timelines)
                fields.Add(CreateTimelineFieldFor(t.Kind, t.Name));
            fields.Add(CreateComponentField("Scalars:scalars", "rerun.archetypes.Scalars", "rerun.components.Scalar",
                new ListType(new Field("item", DoubleType.Default, true))));
            var schema = new Schema(fields, MakeBatchMetadata(entityPath, chunkId));

            var arrays = new List<IArrowArray> { CreateTuidColumn(rowId) };
            AppendTimelineValues(arrays, timelines);
            arrays.Add(CreateDoubleComponentColumn(value));
            return new RecordBatch(schema, arrays, RowCount);
        }
        /// <summary>Encodes a row that empties an entity and, if recursive, everything below it.</summary>
        internal static RecordBatch BuildClearRow(
            string entityPath, bool recursive,
            RerunTuid rowId, RerunTuid chunkId,
            IReadOnlyList<RerunTimelineEntry> timelines)
        {
            var fields = new List<Field> { CreateRowIdField() };
            foreach (var t in timelines)
                fields.Add(CreateTimelineFieldFor(t.Kind, t.Name));
            fields.Add(CreateComponentField("Clear:is_recursive", "rerun.archetypes.Clear",
                "rerun.components.ClearIsRecursive", new ListType(new Field("item", BooleanType.Default, true))));
            var schema = new Schema(fields, MakeBatchMetadata(entityPath, chunkId));

            var arrays = new List<IArrowArray> { CreateTuidColumn(rowId) };
            AppendTimelineValues(arrays, timelines);
            arrays.Add(WrapComponentInstancesInList(1, new BooleanArray.Builder().Append(recursive).Build()));
            return new RecordBatch(schema, arrays, RowCount);
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        public static byte[] EncodeTransform3DArrowIpc(
            string entityPath,
            float tx, float ty, float tz,
            float qx, float qy, float qz, float qw,
            RerunTuid rowId, RerunTuid chunkId,
            IReadOnlyList<RerunTimelineEntry> timelines)
        {
            return Serialize(BuildTransform3DRow(entityPath, tx, ty, tz, qx, qy, qz, qw, rowId, chunkId, timelines));
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        internal static RecordBatch BuildTransform3DRow(
            string entityPath,
            float tx, float ty, float tz,
            float qx, float qy, float qz, float qw,
            RerunTuid rowId, RerunTuid chunkId,
            IReadOnlyList<RerunTimelineEntry> timelines, string? parentFrame = null)
        {
            var fields = new List<Field> { CreateRowIdField() };
            foreach (var t in timelines)
                fields.Add(CreateTimelineFieldFor(t.Kind, t.Name));
            var transInner = new FixedSizeListType(new Field("item", FloatType.Default, false), 3);
            fields.Add(CreateComponentField("Transform3D:translation", "rerun.archetypes.Transform3D", "rerun.components.Translation3D",
                new ListType(new Field("item", transInner, true))));
            var quatInner = new FixedSizeListType(new Field("item", FloatType.Default, false), 4);
            fields.Add(CreateComponentField("Transform3D:quaternion", "rerun.archetypes.Transform3D", "rerun.components.RotationQuat",
                new ListType(new Field("item", quatInner, true))));
            if (parentFrame != null)
                fields.Add(CreateComponentField("Transform3D:parent_frame", "rerun.archetypes.Transform3D",
                    "rerun.components.TransformFrameId", new ListType(new Field("item", StringType.Default, true))));
            var schema = new Schema(fields, MakeBatchMetadata(entityPath, chunkId));

            var arrays = new List<IArrowArray> { CreateTuidColumn(rowId) };
            AppendTimelineValues(arrays, timelines);
            arrays.Add(CreateFloatVectorComponentColumn(tx, ty, tz));
            arrays.Add(CreateFloatVectorComponentColumn(qx, qy, qz, qw));
            if (parentFrame != null)
                arrays.Add(CreateStringComponentColumn(parentFrame));
            return new RecordBatch(schema, arrays, RowCount);
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        public static byte[] EncodeViewCoordinatesArrowIpc(
            string entityPath, byte x, byte y, byte z,
            RerunTuid rowId, RerunTuid chunkId)
        {
            return Serialize(BuildViewCoordinatesRow(entityPath, x, y, z, rowId, chunkId));
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        internal static RecordBatch BuildViewCoordinatesRow(
            string entityPath, byte x, byte y, byte z,
            RerunTuid rowId, RerunTuid chunkId)
        {
            var innerFsl = new FixedSizeListType(new Field("item", new UInt8Type(), false), 3);
            var fields = new Field[] {
                CreateRowIdField(),
                CreateComponentField("ViewCoordinates:xyz", "rerun.archetypes.ViewCoordinates", "rerun.components.ViewCoordinates",
                    new ListType(new Field("item", innerFsl, true)), isStatic: true),
            };
            var schema = new Schema(fields, MakeBatchMetadata(entityPath, chunkId));

            IArrowArray[] arrays = {
                CreateTuidColumn(rowId),
                CreateByteVectorComponentColumn(x, y, z),
            };
            return new RecordBatch(schema, arrays, RowCount);
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        public static byte[] EncodePinholeArrowIpc(
            string entityPath, RerunPinhole pinhole,
            RerunTuid rowId, RerunTuid chunkId)
        {
            return Serialize(BuildPinholeRow(entityPath, pinhole, rowId, chunkId));
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        internal static RecordBatch BuildPinholeRow(
            string entityPath, RerunPinhole pinhole,
            RerunTuid rowId, RerunTuid chunkId, IReadOnlyList<RerunTimelineEntry>? timelines = null)
        {
            timelines ??= System.Array.Empty<RerunTimelineEntry>();
            var isStatic = timelines.Count == 0;
            var matrixInner = new FixedSizeListType(new Field("item", FloatType.Default, false), 9);
            var resolutionInner = new FixedSizeListType(new Field("item", FloatType.Default, false), 2);
            var cameraXyzInner = new FixedSizeListType(new Field("item", new UInt8Type(), false), 3);

            var fields = new List<Field> { CreateRowIdField() };
            foreach (var timeline in timelines)
                fields.Add(CreateTimelineFieldFor(timeline.Kind, timeline.Name));
            fields.AddRange(new[] {
                CreateComponentField("Pinhole:image_from_camera", "rerun.archetypes.Pinhole", "rerun.components.PinholeProjection",
                    new ListType(new Field("item", matrixInner, true)), isStatic: isStatic),
                CreateComponentField("Pinhole:resolution", "rerun.archetypes.Pinhole", "rerun.components.Resolution",
                    new ListType(new Field("item", resolutionInner, true)), isStatic: isStatic),
                CreateComponentField("Pinhole:camera_xyz", "rerun.archetypes.Pinhole", "rerun.components.ViewCoordinates",
                    new ListType(new Field("item", cameraXyzInner, true)), isStatic: isStatic),
                CreateComponentField("Pinhole:image_plane_distance", "rerun.archetypes.Pinhole", "rerun.components.ImagePlaneDistance",
                    new ListType(new Field("item", FloatType.Default, true)), isStatic: isStatic),
                CreateComponentField("Pinhole:color", "rerun.archetypes.Pinhole", "rerun.components.Color",
                    new ListType(new Field("item", new UInt32Type(), true)), isStatic: isStatic),
                CreateComponentField("Pinhole:line_width", "rerun.archetypes.Pinhole", "rerun.components.Radius",
                    new ListType(new Field("item", FloatType.Default, true)), isStatic: isStatic),
            });
            var schema = new Schema(fields, MakeBatchMetadata(entityPath, chunkId));

            var arrays = new List<IArrowArray> { CreateTuidColumn(rowId) };
            AppendTimelineValues(arrays, timelines);
            arrays.AddRange(new IArrowArray[] {
                CreateFloatVectorComponentColumn(
                    pinhole.Fx, 0f, 0f,
                    0f, pinhole.Fy, 0f,
                    pinhole.Cx, pinhole.Cy, 1f),
                CreateFloatVectorComponentColumn(pinhole.Width, pinhole.Height),
                CreateByteVectorComponentColumn(
                    RerunPinhole.CameraXyzRight,
                    RerunPinhole.CameraXyzUp,
                    RerunPinhole.CameraXyzBack),
                CreateFloatComponentColumn(pinhole.ImagePlaneDistance),
                CreateUInt32ComponentColumn(pinhole.ColorRgba),
                CreateFloatComponentColumn(pinhole.LineWidth),
            });
            return new RecordBatch(schema, arrays, RowCount);
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        public static byte[] EncodeEncodedImageArrowIpc(
            string entityPath, byte[] encodedBytes, string mediaType,
            RerunTuid rowId, RerunTuid chunkId,
            IReadOnlyList<RerunTimelineEntry> timelines)
        {
            return Serialize(BuildEncodedImageRow(entityPath, encodedBytes, mediaType, rowId, chunkId, timelines));
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        internal static RecordBatch BuildEncodedImageRow(
            string entityPath, byte[] encodedBytes, string mediaType,
            RerunTuid rowId, RerunTuid chunkId,
            IReadOnlyList<RerunTimelineEntry> timelines)
        {
            var fields = new List<Field> { CreateRowIdField() };
            foreach (var t in timelines)
                fields.Add(CreateTimelineFieldFor(t.Kind, t.Name));
            var blobValueType = new ListType(new Field("item", new UInt8Type(), false));
            fields.Add(CreateComponentField("EncodedImage:blob", "rerun.archetypes.EncodedImage", "rerun.components.Blob",
                new ListType(new Field("item", blobValueType, true))));
            fields.Add(CreateComponentField("EncodedImage:media_type", "rerun.archetypes.EncodedImage", "rerun.components.MediaType",
                new ListType(new Field("item", StringType.Default, true))));
            var schema = new Schema(fields, MakeBatchMetadata(entityPath, chunkId));

            var arrays = new List<IArrowArray> { CreateTuidColumn(rowId) };
            AppendTimelineValues(arrays, timelines);
            arrays.Add(CreateBlobComponentColumn(encodedBytes ?? System.Array.Empty<byte>()));
            arrays.Add(CreateStringComponentColumn(mediaType ?? ""));
            return new RecordBatch(schema, arrays, RowCount);
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        public static byte[] EncodeBoxes3DArrowIpc(
            string entityPath, IReadOnlyList<RerunBox3D> boxes,
            RerunTuid rowId, RerunTuid chunkId,
            IReadOnlyList<RerunTimelineEntry> timelines)
        {
            return Serialize(BuildBoxes3DRow(entityPath, boxes, rowId, chunkId, timelines));
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        internal static RecordBatch BuildBoxes3DRow(
            string entityPath, IReadOnlyList<RerunBox3D> boxes,
            RerunTuid rowId, RerunTuid chunkId,
            IReadOnlyList<RerunTimelineEntry> timelines)
        {
            var fields = new List<Field> { CreateRowIdField() };
            foreach (var t in timelines)
                fields.Add(CreateTimelineFieldFor(t.Kind, t.Name));

            var vec3Inner = new FixedSizeListType(new Field("item", FloatType.Default, false), 3);
            var quatInner = new FixedSizeListType(new Field("item", FloatType.Default, false), 4);
            fields.Add(CreateComponentField("Boxes3D:half_sizes", "rerun.archetypes.Boxes3D", "rerun.components.HalfSize3D",
                new ListType(new Field("item", vec3Inner, true))));
            fields.Add(CreateComponentField("Boxes3D:centers", "rerun.archetypes.Boxes3D", "rerun.components.Translation3D",
                new ListType(new Field("item", vec3Inner, true))));
            fields.Add(CreateComponentField("Boxes3D:quaternions", "rerun.archetypes.Boxes3D", "rerun.components.RotationQuat",
                new ListType(new Field("item", quatInner, true))));
            fields.Add(CreateComponentField("Boxes3D:colors", "rerun.archetypes.Boxes3D", "rerun.components.Color",
                new ListType(new Field("item", new UInt32Type(), true))));
            var schema = new Schema(fields, MakeBatchMetadata(entityPath, chunkId));

            var arrays = new List<IArrowArray> { CreateTuidColumn(rowId) };
            AppendTimelineValues(arrays, timelines);
            arrays.Add(CreateVec3ComponentColumn(boxes, b => b.HalfSize));
            arrays.Add(CreateVec3ComponentColumn(boxes, b => b.Center));
            arrays.Add(CreateQuatComponentColumn(boxes));
            arrays.Add(CreateUInt32ComponentColumn(boxes, b => b.ColorRgba));
            return new RecordBatch(schema, arrays, RowCount);
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        public static byte[] EncodeLineStrips3DArrowIpc(
            string entityPath, IReadOnlyList<RerunLineStrip3D> strips,
            RerunTuid rowId, RerunTuid chunkId,
            IReadOnlyList<RerunTimelineEntry> timelines)
        {
            return Serialize(BuildLineStrips3DRow(entityPath, strips, rowId, chunkId, timelines));
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        internal static RecordBatch BuildLineStrips3DRow(
            string entityPath, IReadOnlyList<RerunLineStrip3D> strips,
            RerunTuid rowId, RerunTuid chunkId,
            IReadOnlyList<RerunTimelineEntry> timelines)
        {
            var fields = new List<Field> { CreateRowIdField() };
            foreach (var t in timelines)
                fields.Add(CreateTimelineFieldFor(t.Kind, t.Name));

            var vec3Inner = new FixedSizeListType(new Field("item", FloatType.Default, false), 3);
            var lineStripValueType = new ListType(new Field("item", vec3Inner, false));
            fields.Add(CreateComponentField("LineStrips3D:strips", "rerun.archetypes.LineStrips3D", "rerun.components.LineStrip3D",
                new ListType(new Field("item", lineStripValueType, true))));
            fields.Add(CreateComponentField("LineStrips3D:colors", "rerun.archetypes.LineStrips3D", "rerun.components.Color",
                new ListType(new Field("item", new UInt32Type(), true))));
            var schema = new Schema(fields, MakeBatchMetadata(entityPath, chunkId));

            var arrays = new List<IArrowArray> { CreateTuidColumn(rowId) };
            AppendTimelineValues(arrays, timelines);
            arrays.Add(CreateLineStripPointsColumn(strips));
            arrays.Add(CreateUInt32ComponentColumn(strips, s => s.ColorRgba));
            return new RecordBatch(schema, arrays, RowCount);
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        public static byte[] EncodePoints3DArrowIpc(
            string entityPath, IReadOnlyList<RerunPoint3D> points,
            RerunTuid rowId, RerunTuid chunkId,
            IReadOnlyList<RerunTimelineEntry> timelines)
        {
            return Serialize(BuildPoints3DRow(entityPath, points, rowId, chunkId, timelines));
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        internal static RecordBatch BuildPoints3DRow(
            string entityPath, IReadOnlyList<RerunPoint3D> points,
            RerunTuid rowId, RerunTuid chunkId,
            IReadOnlyList<RerunTimelineEntry> timelines)
        {
            var fields = new List<Field> { CreateRowIdField() };
            foreach (var t in timelines)
                fields.Add(CreateTimelineFieldFor(t.Kind, t.Name));

            var vec3Inner = new FixedSizeListType(new Field("item", FloatType.Default, false), 3);
            fields.Add(CreateComponentField("Points3D:positions", "rerun.archetypes.Points3D", "rerun.components.Position3D",
                new ListType(new Field("item", vec3Inner, true))));
            fields.Add(CreateComponentField("Points3D:colors", "rerun.archetypes.Points3D", "rerun.components.Color",
                new ListType(new Field("item", new UInt32Type(), true))));
            fields.Add(CreateComponentField("Points3D:radii", "rerun.archetypes.Points3D", "rerun.components.Radius",
                new ListType(new Field("item", FloatType.Default, true))));
            var schema = new Schema(fields, MakeBatchMetadata(entityPath, chunkId));

            var arrays = new List<IArrowArray> { CreateTuidColumn(rowId) };
            AppendTimelineValues(arrays, timelines);
            arrays.Add(CreateVec3ComponentColumn(points, p => p.Position));
            arrays.Add(CreateUInt32ComponentColumn(points, p => p.ColorRgba));
            arrays.Add(CreateFloatComponentColumn(points, p => p.Radius));
            return new RecordBatch(schema, arrays, RowCount);
        }

        // -- field builders --
        /// <summary>
        /// Creates the requested SDK helper object.
        /// </summary>
        internal static Field CreateRowIdField()
        {
            var meta = new Dictionary<string, string> {
                { "rerun:kind", "control" },
                { "ARROW:extension:name", "rerun.datatypes.TUID" },
                { "ARROW:extension:metadata", @"{""namespace"":""row""}" }
            };
            return new Field("row_id", new FixedSizeBinaryType(16), false, meta);
        }
        /// <summary>
        /// Creates the requested SDK helper object.
        /// </summary>
        internal static Field CreateTimelineFieldFor(RerunTimelineKind kind, string name)
        {
            var meta = new Dictionary<string, string> {
                { "rerun:kind", "index" },
                { "rerun:index_name", name }
            };
            IArrowType type = kind switch
            {
                RerunTimelineKind.TimestampNs => new TimestampType(TimeUnit.Nanosecond, (string?)null),
                RerunTimelineKind.DurationNs => DurationType.Nanosecond,
                _ => Int64Type.Default,
            };
            return new Field(name, type, false, meta);
        }
        /// <summary>
        /// Creates the requested SDK helper object.
        /// </summary>
        internal static Field CreateComponentField(string name, string archetype, string compType,
            IArrowType fieldType, bool isStatic = false)
        {
            var meta = new Dictionary<string, string> {
                { "rerun:kind", "data" },
                { "rerun:component", name },
                { "rerun:archetype", archetype },
                { "rerun:component_type", compType }
            };
            if (isStatic) meta["rerun:is_static"] = "true";
            return new Field(name, fieldType, true, meta);
        }

        internal static Dictionary<string, string> MakeBatchMetadata(string entityPath, RerunTuid chunkId)
        {
            return new() {
                { "sorbet:version", "0.1.3" },
                { "rerun:id", RerunTuidGenerator.ToHexString(chunkId) },
                { "rerun:entity_path", entityPath }
            };
        }

        /// <summary>Puts rows with the same columns into one batch, in the order of their IDs.</summary>
        internal static RecordBatch Merge(IReadOnlyList<RerunRow> rows, RerunTuid chunkId)
        {
            var ordered = rows.OrderBy(row => row.RowId.TimeNs).ThenBy(row => row.RowId.Inc).ToList();
            var schema = new Schema(rows[0].Columns.Schema.FieldsList, MakeBatchMetadata(rows[0].EntityPath, chunkId));
            var arrays = new List<IArrowArray>();
            for (var i = 0; i < schema.FieldsList.Count; i++)
                arrays.Add(ArrowArrayConcatenator.Concatenate(ordered.Select(row => row.Columns.Column(i)).ToList()));
            return new RecordBatch(schema, arrays, rows.Count);
        }

        // -- column builders --
        internal static byte[] Serialize(RecordBatch batch)
        {
            using var ms = new MemoryStream();
            using (var writer = new ArrowStreamWriter(ms, batch.Schema, leaveOpen: true))
            {
                writer.WriteRecordBatch(batch);
            }
            return ms.ToArray();
        }
    }
}
