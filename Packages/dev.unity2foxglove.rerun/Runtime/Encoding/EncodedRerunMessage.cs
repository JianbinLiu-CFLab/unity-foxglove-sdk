// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Encoding
// Purpose: Defines managed Rerun encoding primitives used by RRD files and live transport.

#nullable enable

using System;

namespace Unity.RerunSDK.Encoding
{
    /// <summary>
    /// Selects which wire representations ManagedRerunEncoder allocates so LiveOnly and FileOnly do not retain unused payloads.
    /// </summary>
    [Flags]
    internal enum RerunPayloadTargets
    {
        Rrd = 1,
        Grpc = 2,
        Both = Rrd | Grpc
    }

    /// Transport envelope for a single Rerun message.
    /// Carries the RRD inner payload (for .rrd file writing)
    /// and/or the Grpc outer LogMsg oneof (for live transport).
    internal readonly struct EncodedRerunMessage
    {
        /// RRD message kind: SetStoreInfo=1, ArrowMsg=2.
        public ulong RrdKind { get; }

        /// Protobuf-encoded inner message payload for RRD stream writing.
        public byte[] RrdPayload { get; }

        /// Protobuf-encoded outer LogMsg oneof payload for Grpc WriteMessagesRequest.
        public byte[] GrpcLogMsgBytes { get; }

        /// Whether this message is a SetStoreInfo (needed for reconnect cache).
        public bool IsStoreInfo { get; }

        /// Whether this message contains static data (for ArrowMsg.is_static).
        public bool IsStatic { get; }

        /// Manifest metadata for ArrowMsg chunks, filled by the encoder side.
        public RrdManifestChunkInfo? ManifestChunkInfo { get; }

        /// A small row that the file thread encodes later. RrdPayload is empty then.
        public RerunRow? Row { get; }

        /// <summary>
        /// Total retained byte count across both payload buffers.
        /// </summary>
        public long EstimatedRetainedBytes =>
            (RrdPayload?.LongLength ?? 0L) + (GrpcLogMsgBytes?.LongLength ?? 0L);

        public EncodedRerunMessage(
            ulong rrdKind,
            byte[] rrdPayload,
            byte[] grpcLogMsgBytes,
            bool isStoreInfo,
            bool isStatic,
            RrdManifestChunkInfo? manifestChunkInfo = null,
            RerunRow? row = null)
        {
            RrdKind = rrdKind;
            RrdPayload = rrdPayload;
            GrpcLogMsgBytes = grpcLogMsgBytes;
            IsStoreInfo = isStoreInfo;
            IsStatic = isStatic;
            ManifestChunkInfo = manifestChunkInfo;
            Row = row;
        }

        /// <summary>
        /// Returns a projection that drops RRD payload and manifest metadata before live queue retention.
        /// </summary>
        public EncodedRerunMessage WithoutRrdPayload()
        {
            return new EncodedRerunMessage(
                RrdKind,
                Array.Empty<byte>(),
                GrpcLogMsgBytes ?? Array.Empty<byte>(),
                IsStoreInfo,
                IsStatic,
                manifestChunkInfo: null);
        }
    }
}
