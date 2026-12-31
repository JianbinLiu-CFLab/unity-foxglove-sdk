// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core
// Purpose: Checks rows and hands them to the output queue.

#nullable enable

using System;
using System.Collections.Generic;
using Unity.RerunSDK.Encoding;

namespace Unity.RerunSDK.Core
{
    public sealed partial class RerunOutputSession
    {
        public bool WriteScalar(
            string entityPath,
            double value,
            RerunTimelineSnapshot snapshot)
        {
            if (string.IsNullOrWhiteSpace(entityPath) || snapshot == null)
                return Reject("Entity path and timeline snapshot are required.");
            return Enqueue(
                () => _encoder.EncodeScalarMessage(
                    _recordingId,
                    _options.ApplicationId,
                    entityPath,
                    value,
                    snapshot.Clone().ToEntries()),
                512);
        }

        /// <summary>Returns the outputs that took the row.</summary>
        internal RerunOutputs WriteClear(
            string entityPath, bool recursive, RerunTimelineSnapshot snapshot, RerunOutputs to = RerunOutputs.All)
        {
            if (string.IsNullOrWhiteSpace(entityPath) || snapshot == null)
                return Refuse("Entity path and timeline snapshot are required.", to);
            return Enqueue(() => _encoder.EncodeClearMessage(
                _recordingId, _options.ApplicationId, entityPath, recursive, snapshot.Clone().ToEntries()), 512, to);
        }

        public bool WriteTextLog(
            string entityPath,
            string text,
            string level,
            RerunTimelineSnapshot snapshot)
        {
            if (string.IsNullOrWhiteSpace(entityPath) || snapshot == null)
                return Reject("Entity path and timeline snapshot are required.");
            return Enqueue(
                () => _encoder.EncodeTextLogMessage(
                    _recordingId,
                    _options.ApplicationId,
                    entityPath,
                    text ?? string.Empty,
                    level ?? string.Empty,
                    snapshot.Clone().ToEntries()),
                1024);
        }

        public bool WriteTransform3D(
            string entityPath,
            float tx,
            float ty,
            float tz,
            float qx,
            float qy,
            float qz,
            float qw,
            RerunTimelineSnapshot snapshot)
            => WriteTransform3D(entityPath, tx, ty, tz, qx, qy, qz, qw, snapshot, null);

        public bool WriteTransform3D(
            string entityPath,
            float tx, float ty, float tz,
            float qx, float qy, float qz, float qw,
            RerunTimelineSnapshot snapshot, string? parentFrame)
            => WritePose(entityPath, tx, ty, tz, qx, qy, qz, qw, snapshot, parentFrame) != RerunOutputs.None;

        /// <summary>Writes a pose and returns the outputs that took it.</summary>
        internal RerunOutputs WritePose(
            string entityPath,
            float tx, float ty, float tz,
            float qx, float qy, float qz, float qw,
            RerunTimelineSnapshot snapshot, string? parentFrame = null,
            RerunOutputs to = RerunOutputs.All, ReservedRows? room = null)
            => WritePose(entityPath, tx, ty, tz, qx, qy, qz, qw, snapshot, out _, parentFrame, to, room);

        /// <summary>Writes a pose and returns the outputs that took it along with its queue commit order.</summary>
        internal RerunOutputs WritePose(
            string entityPath,
            float tx, float ty, float tz,
            float qx, float qy, float qz, float qw,
            RerunTimelineSnapshot snapshot,
            out long commitOrder,
            string? parentFrame = null,
            RerunOutputs to = RerunOutputs.All, ReservedRows? room = null)
        {
            commitOrder = 0;
            if (string.IsNullOrWhiteSpace(entityPath) || snapshot == null)
                return Refuse("Entity path and timeline snapshot are required.", to);
            if (parentFrame != null && string.IsNullOrWhiteSpace(parentFrame))
                return Refuse("An explicit parent frame cannot be empty.", to);
            return Enqueue(
                () => _encoder.EncodeTransform3DMessage(
                    _recordingId,
                    _options.ApplicationId,
                    entityPath,
                    tx,
                    ty,
                    tz,
                    qx,
                    qy,
                    qz,
                    qw,
                    snapshot.Clone().ToEntries(),
                    parentFrame),
                Math.Max(1024L, (parentFrame?.Length ?? 0) * 3L), to, out commitOrder, room);
        }

        public bool WriteEncodedImage(
            string entityPath,
            byte[] encodedBytes,
            string mediaType,
            RerunTimelineSnapshot snapshot)
        {
            if (string.IsNullOrWhiteSpace(entityPath)
                || encodedBytes == null
                || encodedBytes.Length == 0
                || snapshot == null)
                return Reject("Entity path, image bytes, and timeline snapshot are required.");
            return Enqueue(
                () =>
                {
                    var immutableBytes = (byte[])encodedBytes.Clone();
                    return _encoder.EncodeEncodedImageMessage(
                        _recordingId,
                        _options.ApplicationId,
                        entityPath,
                        immutableBytes,
                        mediaType ?? string.Empty,
                        snapshot.Clone().ToEntries());
                },
                Math.Max(1024L, encodedBytes.LongLength));
        }

        public bool WritePoints3D(
            string entityPath,
            IReadOnlyList<RerunPoint3DValue> points,
            RerunTimelineSnapshot snapshot)
            => WritePoints3D(entityPath, points, snapshot, RerunOutputs.All) != RerunOutputs.None;

