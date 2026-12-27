// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Encoding
// Purpose: Defines managed Rerun encoding primitives used by RRD files and live transport.

#nullable disable

using System;
using System.Collections.Generic;
using System.Linq;
using Unity.RerunSDK.Core;
using static Unity.RerunSDK.IO.Rrd.RrdConstants;
using RecordBatch = Apache.Arrow.RecordBatch;
using RerunCommon = Rerun.Common.V1Alpha1;

namespace Unity.RerunSDK.Encoding
{
    /// <summary>
    /// Provides Managed Rerun Encoder support for Unity2Rerun.
    /// </summary>
    internal class ManagedRerunEncoder : IRerunEncoder
    {
        private readonly RerunRecordingCompression _recordingCompression;
        private readonly RerunPayloadTargets _payloadTargets;
        private readonly bool _keepSmallRows;

        public ManagedRerunEncoder()
            : this(RerunRecordingCompression.None, RerunPayloadTargets.Both)
        {
        }

        public ManagedRerunEncoder(RerunRecordingCompression recordingCompression)
            : this(recordingCompression, RerunPayloadTargets.Both)
        {
        }

        public ManagedRerunEncoder(
            RerunRecordingCompression recordingCompression,
            RerunPayloadTargets payloadTargets,
            bool keepSmallRows = false)
        {
            _keepSmallRows = keepSmallRows && (payloadTargets & RerunPayloadTargets.Rrd) != 0;
            _recordingCompression = recordingCompression;
            _payloadTargets = payloadTargets == 0 ? RerunPayloadTargets.Both : payloadTargets;
        }

        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        public EncodedRerunMessage EncodeSetStoreInfoMessage(string recordingId, string applicationId)
        {
            var nowNs = (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000;
            var encodedStoreInfo = RerunProtobufEncoding.EncodeSetStoreInfo(recordingId, applicationId, nowNs, 1);
            var includeRrd = (_payloadTargets & RerunPayloadTargets.Rrd) != 0;
            var includeGrpc = (_payloadTargets & RerunPayloadTargets.Grpc) != 0;
            var rrdPayload = includeRrd ? encodedStoreInfo : Array.Empty<byte>();
            var grpcPayload = includeGrpc
                ? RerunProtobufEncoding.WrapSetStoreInfoAsLogMsg(encodedStoreInfo)
                : Array.Empty<byte>();

            return new EncodedRerunMessage(
                MsgKindSetStoreInfo, rrdPayload, grpcPayload,
                isStoreInfo: true, isStatic: false);
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        public EncodedRerunMessage EncodeTextLogMessage(
            string recordingId, string applicationId,
            string entityPath, string text, string level,
            IReadOnlyList<RerunTimelineEntry> timelines)
        {
            var rowId = RerunTuidGenerator.Next();
            var chunkId = RerunTuidGenerator.Next();

            var row = RerunArrowIpcEncoder.BuildTextLogRow(
                entityPath, text, level, rowId, chunkId, timelines);
            return EncodeRow(
                recordingId, applicationId, entityPath, chunkId, row, timelines);
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        public EncodedRerunMessage EncodeScalarMessage(
            string recordingId, string applicationId,
            string entityPath, double value,
            IReadOnlyList<RerunTimelineEntry> timelines)
        {
            var rowId = RerunTuidGenerator.Next();
            var chunkId = RerunTuidGenerator.Next();

            var row = RerunArrowIpcEncoder.BuildScalarRow(
                entityPath, value, rowId, chunkId, timelines);
            return EncodeRow(
                recordingId, applicationId, entityPath, chunkId, row, timelines);
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        public EncodedRerunMessage EncodeTransform3DMessage(
            string recordingId, string applicationId,
            string entityPath,
            float tx, float ty, float tz,
            float qx, float qy, float qz, float qw,
            IReadOnlyList<RerunTimelineEntry> timelines)
            => EncodeTransform3DMessage(recordingId, applicationId, entityPath, tx, ty, tz,
                qx, qy, qz, qw, timelines, null);

        internal EncodedRerunMessage EncodeTransform3DMessage(
            string recordingId, string applicationId, string entityPath,
            float tx, float ty, float tz,
            float qx, float qy, float qz, float qw,
            IReadOnlyList<RerunTimelineEntry> timelines, string parentFrame)
        {
            var rowId = RerunTuidGenerator.Next();
            var chunkId = RerunTuidGenerator.Next();

            var row = RerunArrowIpcEncoder.BuildTransform3DRow(
                entityPath, tx, ty, tz, qx, qy, qz, qw,
                rowId, chunkId, timelines, parentFrame);
            return EncodeRow(
                recordingId, applicationId, entityPath, chunkId, row, timelines);
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        public EncodedRerunMessage EncodeViewCoordinatesMessage(
            string recordingId, string applicationId,
            string entityPath, byte x, byte y, byte z)
        {
            var rowId = RerunTuidGenerator.Next();
            var chunkId = RerunTuidGenerator.Next();

            var row = RerunArrowIpcEncoder.BuildViewCoordinatesRow(
                entityPath, x, y, z, rowId, chunkId);
            return EncodeRow(
                recordingId, applicationId, entityPath, chunkId, row, Array.Empty<RerunTimelineEntry>());
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        public EncodedRerunMessage EncodePinholeMessage(
            string recordingId, string applicationId,
            string entityPath, RerunPinhole pinhole)
            => EncodePinholeMessage(recordingId, applicationId, entityPath, pinhole, Array.Empty<RerunTimelineEntry>());

        internal EncodedRerunMessage EncodePinholeMessage(
            string recordingId, string applicationId,
            string entityPath, RerunPinhole pinhole, IReadOnlyList<RerunTimelineEntry> timelines)
        {
            var rowId = RerunTuidGenerator.Next();
            var chunkId = RerunTuidGenerator.Next();

            var row = RerunArrowIpcEncoder.BuildPinholeRow(
                entityPath, pinhole, rowId, chunkId, timelines);
            return EncodeRow(
                recordingId, applicationId, entityPath, chunkId, row, timelines);
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        public EncodedRerunMessage EncodeEncodedImageMessage(
            string recordingId, string applicationId,
            string entityPath, byte[] encodedBytes, string mediaType,
            IReadOnlyList<RerunTimelineEntry> timelines)
        {
            var rowId = RerunTuidGenerator.Next();
            var chunkId = RerunTuidGenerator.Next();

            var row = RerunArrowIpcEncoder.BuildEncodedImageRow(
                entityPath, encodedBytes, mediaType, rowId, chunkId, timelines);
            return EncodeRow(
                recordingId, applicationId, entityPath, chunkId, row, timelines);
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        public EncodedRerunMessage EncodeBoxes3DMessage(
            string recordingId, string applicationId,
            string entityPath, IReadOnlyList<RerunBox3D> boxes,
            IReadOnlyList<RerunTimelineEntry> timelines)
        {
            var rowId = RerunTuidGenerator.Next();
            var chunkId = RerunTuidGenerator.Next();

            var row = RerunArrowIpcEncoder.BuildBoxes3DRow(
                entityPath, boxes, rowId, chunkId, timelines);
            return EncodeRow(
                recordingId, applicationId, entityPath, chunkId, row, timelines);
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        public EncodedRerunMessage EncodeLineStrips3DMessage(
            string recordingId, string applicationId,
            string entityPath, IReadOnlyList<RerunLineStrip3D> strips,
            IReadOnlyList<RerunTimelineEntry> timelines)
        {
            var rowId = RerunTuidGenerator.Next();
            var chunkId = RerunTuidGenerator.Next();

            var row = RerunArrowIpcEncoder.BuildLineStrips3DRow(
                entityPath, strips, rowId, chunkId, timelines);
            return EncodeRow(
                recordingId, applicationId, entityPath, chunkId, row, timelines);
        }
        /// <summary>
        /// Encodes the requested Rerun data into the managed transport representation.
        /// </summary>
        public EncodedRerunMessage EncodePoints3DMessage(
            string recordingId, string applicationId,
            string entityPath, IReadOnlyList<RerunPoint3D> points,
            IReadOnlyList<RerunTimelineEntry> timelines)
        {
            var rowId = RerunTuidGenerator.Next();
            var chunkId = RerunTuidGenerator.Next();

            var row = RerunArrowIpcEncoder.BuildPoints3DRow(
                entityPath, points, rowId, chunkId, timelines);
            return EncodeRow(
                recordingId, applicationId, entityPath, chunkId, row, timelines);
        }

        internal EncodedRerunMessage EncodeClearMessage(
            string recordingId, string applicationId,
            string entityPath, bool recursive, IReadOnlyList<RerunTimelineEntry> timelines)
        {
            var chunkId = RerunTuidGenerator.Next();
            var row = RerunArrowIpcEncoder.BuildClearRow(
                entityPath, recursive, RerunTuidGenerator.Next(), chunkId, timelines);
            return EncodeRow(
                recordingId, applicationId, entityPath, chunkId, row, timelines);
        }

        /// <summary>A row without timelines is static: it belongs to no time and hides rows that have one.</summary>
        private EncodedRerunMessage EncodeRow(
            string recordingId, string applicationId, string entityPath, RerunTuid chunkId,
            RecordBatch columns, IReadOnlyList<RerunTimelineEntry> timelines)
        {
            var row = new RerunRow(recordingId, applicationId, entityPath, chunkId, columns, timelines);
            if (!_keepSmallRows || timelines.Count == 0 || row.Bytes > RerunRow.MaximumBytes)
                return EncodeChunk(new[] { row }, chunkId, columns, _payloadTargets);

            var live = (_payloadTargets & RerunPayloadTargets.Grpc) != 0
                ? EncodeChunk(new[] { row }, chunkId, columns, RerunPayloadTargets.Grpc).GrpcLogMsgBytes
                : Array.Empty<byte>();
            return new EncodedRerunMessage(MsgKindArrowMsg, Array.Empty<byte>(), live,
                isStoreInfo: false, isStatic: false, row: row);
        }

        /// <summary>Encodes rows with the same entity, columns and timelines as one chunk of a file.</summary>
        internal EncodedRerunMessage EncodeRows(IReadOnlyList<RerunRow> rows)
        {
            if (rows.Count == 1)
                return EncodeChunk(rows, rows[0].ChunkId, rows[0].Columns, RerunPayloadTargets.Rrd);

            // The Viewer skips a chunk whose ID it already has. The live output sent the rows with their own IDs.
            var chunkId = RerunTuidGenerator.Next();
            using var columns = RerunArrowIpcEncoder.Merge(rows, chunkId);
            return EncodeChunk(rows, chunkId, columns, RerunPayloadTargets.Rrd);
        }

        private EncodedRerunMessage EncodeChunk(
            IReadOnlyList<RerunRow> rows, RerunTuid chunkId, RecordBatch columns, RerunPayloadTargets targets)
        {
            var first = rows[0];
            var isStatic = first.Timelines.Count == 0;
            var arrowIpc = RerunArrowIpcEncoder.Serialize(columns);
            var manifestInfo = (targets & RerunPayloadTargets.Rrd) == 0 ? null : RrdManifestChunkInfo.FromSchema(
                first.RecordingId, first.ApplicationId, first.EntityPath, chunkId, isStatic,
                rowCount: (ulong)rows.Count, uncompressedSize: (ulong)arrowIpc.Length, columns.Schema,
                rows.SelectMany(row => row.Timelines));
            return EncodeArrowMessage(
                first.RecordingId, first.ApplicationId, chunkId, arrowIpc, isStatic, manifestInfo, targets);
        }

        private EncodedRerunMessage EncodeArrowMessage(
            string recordingId, string applicationId,
            RerunTuid chunkId, byte[] arrowIpc, bool isStatic,
            RrdManifestChunkInfo manifestInfo, RerunPayloadTargets targets)
        {
            var includeRrd = (targets & RerunPayloadTargets.Rrd) != 0;
            var includeGrpc = (targets & RerunPayloadTargets.Grpc) != 0;

            byte[] rrdPayload;
            RrdManifestChunkInfo effectiveManifest;
            if (includeRrd)
            {
                var rrdArrowPayload = RerunArrowPayloadCompression.EncodeForRecording(
                    arrowIpc, _recordingCompression, out var rrdCompression);

                rrdPayload = RerunProtobufEncoding.EncodeArrowMsg(
                    recordingId, applicationId,
                    chunkId.TimeNs, chunkId.Inc,
                    compression: (int)rrdCompression, (ulong)arrowIpc.Length, rrdArrowPayload,
                    isStatic: isStatic);
                effectiveManifest = manifestInfo;
            }
            else
            {
                rrdPayload = Array.Empty<byte>();
                effectiveManifest = null;
            }

            byte[] grpcPayload;
            if (includeGrpc)
            {
                var grpcArrowPayload = RerunProtobufEncoding.EncodeArrowMsg(
                    recordingId, applicationId,
                    chunkId.TimeNs, chunkId.Inc,
                    compression: (int)RerunCommon.Compression.None, (ulong)arrowIpc.Length, arrowIpc,
                    isStatic: isStatic);

                grpcPayload = RerunProtobufEncoding.WrapArrowMsgAsLogMsg(grpcArrowPayload);
            }
            else
            {
                grpcPayload = Array.Empty<byte>();
            }

            return new EncodedRerunMessage(MsgKindArrowMsg, rrdPayload, grpcPayload,
                isStoreInfo: false, isStatic: isStatic, manifestChunkInfo: effectiveManifest);
        }
    }
}
