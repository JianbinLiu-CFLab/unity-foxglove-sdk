// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Schemas/Proto/Video
// Purpose: External FFmpeg H.265/HEVC encoder process wrapper with bounded queues.

using Unity.FoxgloveSDK.Components;

namespace Foxglove.Schemas.Video
{
    /// <summary>
    /// Encodes RGB24 frames through an external FFmpeg process and exposes completed
    /// HEVC Annex B access units through a thread-safe bounded output queue.
    /// </summary>
    public sealed class FfmpegH265EncoderSidecar : IFfmpegVideoEncoderSidecar, ITimestampedCameraVideoEncoderSidecar, ICameraVideoFrameSourceSidecar
    {
        internal readonly FfmpegVideoEncoderSidecarCore Core = new FfmpegVideoEncoderSidecarCore(
            codecLabel: "H.265",
            codecToken: "H265",
            defaultOptionsFactory: () => new FfmpegH265EncoderOptions(),
            packetizerFactory: () => new H265AnnexBAccessUnitPacketizer(),
            isDecodableAccessUnit: H265AnnexBAccessUnitPacketizer.LooksLikeDecodableH265AccessUnit);

        public bool IsRunning => Core.IsRunning;
        public long FramesSubmitted => Core.FramesSubmitted;
        public long AccessUnitsProduced => Core.AccessUnitsProduced;
        public long AccessUnitsDropped => Core.AccessUnitsDropped;
        public long TimestampQueueUnderflows => Core.TimestampQueueUnderflows;
        public int OutputQueueDepth => Core.OutputQueueDepth;
        public int MaxOutputQueue => Core.MaxOutputQueue;
        public int InputQueueDepth => Core.InputQueueDepth;
        public int MaxInputQueue => Core.MaxInputQueue;
        internal int PendingTimestampCountForTests => Core.PendingTimestampCountForTests;
        public string LastStderrLine => Core.LastStderrLine;
        public string LastDiagnosticLine => Core.LastDiagnosticLine;
        public string LastError => Core.LastError;

        /// <summary>Starts FFmpeg if it is not already running.</summary>
        public bool Start(FfmpegH265EncoderOptions options) => Core.Start(options);

        /// <summary>
        /// Submits a raw RGB24 frame without blocking the caller on FFmpeg I/O.
        /// Old input frames are dropped if the queue is already full.
        /// </summary>
        public bool TrySubmitFrame(byte[] rgb24Frame) => Core.TrySubmitFrame(rgb24Frame, 0UL);

        public bool TrySubmitFrame(byte[] rgb24Frame, ulong timestampNs) => Core.TrySubmitFrame(rgb24Frame, timestampNs);

        bool ICameraVideoFrameSourceSidecar.TrySubmitFrame<TFrameBytes>(TFrameBytes frame, ulong timestampNs)
            => Core.TrySubmitFrameSource(frame, timestampNs);

        /// <summary>Dequeues a completed HEVC access unit, if available.</summary>
        public bool TryDequeueAccessUnit(out byte[] accessUnit) => Core.TryDequeueAccessUnit(out accessUnit);

        public bool TryDequeueEncodedAccessUnit(out EncodedVideoAccessUnit accessUnit)
            => Core.TryDequeueEncodedAccessUnit(out accessUnit);

        /// <summary>Stops FFmpeg and clears pending live queues.</summary>
        public void Stop() => Core.Stop();

        public void Dispose() => Core.Dispose();

        internal void AcceptEncodedAccessUnitForTests(byte[] accessUnit)
            => Core.AcceptEncodedAccessUnitForTests(accessUnit);

        internal void EnqueueTimestampForTests(ulong timestampNs)
            => Core.EnqueueTimestampForTests(timestampNs);
    }
}
