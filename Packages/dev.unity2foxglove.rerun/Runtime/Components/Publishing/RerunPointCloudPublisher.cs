// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Publishing
// Purpose: Provides a Unity Inspector publisher component for Rerun visualization data.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Unity.RerunSDK.Unity;
using UnityEngine;

namespace Unity.RerunSDK.Unity.Publishers
{
    /// <summary>
    /// Publishes the positions of objects, or points from a script, as one point cloud. Limits, conversion and
    /// encoding run in the background.
    /// </summary>
    [AddComponentMenu("Rerun/Publishers/Rerun Point Cloud Publisher")]
    public class RerunPointCloudPublisher : RerunPublisherBase
    {
        /// <summary>Default entity path used for transform-derived point clouds.</summary>
        private const string DefaultPointCloudEntityPath = "world/point_cloud";

        internal override string DefaultEntityPathOnEnable => DefaultPointCloudEntityPath;

        [SerializeField, Tooltip("Transforms to publish as point positions.")]
        private Transform[] _sources;

        [SerializeField, Tooltip("Use child transforms when Sources is empty.")]
        private bool _useChildrenWhenSourcesEmpty = true;

        [SerializeField, Tooltip("Default point color.")]
        private Color _defaultColor = new Color(0.2f, 0.8f, 1f, 1f);

        [SerializeField, Tooltip("Default point radius.")]
        private float _defaultRadius = 0.03f;

        [SerializeField, Min(0f), Tooltip("Keep one point per cube of this edge length in meters. 0 keeps all points.")]
        private float _voxelSizeMeters;

        [SerializeField, Min(0), Tooltip("Largest number of points per cloud. More points are thinned out evenly. 0 = no limit.")]
        private int _maxPoints;

        private readonly List<Vector3> _positions = new();
        private readonly List<Color32> _colors = new();
        private readonly List<float> _radii = new();
        private bool _hasExplicitFrame;

        private readonly RerunPendingClearOutputs _clearOutputs = new RerunPendingClearOutputs();

        private readonly RerunBackgroundRows _rows = new RerunBackgroundRows(Debug.LogException);
        private readonly ConcurrentBag<CloudBuffer> _freeBuffers = new ConcurrentBag<CloudBuffer>();
        private readonly RerunPointReduction _reduction = new RerunPointReduction();

        /// <summary>Edge length in meters of the cubes that keep one point each. 0 keeps all points.</summary>
        public float VoxelSizeMeters
        {
            get => _voxelSizeMeters;
            set => _voxelSizeMeters = Mathf.Max(0f, value);
        }

        /// <summary>Largest number of points per cloud, applied after the voxels. 0 = no limit.</summary>
        public int MaxPoints
        {
            get => _maxPoints;
            set => _maxPoints = Mathf.Max(0, value);
        }

        /// <summary>Clouds left out because earlier ones were still being encoded.</summary>
        public long SkippedClouds => _rows.Skipped;

        internal override long SkippedCount => _rows.Skipped;

        /// <summary>
        /// Publishes points in world space right away, independent of the publish rate. They stay at their place in the
        /// world if an entity above has a pose. The arrays can be changed as soon as this returns. Points without a color
        /// use the default color; no points clear the cloud. Returns false without a recording, or if earlier clouds are
        /// still being encoded.
        /// </summary>
        public bool PublishPoints(ReadOnlySpan<Vector3> positions, ReadOnlySpan<Color32> colors = default)
        {
            if (!TryGetRecording(out var manager, out var entityPath))
                return false;
            CountAttempt();
            if (!TryBeginCloud(manager, entityPath, positions.Length, out var row, out var cloud))
                return false;

            positions.CopyTo(cloud.Positions);
            cloud.ColorCount = Mathf.Min(colors.Length, positions.Length);
            colors.Slice(0, cloud.ColorCount).CopyTo(cloud.Colors);
            cloud.RadiusCount = 0;
            var isEmpty = cloud.Count == 0;
            if (isEmpty)
                _clearOutputs.MarkClearedAll();
            else
                _clearOutputs.MarkShown(fromScript: true);
            QueueEncode(row, entityPath, cloud, RerunOutputs.All, isEmpty);
            return true;
        }

        /// <summary>
        /// Stores points in world space that this component publishes at its own rate until <see cref="ClearFrame"/>. A
        /// frame without points clears the cloud.
        /// </summary>
        public void SetFrame(RerunPointCloudFrame frame)
        {
            _positions.Clear();
            _colors.Clear();
            _radii.Clear();

            _hasExplicitFrame = true;
            for (var i = 0; i < (frame.Positions?.Count ?? 0); i++)
            {
                _positions.Add(frame.Positions[i]);
                _colors.Add(frame.Colors != null && i < frame.Colors.Count ? frame.Colors[i] : _defaultColor);
                _radii.Add(frame.Radii != null && i < frame.Radii.Count ? frame.Radii[i] : _defaultRadius);
            }
        }
        /// <summary>
        /// Publishes the positions of objects again.
        /// </summary>
        public void ClearFrame()
        {
            _positions.Clear();
            _colors.Clear();
            _radii.Clear();
            _hasExplicitFrame = false;
        }

        protected override void OnEnable()
        {
            if (string.IsNullOrEmpty(_entityPath))
                _entityPath = DefaultPointCloudEntityPath;
            base.OnEnable();
        }

