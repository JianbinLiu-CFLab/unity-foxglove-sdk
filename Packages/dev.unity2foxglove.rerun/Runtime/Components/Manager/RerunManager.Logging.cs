// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Manager
// Purpose: Exposes public Rerun logging helpers and local Unity conversion helpers.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using UnityEngine;

namespace Unity.RerunSDK.Unity
{
    public partial class RerunManager
    {
        // -- Logging API --
        // Methods with isStatic can write data that belongs to no time, such as a map or a fixed sensor pose. The
        // Viewer shows it at every time and ignores rows with a time for the same component of that entity.

        private int _clears;

        private RerunTimelineSnapshot TimelinesFor(bool isStatic)
            => isStatic ? new RerunTimelineSnapshot() : CaptureTimelines();

        /// <summary>
        /// Logs the requested data under a Rerun entity path.
        /// </summary>
        public void LogText(string entityPath, string text, string level = "INFO")
        {
            var session = RunningSession;
            if (session == null) return;
            session.WriteTextLog(entityPath, text, level, CaptureTimelines());
        }
        /// <summary>
        /// Logs the requested data under a Rerun entity path.
        /// </summary>
        public void LogScalar(string entityPath, double value)
        {
            var session = RunningSession;
            if (session == null) return;
            session.WriteScalar(entityPath, value, CaptureTimelines());
        }
        /// <summary>
        /// Empties the entity from now on and, if recursive, everything below it. Earlier times keep their data.
        /// Static rows are not affected.
        /// </summary>
        public void LogClear(string entityPath, bool recursive = false)
            => LogClear(entityPath, recursive, RerunOutputs.All);

        /// <summary>Returns the outputs that took the row.</summary>
        internal RerunOutputs LogClear(string entityPath, bool recursive, RerunOutputs to)
        {
            var session = RunningSession;
            if (session == null) return RerunOutputs.None;
            var timelines = CaptureTimelines();
            var takenBy = session.WriteClear(entityPath, recursive, timelines, to);
            Poses.Remove(session, entityPath, recursive, takenBy, timelines);
            Interlocked.Increment(ref _clears);
            return takenBy;
        }
        /// <summary>
        /// Logs the requested data under a Rerun entity path.
        /// </summary>
        public void LogTransform(string entityPath, Transform transform, bool isStatic = false)
        {
            if (transform == null) return;
            LogTransform(entityPath, transform.position, transform.rotation, isStatic);
        }
        /// <summary>
        /// Writes a pose. Rerun combines it with the poses of the entities above.
        /// </summary>
        public void LogTransform(string entityPath, Vector3 position, Quaternion rotation, bool isStatic = false)
            => LogPose(entityPath, new Pose(position, rotation), RerunOutputs.All, isStatic);

