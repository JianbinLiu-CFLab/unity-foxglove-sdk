// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Publishing
// Purpose: Integrates managed Rerun logging with Unity runtime components.

using System;
using System.Collections.Generic;
using Unity.RerunSDK.Core;
using UnityEngine;

namespace Unity.RerunSDK.Unity
{
    /// <summary>
    /// Publishes the pose of an object and, if wanted, of all objects below it. The object appears at its place in the
    /// world, also below another published object.
    /// </summary>
    [AddComponentMenu("Rerun/Publishers/Rerun Transform Publisher")]
    public class RerunTransformPublisher : RerunPublisherBase
    {
        [SerializeField, Tooltip("Transform to publish. Leave empty to use this GameObject's transform.")]
        private Transform _target;

        [SerializeField, Tooltip("Write the pose relative to the parent object, which must publish its pose too. "
            + "Off: the object appears at its place in the world, whatever is published above it.")]
        private bool _useLocalTransform;

        [SerializeField, Tooltip("Also publish all active objects below the target, each relative to its parent.")]
        private bool _includeChildren;

        private readonly RerunBackgroundRows _rows = new RerunBackgroundRows(Debug.LogException);
        private int _lastPoseCount;

        internal override long SkippedCount => _rows.Skipped;
        public Transform Target
        {
            get => _target;
            set => _target = value;
        }

        internal override Transform PosedObject => _target != null ? _target : transform;

        /// <summary>Writes the pose relative to the parent object, which must publish its pose too.</summary>
        public bool UseLocalTransform
        {
            get => _useLocalTransform;
            set => _useLocalTransform = value;
        }

        /// <summary>Also publishes all active objects below the target, each relative to its parent.</summary>
        public bool IncludeChildren
        {
            get => _includeChildren;
            set => _includeChildren = value;
        }

        protected override void PublishNowCore(RerunManager manager, string entityPath)
        {
            if (string.IsNullOrWhiteSpace(entityPath))
            {
                manager.RunningSession?.RejectInvalidRow("Entity path and timeline snapshot are required.");
                return;
            }

            var t = PosedObject;
            var poses = _useLocalTransform
                ? new[] { (To: RerunOutputs.All, Pose: RerunPublishedPoses.RelativePose(t, t.parent)) }
                : manager.Poses.PosesFor(entityPath, t);
            if (!_includeChildren)
            {
                foreach (var (to, pose) in poses) manager.LogPose(entityPath, pose, to);
                return;
            }

            var parts = new List<PartPose>(_lastPoseCount);
            foreach (var (to, pose) in poses) parts.Add(new PartPose(entityPath, pose, to));
            AddChildren(parts, entityPath, t);
            for (var i = 0; i < parts.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(parts[i].Path))
                {
                    manager.RunningSession?.RejectInvalidRow("Entity path and timeline snapshot are required.");
                    return;
                }
            }

            // Encoding one pose takes a fraction of a millisecond, so a robot with many parts goes to the background.
            if (!manager.TryBeginRow(_rows, out var row))
                return;
            _lastPoseCount = parts.Count;

            // Other data may be placed below these poses before they are encoded, so the outputs have to decide now.
            var room = ReserveRoom(row, parts);
            var reserved = room.Outputs;
            if (reserved == RerunOutputs.None)
            {
                room.Dispose();
                _rows.Release();
                return;
            }

            var order = row.Timelines.GetLogTick();
            for (var i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                var expected = part.To & reserved;
                if (expected != RerunOutputs.None)
                    manager.Poses.AddPending(row.Session, part.Path, part.Pose, expected, row.Timelines, order, i);
            }

            _rows.Run(() =>
            {
                var index = 0;
                try
                {
                    using (room)
                    {
                        for (; index < parts.Count; index++)
                        {
                            var part = parts[index];
                            var expected = part.To & reserved;
                            if (expected == RerunOutputs.None) continue;
                            var written = WritePose(row, part, room);
                            manager.Poses.CompletePending(
                                row.Session, part.Path, row.Timelines, order, index, written, expected);
                        }
                    }
                }
                finally
                {
                    for (var i = index; i < parts.Count; i++)
                    {
                        var part = parts[i];
                        var expected = part.To & reserved;
                        if (expected != RerunOutputs.None)
                            manager.Poses.CompletePending(
                                row.Session, part.Path, row.Timelines, order, i, RerunOutputs.None, expected);
                    }
                }
            });
        }

        private static RerunOutputSession.ReservedRows ReserveRoom(RerunRow row, List<PartPose> parts)
        {
            int inFile = 0, inViewer = 0, longestPath = 0;
            foreach (var part in parts)
            {
                if ((part.To & RerunOutputs.File) != 0) inFile++;
                if ((part.To & RerunOutputs.Live) != 0) inViewer++;
                longestPath = Math.Max(longestPath, part.Path.Length);
            }
            return row.Session.Reserve(inFile, inViewer, row.Session.PoseBytes(longestPath, row.Timelines));
        }

        private static void AddChildren(List<PartPose> parts, string entityPath, Transform above)
        {
            foreach (Transform child in above)
            {
                if (!child.gameObject.activeSelf) continue;
                var path = RerunEntityPath.Child(entityPath, child.name);
                parts.Add(new PartPose(path, RerunPublishedPoses.RelativePose(child, above), RerunOutputs.All));
                AddChildren(parts, path, child);
            }
        }

        private static RerunOutputs WritePose(RerunRow row, PartPose part, RerunOutputSession.ReservedRows room)
        {
            var position = RerunCoordinateConverter.ToRerunPosition(part.Pose.position);
            var rotation = RerunCoordinateConverter.ToRerunRotation(part.Pose.rotation);
            return row.Session.WritePose(part.Path, position.x, position.y, position.z,
                rotation.x, rotation.y, rotation.z, rotation.w, row.Timelines,
                to: part.To & room.Outputs, room: room);
        }

        private readonly struct PartPose
        {
            internal PartPose(string path, Pose pose, RerunOutputs to)
            {
                Path = path;
                Pose = pose;
                To = to;
            }

            internal string Path { get; }
            internal Pose Pose { get; }
            internal RerunOutputs To { get; }
        }

        protected override GameObject ResolveDefaultEntityPathGameObject()
        {
            return ResolveTargetGameObject(_target, transform);
        }

        internal override GameObject ResolveDefaultEntityPathGameObjectForInspector(
            Func<string, UnityEngine.Object> objectRefReader,
            Func<string, int> enumIntReader)
        {
            var pendingTarget = objectRefReader != null ? objectRefReader("_target") as Transform : _target;
            return ResolveTargetGameObject(pendingTarget, transform);
        }

        private static GameObject ResolveTargetGameObject(Transform target, Transform self)
        {
            return (target != null ? target : self).gameObject;
        }
    }
}