        /// <summary>Returns the outputs that took the row.</summary>
        internal RerunOutputs WritePoints3D(string entityPath, IReadOnlyList<RerunPoint3DValue> points,
            RerunTimelineSnapshot snapshot, RerunOutputs to)
        {
            if (string.IsNullOrWhiteSpace(entityPath)
                || points == null
                || snapshot == null)
                return Refuse("Entity path, points, and timeline snapshot are required.", to);
            return Enqueue(
                () =>
                {
                    var encodedPoints = new List<RerunPoint3D>(points.Count);
                    for (var index = 0; index < points.Count; index++)
                    {
                        var point = points[index];
                        encodedPoints.Add(new RerunPoint3D(
                            new RerunVec3(point.X, point.Y, point.Z),
                            point.ColorRgba,
                            point.Radius));
                    }
                    return _encoder.EncodePoints3DMessage(
                        _recordingId,
                        _options.ApplicationId,
                        entityPath,
                        encodedPoints,
                        snapshot.Clone().ToEntries());
                },
                Math.Max(1024L, (long)points.Count * 32L), to);
        }

        /// <summary>
        /// Writes points that are already converted and returns the outputs that took them. The list is only read during
        /// the call.
        /// </summary>
        internal RerunOutputs WritePointBatch(
            string entityPath, IReadOnlyList<RerunPoint3D> points, RerunTimelineSnapshot snapshot,
            RerunOutputs to = RerunOutputs.All)
        {
            if (string.IsNullOrWhiteSpace(entityPath) || points == null || snapshot == null)
                return Refuse("Entity path, points, and timeline snapshot are required.", to);
            return Enqueue(() => _encoder.EncodePoints3DMessage(
                _recordingId, _options.ApplicationId, entityPath, points, snapshot.Clone().ToEntries()),
                Math.Max(1024L, points.Count * 32L), to);
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        public bool WritePinhole(string entityPath, RerunPinhole pinhole, RerunTimelineSnapshot snapshot)
            => WritePinhole(entityPath, pinhole, snapshot, RerunOutputs.All) != RerunOutputs.None;

        /// <summary>Writes pinhole intrinsics and returns the outputs that took the row.</summary>
        internal RerunOutputs WritePinhole(
            string entityPath, RerunPinhole pinhole, RerunTimelineSnapshot snapshot, RerunOutputs to)
        {
            if (string.IsNullOrWhiteSpace(entityPath) || snapshot == null
                || pinhole.Width <= 0 || pinhole.Height <= 0
                || pinhole.Fx <= 0 || !IsFinite(pinhole.Fx)
                || pinhole.Fy <= 0 || !IsFinite(pinhole.Fy)
                || !IsFinite(pinhole.Cx) || !IsFinite(pinhole.Cy)
                || !IsFinite(pinhole.LineWidth) || !IsFinite(pinhole.ImagePlaneDistance))
                return Refuse("A path, timeline and valid camera intrinsics are required.", to);
            return Enqueue(() => _encoder.EncodePinholeMessage(
                _recordingId, _options.ApplicationId, entityPath, pinhole, snapshot.Clone().ToEntries()), 1024, to);
        }

        public bool WriteBoxes3D(
            string entityPath, IReadOnlyList<RerunBox3D> boxes, RerunTimelineSnapshot snapshot)
        {
            if (string.IsNullOrWhiteSpace(entityPath) || boxes == null || snapshot == null)
                return Reject("A path, boxes and timeline are required.");
            return Enqueue(() => _encoder.EncodeBoxes3DMessage(
                _recordingId, _options.ApplicationId, entityPath, boxes, snapshot.Clone().ToEntries()),
                Math.Max(1024L, boxes.Count * 48L));
        }

        public bool WriteLineStrips3D(
            string entityPath, IReadOnlyList<RerunLineStrip3D> strips, RerunTimelineSnapshot snapshot)
            => WriteLineStrips3D(entityPath, strips, snapshot, RerunOutputs.All) != RerunOutputs.None;

        /// <summary>Returns the outputs that took the row.</summary>
        internal RerunOutputs WriteLineStrips3D(string entityPath, IReadOnlyList<RerunLineStrip3D> strips,
            RerunTimelineSnapshot snapshot, RerunOutputs to)
        {
            if (string.IsNullOrWhiteSpace(entityPath) || strips == null || snapshot == null)
                return Refuse("A path, line strips and timeline are required.", to);
            var estimate = strips.Count * 32L;
            if (!CanEnqueue(Math.Max(1024L, estimate), out _, out _, to))
                return RerunOutputs.None;
            for (var i = 0; i < strips.Count; i++)
            {
                var count = strips[i].Points?.Count ?? 0;
                if (count < 2)
                    return Refuse("Each line strip needs at least two vertices.", to);
                estimate += (count - 2L) * 12L;
                if ((!HasFile || estimate > _options.MaximumQueueBytes)
                    && (!HasLive || estimate > _options.MaximumLiveMessageBytes))
                    return Refuse("Line strips exceed the output queue capacity.", to);
            }
            return Enqueue(() => _encoder.EncodeLineStrips3DMessage(
                _recordingId, _options.ApplicationId, entityPath, strips, snapshot.Clone().ToEntries()),
                Math.Max(1024L, estimate), to);
        }
    }
}