        internal void LogPose(string entityPath, Pose pose, RerunOutputs to, bool isStatic = false)
        {
            var session = RunningSession;
            if (session == null) return;
            var timelines = TimelinesFor(isStatic);
            var position = RerunCoordinateConverter.ToRerunPosition(pose.position);
            var rotation = RerunCoordinateConverter.ToRerunRotation(pose.rotation);
            var takenBy = session.WritePose(entityPath, position.x, position.y, position.z,
                rotation.x, rotation.y, rotation.z, rotation.w, timelines, out var commitOrder, to: to);
            Poses.Add(session, entityPath, pose, takenBy, timelines, isStatic, isStatic ? commitOrder : timelines.CaptureOrder);
        }
        /// <summary>
        /// Logs the requested data under a Rerun entity path.
        /// </summary>
        public void LogEncodedImage(string entityPath, byte[] encodedBytes, string mediaType)
        {
            var session = RunningSession;
            if (session == null) return;
            if (encodedBytes == null || encodedBytes.Length == 0) return;
            session.WriteEncodedImage(entityPath, encodedBytes, mediaType, CaptureTimelines());
        }
        /// <summary>
        /// Logs the requested data under a Rerun entity path.
        /// </summary>
        public void LogPinhole(string entityPath, RerunPinhole pinhole, bool isStatic = false)
        {
            var session = RunningSession;
            if (session == null) return;
            var timelines = TimelinesFor(isStatic);
            var takenBy = session.WritePinhole(entityPath, pinhole, timelines, RerunOutputs.All);
            Poses.RecordPinhole(session, entityPath, takenBy, timelines, isStatic);
        }
        /// <summary>
        /// Logs the requested data under a Rerun entity path.
        /// </summary>
        public void LogBox3D(string entityPath, Transform target, Color color, bool isStatic = false)
        {
            if (target == null) return;
            var halfSize = new Vector3(
                Mathf.Abs(target.lossyScale.x) * 0.5f,
                Mathf.Abs(target.lossyScale.y) * 0.5f,
                Mathf.Abs(target.lossyScale.z) * 0.5f);
            LogBox3D(entityPath, target.position, halfSize, target.rotation, color, isStatic);
        }
        /// <summary>
        /// Logs the requested data under a Rerun entity path.
        /// </summary>
        public void LogBox3D(
            string entityPath, Vector3 center, Vector3 halfSize, Quaternion rotation, Color color, bool isStatic = false)
        {
            LogBoxes3D(
                entityPath,
                new[] { center },
                new[] { halfSize },
                new[] { rotation },
                new[] { color },
                isStatic);
        }
        /// <summary>
        /// Logs the requested data under a Rerun entity path. An empty list empties the entity.
        /// </summary>
        public void LogBoxes3D(
            string entityPath,
            IReadOnlyList<Vector3> centers,
            IReadOnlyList<Vector3> halfSizes,
            IReadOnlyList<Quaternion> rotations = null,
            IReadOnlyList<Color> colors = null,
            bool isStatic = false)
        {
            var session = RunningSession;
            if (session == null) return;
            if (centers == null || halfSizes == null) return;

            var count = Math.Min(centers.Count, halfSizes.Count);

            if (rotations != null && rotations.Count != count && !_warnedBoxes3DRotationLengthMismatch)
            {
                Debug.LogWarning($"[Rerun] LogBoxes3D('{entityPath}') rotations count {rotations.Count} does not match box count {count}; missing rotations use identity.");
                _warnedBoxes3DRotationLengthMismatch = true;
            }

            if (colors != null && colors.Count != count && !_warnedBoxes3DColorLengthMismatch)
            {
                Debug.LogWarning($"[Rerun] LogBoxes3D('{entityPath}') colors count {colors.Count} does not match box count {count}; missing colors use green.");
                _warnedBoxes3DColorLengthMismatch = true;
            }

            var boxes = new List<RerunBox3D>(count);
            for (var i = 0; i < count; i++)
            {
                var center = RerunCoordinateConverter.ToRerunPosition(centers[i]);
                var halfSize = AbsVector(halfSizes[i]);
                var rotation = rotations != null && i < rotations.Count
                    ? RerunCoordinateConverter.ToRerunRotation(rotations[i])
                    : Quaternion.identity;
                var color = colors != null && i < colors.Count ? colors[i] : Color.green;

                boxes.Add(new RerunBox3D(
                    ToRerunVec3(center),
                    ToRerunVec3(halfSize),
                    new RerunQuat(rotation.x, rotation.y, rotation.z, rotation.w),
                    ToRgba32(color)));
            }

            session.WriteBoxes3D(entityPath, boxes, TimelinesFor(isStatic));
        }
        /// <summary>
        /// Logs the requested data under a Rerun entity path.
        /// </summary>
        public void LogLineStrip3D(string entityPath, IReadOnlyList<Vector3> points, Color color, bool isStatic = false)
        {
            LogLineStrips3D(entityPath, points, color, isStatic);
        }
        /// <summary>
        /// Logs the requested data under a Rerun entity path.
        /// </summary>
        public void LogLineStrips3D(string entityPath, IReadOnlyList<Vector3> points, Color color, bool isStatic = false)
            => LogLineStrips3D(entityPath, points, color, isStatic, RerunOutputs.All);

        internal void LogLineStrips3D(
            string entityPath, IReadOnlyList<Vector3> points, Color color, bool isStatic, RerunOutputs to)
        {
            var session = RunningSession;
            if (session == null) return;
            if (points == null || points.Count < 2) return;

            var convertedPoints = new List<RerunVec3>(points.Count);
            for (var i = 0; i < points.Count; i++)
                convertedPoints.Add(ToRerunVec3(RerunCoordinateConverter.ToRerunPosition(points[i])));

            var strip = new RerunLineStrip3D(convertedPoints, ToRgba32(color));
            session.WriteLineStrips3D(entityPath, new[] { strip }, TimelinesFor(isStatic), to);
        }
        /// <summary>
        /// Logs the requested data under a Rerun entity path. An empty list empties the entity.
        /// </summary>
        public void LogPoints3D(
            string entityPath, IReadOnlyList<Vector3> positions, Color color, float radius = 0.03f, bool isStatic = false)
        {
            var session = RunningSession;
            if (session == null) return;
            if (positions == null) return;
            session.WritePoints3D(
                entityPath, new UnityPoints(positions, null, null, color, radius), TimelinesFor(isStatic));
        }
        /// <summary>
        /// Logs the requested data under a Rerun entity path. An empty list empties the entity.
        /// </summary>
        public void LogPoints3D(
            string entityPath,
            IReadOnlyList<Vector3> positions,
            IReadOnlyList<Color> colors = null,
            IReadOnlyList<float> radii = null,
            bool isStatic = false)
            => LogPoints3D(entityPath, positions, colors, radii, isStatic, RerunOutputs.All);