        protected override void PublishNowCore(RerunManager manager, string entityPath)
        {
            if (!_hasExplicitFrame)
                BuildFromTransforms();

            var isEmpty = _positions.Count == 0;
            if (isEmpty && !_clearOutputs.HasPending(_hasExplicitFrame))
            {
                DoNotCountThisAttempt();
                return;
            }
            if (!TryBeginCloud(manager, entityPath, _positions.Count, out var row, out var cloud))
                return;

            RerunOutputs outputs;
            if (isEmpty)
            {
                outputs = _clearOutputs.TakePending(_hasExplicitFrame);
                if (outputs == RerunOutputs.None)
                {
                    _freeBuffers.Add(cloud);
                    _rows.Cancel();
                    return;
                }
            }
            else
            {
                outputs = RerunOutputs.All;
                _positions.CopyTo(cloud.Positions);
                _colors.CopyTo(cloud.Colors);
                _radii.CopyTo(cloud.Radii);
                cloud.ColorCount = cloud.RadiusCount = _positions.Count;
                _clearOutputs.MarkShown(fromScript: false);
            }

            QueueEncode(row, entityPath, cloud, outputs, isEmpty);
        }

        private void QueueEncode(RerunRow row, string entityPath, CloudBuffer cloud, RerunOutputs outputs, bool isEmpty)
        {
            _rows.Run(() =>
            {
                var accepted = RerunOutputs.None;
                try
                {
                    foreach (var (to, place) in cloud.Places)
                        if ((to & outputs) != 0) accepted |= EncodeAndWrite(row, entityPath, cloud, place, to & outputs);
                    _freeBuffers.Add(cloud);
                }
                finally
                {
                    // If an empty cloud did not fit into a queue, the next tick sends it there again.
                    if (isEmpty)
                        _clearOutputs.RecordMissed(outputs & ~accepted & row.Session.RunningOutputs);
                }
            });
        }

        private bool TryBeginCloud(
            RerunManager manager, string entityPath, int count, out RerunRow row, out CloudBuffer cloud)
        {
            cloud = null;
            // This may publish poses above. The points get their time afterwards, so that they are never older.
            var places = manager.Poses.PlacesOf(entityPath);
            if (!manager.TryBeginRow(_rows, out row))
                return false;

            try
            {
                if (!_freeBuffers.TryTake(out cloud))
                    cloud = new CloudBuffer();
                cloud.Reserve(count);
            }
            catch
            {
                _rows.Cancel();
                throw;
            }
            cloud.Places = places;
            cloud.DefaultColor = _defaultColor;
            cloud.DefaultRadius = _defaultRadius;
            cloud.VoxelSize = _voxelSizeMeters;
            cloud.MaxPoints = _maxPoints;
            return true;
        }

        private RerunOutputs EncodeAndWrite(
            RerunRow row, string entityPath, CloudBuffer cloud, Pose place, RerunOutputs outputs)
        {
            // Runs in the background, one cloud after another.
            for (var i = 0; i < cloud.Count; i++)
            {
                var position = RerunCoordinateConverter.ToRerunPosition(
                    RerunPublishedPoses.PointIn(place, cloud.Positions[i]));
                var color = i < cloud.ColorCount ? cloud.Colors[i] : cloud.DefaultColor;
                cloud.Points[i] = new RerunPoint3D(
                    new RerunVec3(position.x, position.y, position.z),
                    (uint)(color.r << 24 | color.g << 16 | color.b << 8 | color.a),
                    // Rerun draws negative radii in the size of the screen instead of in meters.
                    Mathf.Max(i < cloud.RadiusCount ? cloud.Radii[i] : cloud.DefaultRadius, 0f));
            }

            var count = _reduction.Reduce(cloud.Points, cloud.Count, cloud.VoxelSize, cloud.MaxPoints);
            return row.Session.WritePointBatch(
                entityPath, new ArraySegment<RerunPoint3D>(cloud.Points, 0, count), row.Timelines, outputs);
        }

        /// <summary>One captured cloud. The buffers are used again for later clouds.</summary>
        private sealed class CloudBuffer
        {
            internal Vector3[] Positions = Array.Empty<Vector3>();
            internal Color32[] Colors = Array.Empty<Color32>();
            internal float[] Radii = Array.Empty<float>();
            internal RerunPoint3D[] Points = Array.Empty<RerunPoint3D>();
            internal (RerunOutputs To, Pose Place)[] Places;
            internal int Count;
            internal int ColorCount;
            internal int RadiusCount;
            internal Color32 DefaultColor;
            internal float DefaultRadius;
            internal float VoxelSize;
            internal int MaxPoints;

            internal void Reserve(int count)
            {
                Count = count;
                if (Positions.Length >= count)
                    return;

                // Clouds of a sensor often vary a little in size.
                var size = count + count / 4;
                Positions = new Vector3[size];
                Colors = new Color32[size];
                Radii = new float[size];
                Points = new RerunPoint3D[size];
            }
        }

        private void BuildFromTransforms()
        {
            _positions.Clear();
            _colors.Clear();
            _radii.Clear();

            if (_sources != null && _sources.Length > 0)
            {
                for (var i = 0; i < _sources.Length; i++)
                    AddTransformPoint(_sources[i]);
                return;
            }

            if (!_useChildrenWhenSourcesEmpty)
                return;

            for (var i = 0; i < transform.childCount; i++)
                AddTransformPoint(transform.GetChild(i));
        }

        private void AddTransformPoint(Transform source)
        {
            if (source == null)
                return;

            _positions.Add(source.position);
            _colors.Add(_defaultColor);
            _radii.Add(_defaultRadius);
        }
    }
}
