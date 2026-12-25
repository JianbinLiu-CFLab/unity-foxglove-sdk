// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Encoding
// Purpose: Defines managed Rerun encoding primitives used by RRD files and live transport.

#nullable disable

using System;
using System.Collections.Generic;
using Unity.RerunSDK.Core;
using static Unity.RerunSDK.IO.Rrd.RrdConstants;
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
            RerunPayloadTargets payloadTargets)
        {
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

            var arrowIpc = RerunArrowIpcEncoder.EncodeTextLogArrowIpc(
                entityPath, text, level, rowId, chunkId, timelines, out var schema);
            var manifestInfo = CreateManifestInfo(
                recordingId, applicationId, entityPath, chunkId, isStatic: false,
                arrowIpc, schema, timelines);

            return EncodeArrowMessage(recordingId, applicationId, chunkId, arrowIpc,
                isStatic: false, manifestInfo: manifestInfo);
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

            var arrowIpc = RerunArrowIpcEncoder.EncodeScalarArrowIpc(
                entityPath, value, rowId, chunkId, timelines, out var schema);
            var manifestInfo = CreateManifestInfo(
                recordingId, applicationId, entityPath, chunkId, isStatic: false,
                arrowIpc, schema, timelines);

            return EncodeArrowMessage(recordingId, applicationId, chunkId, arrowIpc,
                isStatic: false, manifestInfo: manifestInfo);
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

            var arrowIpc = RerunArrowIpcEncoder.EncodeTransform3DArrowIpc(
                entityPath, tx, ty, tz, qx, qy, qz, qw,
                rowId, chunkId, timelines, out var schema, parentFrame);
            var manifestInfo = CreateManifestInfo(
                recordingId, applicationId, entityPath, chunkId, isStatic: false,
                arrowIpc, schema, timelines);

            return EncodeArrowMessage(recordingId, applicationId, chunkId, arrowIpc,
                isStatic: false, manifestInfo: manifestInfo);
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

            var arrowIpc = RerunArrowIpcEncoder.EncodeViewCoordinatesArrowIpc(
                entityPath, x, y, z, rowId, chunkId, out var schema);
            var manifestInfo = CreateManifestInfo(
                recordingId, applicationId, entityPath, chunkId, isStatic: true,
                arrowIpc, schema, Array.Empty<RerunTimelineEntry>());

            return EncodeArrowMessage(recordingId, applicationId, chunkId, arrowIpc,
                isStatic: true, manifestInfo: manifestInfo);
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
            var isStatic = timelines.Count == 0;
            var rowId = RerunTuidGenerator.Next();
            var chunkId = RerunTuidGenerator.Next();

            var arrowIpc = RerunArrowIpcEncoder.EncodePinholeArrowIpc(
                entityPath, pinhole, rowId, chunkId, out var schema, timelines);
            var manifestInfo = CreateManifestInfo(
                recordingId, applicationId, entityPath, chunkId, isStatic,
                arrowIpc, schema, timelines);

            return EncodeArrowMessage(recordingId, applicationId, chunkId, arrowIpc,
                isStatic, manifestInfo: manifestInfo);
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

            var arrowIpc = RerunArrowIpcEncoder.EncodeEncodedImageArrowIpc(
                entityPath, encodedBytes, mediaType, rowId, chunkId, timelines, out var schema);
            var manifestInfo = CreateManifestInfo(
                recordingId, applicationId, entityPath, chunkId, isStatic: false,
                arrowIpc, schema, timelines);

            return EncodeArrowMessage(recordingId, applicationId, chunkId, arrowIpc,
                isStatic: false, manifestInfo: manifestInfo);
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

            var arrowIpc = RerunArrowIpcEncoder.EncodeBoxes3DArrowIpc(
                entityPath, boxes, rowId, chunkId, timelines, out var schema);
            var manifestInfo = CreateManifestInfo(
                recordingId, applicationId, entityPath, chunkId, isStatic: false,
                arrowIpc, schema, timelines);

            return EncodeArrowMessage(recordingId, applicationId, chunkId, arrowIpc,
                isStatic: false, manifestInfo: manifestInfo);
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

            var arrowIpc = RerunArrowIpcEncoder.EncodeLineStrips3DArrowIpc(
                entityPath, strips, rowId, chunkId, timelines, out var schema);
            var manifestInfo = CreateManifestInfo(
                recordingId, applicationId, entityPath, chunkId, isStatic: false,
                arrowIpc, schema, timelines);

            return EncodeArrowMessage(recordingId, applicationId, chunkId, arrowIpc,
                isStatic: false, manifestInfo: manifestInfo);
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

            var arrowIpc = RerunArrowIpcEncoder.EncodePoints3DArrowIpc(
                entityPath, points, rowId, chunkId, timelines, out var schema);
            var manifestInfo = CreateManifestInfo(
                recordingId, applicationId, entityPath, chunkId, isStatic: false,
                arrowIpc, schema, timelines);

            return EncodeArrowMessage(recordingId, applicationId, chunkId, arrowIpc,
                isStatic: false, manifestInfo: manifestInfo);
        }

        private EncodedRerunMessage EncodeArrowMessage(
            string recordingId, string applicationId,
            RerunTuid chunkId, byte[] arrowIpc, bool isStatic,
            RrdManifestChunkInfo manifestInfo)
        {
            var includeRrd = (_payloadTargets & RerunPayloadTargets.Rrd) != 0;
            var includeGrpc = (_payloadTargets & RerunPayloadTargets.Grpc) != 0;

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

        private RrdManifestChunkInfo CreateManifestInfo(
            string recordingId, string applicationId,
            string entityPath, RerunTuid chunkId, bool isStatic,
            byte[] arrowIpc, Apache.Arrow.Schema schema,
            IReadOnlyList<RerunTimelineEntry> timelines)
        {
            if ((_payloadTargets & RerunPayloadTargets.Rrd) == 0)
                return null;

            return RrdManifestChunkInfo.FromSchema(
                recordingId,
                applicationId,
                entityPath,
                chunkId,
                isStatic,
                rowCount: 1,
                uncompressedSize: (ulong)arrowIpc.Length,
                schema,
                timelines);
        }
    }
}
