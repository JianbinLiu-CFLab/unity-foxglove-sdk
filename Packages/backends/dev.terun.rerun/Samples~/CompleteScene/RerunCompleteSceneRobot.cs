// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Samples~/CompleteScene
// Purpose: Drives the robot of the complete sample scene and measures distances for its two range sensors.

using System.Collections.Generic;
using Unity.RerunSDK.Unity.Publishers;
using UnityEngine;

namespace Unity.RerunSDK.Samples
{
    /// <summary>
    /// Moves a small robot around the scene. Everything else is published by the components in the scene. A replay moves
    /// the robot after this script did, so the script does not need to know about replays.
    /// </summary>
    public class RerunCompleteSceneRobot : MonoBehaviour
    {
        private const int ScanBeams = 181;
        private const int CloudBeams = 180;
        private const int CloudLayers = 12;
        private const float RangeMeters = 12f;
        private const float SecondsPerRound = 20f;

        [SerializeField] private Transform _arm;
        [SerializeField] private Transform _forearm;
        [SerializeField] private RerunLaserScanPublisher _scan;
        [SerializeField] private RerunPointCloudPublisher _cloud;
        [SerializeField, Min(0.1f)] private float _roundRadius = 2.5f;
        [SerializeField, Min(1f)] private float _scansPerSecond = 10f;

        private readonly float[] _ranges = new float[ScanBeams];
        private readonly List<Vector3> _points = new List<Vector3>();
        private float _nextScan;

        private void Update()
        {
            var turn = Time.time / SecondsPerRound * 360f;
            var heading = Quaternion.Euler(0, turn, 0);
            transform.SetPositionAndRotation(heading * new Vector3(-_roundRadius, 0, 0), heading);
            _arm.localRotation = Quaternion.Euler(-30 + 25 * Mathf.Sin(Time.time), 40 * Mathf.Sin(0.7f * Time.time), 0);
            _forearm.localRotation = Quaternion.Euler(60 + 30 * Mathf.Cos(1.3f * Time.time), 0, 0);

            if (Time.time < _nextScan) return;
            _nextScan = Time.time + 1 / _scansPerSecond;
            Physics.SyncTransforms();
            PublishScan();
            PublishCloud();
        }

        /// <summary>
        /// One horizontal fan in front of the robot. The publisher counts angles from the right (0 degrees) to the front (90
        /// degrees), so its settings are 0 to 180. Beams that hit nothing are left out.
        /// </summary>
        private void PublishScan()
        {
            for (var beam = 0; beam < ScanBeams; beam++)
                _ranges[beam] = Physics.Raycast(_scan.transform.position, Beam(_scan.transform, 90 - beam, 0), out var hit, RangeMeters)
                    ? hit.distance
                    : float.PositiveInfinity;
            _scan.PublishRanges(_ranges);
        }

        /// <summary>Several layers all around the robot, like a rotating lidar.</summary>
        private void PublishCloud()
        {
            _points.Clear();
            for (var layer = 0; layer < CloudLayers; layer++)
                for (var beam = 0; beam < CloudBeams; beam++)
                    if (Physics.Raycast(_cloud.transform.position, Beam(_cloud.transform, beam * 360f / CloudBeams, 15 - 3 * layer), out var hit, RangeMeters))
                        _points.Add(hit.point);
            _cloud.PublishPoints(_points.ToArray());
        }

        private static Vector3 Beam(Transform sensor, float turn, float down)
            => sensor.rotation * Quaternion.Euler(down, turn, 0) * Vector3.forward;
    }
}
