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
            var t = PosedObject;
            var pose = _useLocalTransform
                ? RerunPublishedPoses.RelativePose(t, t.parent) : manager.Poses.PoseFor(entityPath, t);
            if (!_includeChildren)
            {
                manager.LogTransform(entityPath, pose.position, pose.rotation);
                return;
            }

            // Encoding one pose takes a fraction of a millisecond, so a robot with many parts goes to the background.
            if (!manager.TryBeginRow(_rows, out var row))
                return;
            var poses = new List<(string Path, Pose Pose)>(_lastPoseCount);
            AddPoses(poses, entityPath, t, pose);
            _lastPoseCount = poses.Count;
            var known = manager.Poses;
            var recorded = poses.ConvertAll(part => known.Add(part.Path, part.Pose, isWritten: false));
            _rows.Run(() =>
            {
                for (var i = 0; i < poses.Count; i++) known.Finish(recorded[i], WritePose(row, poses[i].Path, poses[i].Pose));
            });
        }

        private static void AddPoses(
            List<(string Path, Pose Pose)> poses, string entityPath, Transform part, Pose pose)
        {
            poses.Add((entityPath, pose));
            foreach (Transform child in part)
                if (child.gameObject.activeSelf)
                    AddPoses(poses, RerunEntityPath.Child(entityPath, child.name), child,
                        RerunPublishedPoses.RelativePose(child, part));
        }

        private static bool WritePose(RerunRow row, string path, Pose pose)
        {
            var position = RerunCoordinateConverter.ToRerunPosition(pose.position);
            var rotation = RerunCoordinateConverter.ToRerunRotation(pose.rotation);
            return row.Session.WriteTransform3D(path, position.x, position.y, position.z,
                rotation.x, rotation.y, rotation.z, rotation.w, row.Timelines);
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
