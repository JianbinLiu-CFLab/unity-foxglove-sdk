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
    /// Publishes the pose of an object and, if wanted, of all objects below it. Rerun combines the poses along an
    /// entity path, so an object below another published object needs a pose relative to its parent.
    /// </summary>
    [AddComponentMenu("Rerun/Publishers/Rerun Transform Publisher")]
    public class RerunTransformPublisher : RerunPublisherBase
    {
        [SerializeField, Tooltip("Transform to publish. Leave empty to use this GameObject's transform.")]
        private Transform _target;

        [SerializeField, Tooltip("Publish the pose relative to the parent object instead of the world. "
            + "Use it when the parent object publishes its pose too.")]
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

        internal Transform PublishedObject => _target != null ? _target : transform;

        /// <summary>Publishes the pose relative to the parent object, which must publish its pose too.</summary>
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
            var t = PublishedObject;
            var parent = _useLocalTransform ? t.parent : null;
            if (!_includeChildren)
            {
                var pose = RerunPublishedPoses.RelativePose(t, parent);
                manager.LogTransform(entityPath, pose.position, pose.rotation);
                return;
            }

            // Encoding one pose takes a fraction of a millisecond, so a robot with many parts goes to the background.
            if (!manager.TryBeginRow(_rows, out var row))
                return;
            var poses = new List<(string, Pose)>(_lastPoseCount);
            AddPoses(poses, entityPath, t, parent);
            _lastPoseCount = poses.Count;
            _rows.Run(() => WritePoses(row, poses));
        }

        private static void AddPoses(
            List<(string Path, Pose Pose)> poses, string entityPath, Transform part, Transform parent)
        {
            poses.Add((entityPath, RerunPublishedPoses.RelativePose(part, parent)));
            foreach (Transform child in part)
                if (child.gameObject.activeSelf)
                    AddPoses(poses, RerunEntityPath.Child(entityPath, child.name), child, part);
        }

        private static void WritePoses(RerunRow row, List<(string Path, Pose Pose)> poses)
        {
            foreach (var (path, pose) in poses)
            {
                var position = RerunCoordinateConverter.ToRerunPosition(pose.position);
                var rotation = RerunCoordinateConverter.ToRerunRotation(pose.rotation);
                row.Session.WriteTransform3D(path, position.x, position.y, position.z,
                    rotation.x, rotation.y, rotation.z, rotation.w, row.Timelines);
            }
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