        /// <summary>Returns the outputs that took the row.</summary>
        internal RerunOutputs LogPoints3D(string entityPath, IReadOnlyList<Vector3> positions, IReadOnlyList<Color> colors,
            IReadOnlyList<float> radii, bool isStatic, RerunOutputs to)
        {
            var session = RunningSession;
            if (session == null || positions == null) return RerunOutputs.None;
            if (colors != null && colors.Count != positions.Count && !_warnedPoints3DColorLengthMismatch)
            {
                Debug.LogWarning($"[Rerun] LogPoints3D('{entityPath}') colors count {colors.Count} does not match point count {positions.Count}; missing colors use cyan.");
                _warnedPoints3DColorLengthMismatch = true;
            }

            if (radii != null && radii.Count != positions.Count && !_warnedPoints3DRadiusLengthMismatch)
            {
                Debug.LogWarning($"[Rerun] LogPoints3D('{entityPath}') radii count {radii.Count} does not match point count {positions.Count}; missing radii use 0.03.");
                _warnedPoints3DRadiusLengthMismatch = true;
            }

            return session.WritePoints3D(
                entityPath, new UnityPoints(positions, colors, radii, Color.cyan, 0.03f), TimelinesFor(isStatic), to);
        }

        /// <summary>
        /// Converts Unity points one by one, so that a full output queue costs no conversion.
        /// </summary>
        private sealed class UnityPoints : IReadOnlyList<RerunPoint3DValue>
        {
            private readonly IReadOnlyList<Vector3> _positions;
            private readonly IReadOnlyList<Color> _colors;
            private readonly IReadOnlyList<float> _radii;
            private readonly Color _defaultColor;
            private readonly float _defaultRadius;

            internal UnityPoints(IReadOnlyList<Vector3> positions, IReadOnlyList<Color> colors,
                IReadOnlyList<float> radii, Color defaultColor, float defaultRadius)
            {
                _positions = positions;
                _colors = colors;
                _radii = radii;
                _defaultColor = defaultColor;
                _defaultRadius = defaultRadius;
            }

            public int Count => _positions.Count;

            public RerunPoint3DValue this[int index]
            {
                get
                {
                    var position = RerunCoordinateConverter.ToRerunPosition(_positions[index]);
                    var color = _colors != null && index < _colors.Count ? _colors[index] : _defaultColor;
                    var radius = _radii != null && index < _radii.Count ? _radii[index] : _defaultRadius;
                    return new RerunPoint3DValue(
                        position.x, position.y, position.z, ToRgba32(color), Mathf.Max(0f, radius));
                }
            }

            public IEnumerator<RerunPoint3DValue> GetEnumerator()
            {
                for (var i = 0; i < Count; i++)
                    yield return this[i];
            }

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        private static Vector3 AbsVector(Vector3 value)
        {
            return new Vector3(Mathf.Abs(value.x), Mathf.Abs(value.y), Mathf.Abs(value.z));
        }

        private static RerunVec3 ToRerunVec3(Vector3 value)
        {
            return new RerunVec3(value.x, value.y, value.z);
        }

        private static uint ToRgba32(Color color)
        {
            var r = (uint)Mathf.RoundToInt(Mathf.Clamp01(color.r) * 255f);
            var g = (uint)Mathf.RoundToInt(Mathf.Clamp01(color.g) * 255f);
            var b = (uint)Mathf.RoundToInt(Mathf.Clamp01(color.b) * 255f);
            var a = (uint)Mathf.RoundToInt(Mathf.Clamp01(color.a) * 255f);
            return (r << 24) | (g << 16) | (b << 8) | a;
        }
    }
}
