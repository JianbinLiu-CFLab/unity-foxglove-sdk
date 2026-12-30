// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Publishing
// Purpose: Provides a Unity Inspector publisher component for Rerun visualization data.

using System;
using System.Collections.Generic;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Unity.RerunSDK.Unity;
using UnityEngine;

namespace Unity.RerunSDK.Unity.Publishers
{
    /// <summary>
    /// Publishes ranges from a script as a planar scan. It casts no rays itself: without ranges it draws a generated
    /// demo scan.
    /// </summary>
    [AddComponentMenu("Rerun/Publishers/Rerun Laser Scan Publisher")]
    public class RerunLaserScanPublisher : RerunPublisherBase
    {
        /// <summary>Default entity path for synthetic laser scan demo data.</summary>
        private const string DefaultLaserScanEntityPath = "world/laser_scan";

        internal override string DefaultEntityPathOnEnable => DefaultLaserScanEntityPath;

        [SerializeField, Tooltip("Number of scan beams for the synthetic demo scan.")]
        private int _beamCount = 181;

        [SerializeField, Tooltip("Minimum scan angle in degrees.")]
        private float _angleMinDegrees = -90f;

        [SerializeField, Tooltip("Maximum scan angle in degrees.")]
        private float _angleMaxDegrees = 90f;

        [SerializeField, Tooltip("Minimum accepted range.")]
        private float _rangeMin = 0.05f;

        [SerializeField, Tooltip("Maximum accepted range.")]
        private float _rangeMax = 4f;

        [SerializeField, Tooltip("Publish scan points.")]
        private bool _publishPoints = true;

        [SerializeField, Tooltip("Publish a line strip through scan points.")]
        private bool _publishLineStrip = true;

        [SerializeField, Tooltip("Generate a moving synthetic scan when no external ranges are provided.")]
        private bool _animateSyntheticRanges = true;

        [SerializeField, Tooltip("Point color.")]
        private Color _pointColor = new Color(0.1f, 0.75f, 1f, 1f);

        [SerializeField, Tooltip("Line strip color.")]
        private Color _lineColor = new Color(0.1f, 0.75f, 1f, 0.8f);

        [SerializeField, Tooltip("Point radius.")]
        private float _pointRadius = 0.025f;

        private readonly List<float> _ranges = new();
        private readonly List<Vector3> _worldPoints = new();
        private readonly List<Color> _colors = new();
        private readonly List<float> _radii = new();
        private readonly List<Vector3> _entityPoints = new();
        private bool _hasExternalRanges;
        private RerunOutputs _pointsShownBy;
        private RerunOutputs _outlineShownBy;
        /// <summary>
        /// Stores measured ranges that this component publishes at its own rate until <see cref="ClearRanges"/>. A scan
        /// without ranges removes the last scan from the Viewer.
        /// </summary>
        public void SetRanges(IReadOnlyList<float> ranges)
        {
            _ranges.Clear();
            _hasExternalRanges = true;
            for (var i = 0; i < (ranges?.Count ?? 0); i++)
                _ranges.Add(ranges[i]);
        }
        /// <summary>
        /// Sets measured ranges and publishes them right away, independent of the publish rate. Returns false without
        /// a recording.
        /// </summary>
        public bool PublishRanges(IReadOnlyList<float> ranges)
        {
            SetRanges(ranges);
            if (!TryGetRecording(out var manager, out var entityPath))
                return false;
            PublishNow(manager, entityPath);
            return true;
        }
        /// <summary>
        /// Shows the generated demo scan again.
        /// </summary>
        public void ClearRanges()
        {
            _ranges.Clear();
            _hasExternalRanges = false;
        }

        protected override void OnEnable()
        {
            if (string.IsNullOrEmpty(_entityPath))
                _entityPath = DefaultLaserScanEntityPath;
            base.OnEnable();
        }

        protected override void PublishNowCore(RerunManager manager, string entityPath)
        {
            if (!_hasExternalRanges)
                BuildSyntheticRanges();

            BuildWorldPoints();
            var hasPoints = _publishPoints && _worldPoints.Count > 0;
            var hasOutline = _publishLineStrip && _worldPoints.Count > 1;
            if (!hasPoints && !hasOutline && (_pointsShownBy | _outlineShownBy) == RerunOutputs.None)
            {
                DoNotCountThisAttempt();
                return;
            }

            // What is no longer part of the scan is removed from the Viewer. If an output did not take that row, it gets it
            // again at the next tick.
            var outlinePath = RerunEntityPath.TrimEndSeparators(entityPath) + "_outline";
            var running = manager.RunningSession?.RunningOutputs ?? RerunOutputs.None;
            if (hasPoints)
            {
                foreach (var (to, place) in manager.Poses.PlacesOf(entityPath))
                    manager.LogPoints3D(entityPath, PointsIn(place), _colors, _radii, isStatic: false, to);
                _pointsShownBy = RerunOutputs.All;
            }
            else if (_pointsShownBy != RerunOutputs.None)
                _pointsShownBy &= running & ~manager.LogPoints3D(
                    entityPath, Array.Empty<Vector3>(), null, null, isStatic: false, _pointsShownBy);
            if (hasOutline)
            {
                foreach (var (to, place) in manager.Poses.PlacesOf(outlinePath))
                    manager.LogLineStrips3D(outlinePath, PointsIn(place), _lineColor, isStatic: false, to);
                _outlineShownBy = RerunOutputs.All;
            }
            else if (_outlineShownBy != RerunOutputs.None)
                _outlineShownBy &= running & ~manager.LogClear(outlinePath, recursive: false, _outlineShownBy);
        }

        private List<Vector3> PointsIn(Pose place)
        {
            _entityPoints.Clear();
            foreach (var point in _worldPoints) _entityPoints.Add(RerunPublishedPoses.PointIn(place, point));
            return _entityPoints;
        }

        private void BuildSyntheticRanges()
        {
            var count = Mathf.Max(2, _beamCount);
            if (_ranges.Capacity < count)
                _ranges.Capacity = count;
            _ranges.Clear();

            var phase = _animateSyntheticRanges ? Time.unscaledTime * 1.2f : 0f;
            var min = Mathf.Max(0f, _rangeMin);
            var max = Mathf.Max(min + 0.001f, _rangeMax);
            for (var i = 0; i < count; i++)
            {
                var t = count == 1 ? 0f : i / (float)(count - 1);
                var wave = 0.5f + 0.5f * Mathf.Sin(phase + t * Mathf.PI * 4f);
                var envelope = 0.65f + 0.2f * Mathf.Cos(t * Mathf.PI * 2f);
                _ranges.Add(Mathf.Lerp(min, max, Mathf.Clamp01(envelope + wave * 0.12f)));
            }
        }

        private void BuildWorldPoints()
        {
            _worldPoints.Clear();
            _colors.Clear();
            _radii.Clear();

            var count = _ranges.Count;
            if (count == 0)
                return;

            var angleMin = _angleMinDegrees * Mathf.Deg2Rad;
            var angleMax = _angleMaxDegrees * Mathf.Deg2Rad;
            var angleStep = count <= 1 ? 0f : (angleMax - angleMin) / (count - 1);
            var localPoints = RerunLaserScanProjection.ProjectToXz(
                _ranges, angleMin, angleStep, _rangeMin, _rangeMax);

            for (var i = 0; i < localPoints.Count; i++)
            {
                var point = localPoints[i];
                _worldPoints.Add(transform.TransformPoint(new Vector3(point.X, point.Y, point.Z)));
                _colors.Add(_pointColor);
                _radii.Add(Mathf.Max(0f, _pointRadius));
            }
        }
    }
}
