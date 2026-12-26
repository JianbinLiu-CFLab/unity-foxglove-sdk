// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Publishing
// Purpose: Keeps objects and points at their place in the world when an entity above them has a pose.

using System;
using System.Collections.Generic;
using System.Linq;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Unity.Publishers;
using UnityEngine;

namespace Unity.RerunSDK.Unity
{
    /// <summary>
    /// Knows where the Viewer shows the entities of one recording. Rerun combines the poses along an entity path, so
    /// poses and points are relative to the poses above them as they were recorded, whoever wrote them.
    /// </summary>
    internal sealed class RerunPublishedPoses
    {
        private readonly RerunManager _manager;

        private readonly Dictionary<string, PublishedObject> _automatic =
            new Dictionary<string, PublishedObject>(StringComparer.Ordinal);
        private readonly Dictionary<string, RerunPinholeCameraPublisher> _pinholes =
            new Dictionary<string, RerunPinholeCameraPublisher>(StringComparer.Ordinal);
        private readonly HashSet<RerunPublisherBase> _inProgress = new HashSet<RerunPublisherBase>();
        private int _publishDepth;
        private int _automaticFrame = -1;

        internal RerunPublishedPoses(RerunManager manager) => _manager = manager;

        /// <summary>The enabled components of a Manager that write the pose of an object.</summary>
        internal static IEnumerable<RerunPublisherBase> PublishersOf(RerunManager manager)
        {
            var found = RerunPublisherBase.FindManager();
            return UnityEngine.Object.FindObjectsByType<RerunPublisherBase>(FindObjectsSortMode.None)
                .Where(publisher => publisher.isActiveAndEnabled && publisher.PosedObject != null
                    && (publisher.Manager != null ? publisher.Manager : found) == manager);
        }

        /// <summary>
        /// The pose of an object relative to another one, or in the world. Entities have no scale, so the distance is
        /// measured in the world and not in the scaled space of the other object.
        /// </summary>
        internal static Pose RelativePose(Transform part, Transform other)
        {
            var pose = new Pose(part.position, part.rotation);
            return other == null ? pose : RelativeTo(new Pose(other.position, other.rotation), pose);
        }

        internal static Vector3 PointIn(Pose place, Vector3 worldPoint)
            => Quaternion.Inverse(place.rotation) * (worldPoint - place.position);

        private static Pose RelativeTo(Pose place, Pose pose)
            => new Pose(PointIn(place, pose.position), Quaternion.Inverse(place.rotation) * pose.rotation);

        internal void Clear()
        {
            _automatic.Clear();
            _pinholes.Clear();
            _automaticFrame = -1;
        }

        /// <summary>Remembers a confirmed pose on the session that accepted it. Static poses hide all others.</summary>
        internal void Add(
            RerunOutputSession session,
            string entityPath,
            Pose pose,
            RerunOutputs takenBy,
            RerunTimelineSnapshot timelines,
            bool isStatic,
            long order)
        {
            if (session == null || takenBy == RerunOutputs.None) return;
            session.PoseCache.Add(entityPath, ToCorePose(pose), takenBy, timelines, isStatic, order);
        }

        /// <summary>Remembers a reserved pose on <paramref name="session"/> until background encoding finishes.</summary>
        internal void AddPending(
            RerunOutputSession session,
            string entityPath,
            Pose pose,
            RerunOutputs reservedBy,
            RerunTimelineSnapshot timelines,
            long order,
            int subOrder)
        {
            if (session == null || reservedBy == RerunOutputs.None) return;
            session.PoseCache.AddPending(entityPath, ToCorePose(pose), reservedBy, timelines, order, subOrder);
        }

        /// <summary>Confirms outputs that took a reserved pose and rolls back any that failed or refused it.</summary>
        internal void CompletePending(
            RerunOutputSession session,
            string entityPath,
            RerunTimelineSnapshot timelines,
            long order,
            int subOrder,
            RerunOutputs written,
            RerunOutputs expected)
        {
            if (session == null || expected == RerunOutputs.None) return;
            session.PoseCache.CompletePending(entityPath, timelines, order, subOrder, written, expected);
        }

        internal void Remove(
            RerunOutputSession session,
            string entityPath,
            bool recursive,
            RerunOutputs takenBy,
            RerunTimelineSnapshot timelines)
        {
            if (session == null || takenBy == RerunOutputs.None) return;
            session.PoseCache.Remove(entityPath, recursive, takenBy, timelines, timelines?.GetLogTick() ?? 0);
        }

        internal void RecordPinhole(
            RerunOutputSession session,
            string entityPath,
            RerunOutputs takenBy,
            RerunTimelineSnapshot timelines,
            bool isStatic)
        {
            if (session == null || takenBy == RerunOutputs.None) return;
            session.PoseCache.RecordPinhole(entityPath, takenBy, timelines, isStatic, timelines?.GetLogTick() ?? 0);
        }

        /// <summary>The poses that put an object to its place in the world when they are written to this entity.</summary>
        internal (RerunOutputs To, Pose Pose)[] PosesFor(string entityPath, Transform part)
        {
            var poses = PlacesAt(RerunEntityPath.ParentOf(RerunEntityPath.Canonical(entityPath)));
            var inWorld = new Pose(part.position, part.rotation);
            for (var i = 0; i < poses.Length; i++) poses[i].Place = RelativeTo(poses[i].Place, inWorld);
            return poses;
        }

        /// <summary>Writes the pose of an object to the outputs that do not get it from a transform publisher.</summary>
        internal void WriteIfMissing(string entityPath, Transform part)
        {
            var missing = RerunOutputs.All;
            var path = RerunEntityPath.Canonical(entityPath);
            FindAutomaticPublishers();
            if (_automatic.TryGetValue(path, out var published)
                && published.Publisher is RerunTransformPublisher && published.Part == part)
            {
                PublishPosesOf(path);
                missing = RunningOutputs & ~OutputsWith(path);
                if (missing == RerunOutputs.None) return;
            }
            foreach (var (to, pose) in PosesFor(entityPath, part))
                if ((to & missing) != 0) _manager.LogPose(entityPath, pose, to & missing);
        }

        /// <summary>
        /// Publishes due ancestor poses, camera pose, and pinhole intrinsics for <paramref name="entityPath"/> before an
        /// image captures its timestamp, so the image is never recorded ahead of its pose or lens.
        /// </summary>
        internal void PublishBeforeImage(string entityPath)
        {
            if (_manager.RunningSession == null) return;
            var path = RerunEntityPath.Canonical(entityPath);
            if (path.Length == 0) return;

            _publishDepth++;
            try
            {
                PublishPosesOfCore(RerunEntityPath.ParentOf(path));

                FindAutomaticPublishers();
                _pinholes.TryGetValue(path, out var pinhole);
                if (_automatic.TryGetValue(path, out var published)
                    && published.Publisher != null
                    && published.Publisher != pinhole
                    && _inProgress.Add(published.Publisher))
                {
                    published.Publisher.PublishIfDue(isNeeded: NeedsPose(path));
                }

                if (pinhole != null && _inProgress.Add(pinhole))
                {
                    var needsPose = pinhole.PosedObject != null && NeedsPose(path);
                    pinhole.PublishIfDue(isNeeded: needsPose || !HasPinhole(path));
                }
            }
            finally
            {
                if (--_publishDepth == 0) _inProgress.Clear();
            }
        }

        private RerunOutputs RunningOutputs => _manager.RunningSession?.RunningOutputs ?? RerunOutputs.None;

        private RerunOutputs OutputsWith(string path)
        {
            var session = _manager.RunningSession;
            return session == null
                ? RerunOutputs.None
                : session.PoseCache.OutputsWithConsistentPose(path, _manager.ActiveUserTimelines());
        }

        private bool NeedsPose(string path) => OutputsWith(path) == RerunOutputs.None;

        private bool HasPinhole(string path)
        {
            var session = _manager.RunningSession;
            return session != null
                && session.PoseCache.HasConsistentPinhole(path, session.RunningOutputs, _manager.ActiveUserTimelines());
        }

        /// <summary>
        /// Where this entity is shown in the world. That is the same place in the file and in the Viewer, unless one of them
        /// did not take a pose. What is placed there then has to be written to each of them separately.
        /// </summary>
        internal (RerunOutputs To, Pose Place)[] PlacesOf(string entityPath) => PlacesAt(RerunEntityPath.Canonical(entityPath));

        private (RerunOutputs To, Pose Place)[] PlacesAt(string path)
        {
            PublishPosesOf(path);
            var session = _manager.RunningSession;
            if (session == null)
                return new[] { (RerunOutputs.All, Pose.identity) };

            var resolved = session.PoseCache.ResolvePlaces(
                path, session.RunningOutputs, _manager.ActiveUserTimelines(), out var conflicts);
            if (conflicts != null)
            {
                for (var i = 0; i < conflicts.Count; i++)
                {
                    var timeline = conflicts[i];
                    Debug.LogWarning($"[Rerun] Ancestor poses of '{path}' on timeline '{timeline}' differ from the "
                        + $"built-in timelines (for example after ResetTime or adding '{timeline}' mid-recording). "
                        + $"Objects below a moving object can appear at a wrong place on '{timeline}'. "
                        + $"Keep '{timeline}' active when logging poses or log the parent pose again on '{timeline}'.");
                }
            }

            var places = new (RerunOutputs To, Pose Place)[resolved.Length];
            for (var i = 0; i < resolved.Length; i++)
                places[i] = (resolved[i].To, ToUnityPose(resolved[i].Place));
            return places;
        }

        /// <summary>
        /// If it is the turn of the components that write the poses along this path, they go first. Otherwise their next poses
        /// would move what is placed now.
        /// </summary>
        private void PublishPosesOf(string path)
        {
            if (path.Length == 0) return;
            _publishDepth++;
            try
            {
                PublishPosesOfCore(path);
            }
            finally
            {
                if (--_publishDepth == 0) _inProgress.Clear();
            }
        }

        private void PublishPosesOfCore(string path)
        {
            if (path.Length == 0) return;
            PublishPosesOfCore(RerunEntityPath.ParentOf(path));
            FindAutomaticPublishers();
            if (!_automatic.TryGetValue(path, out var published)
                || published.Publisher == null
                || !_inProgress.Add(published.Publisher))
                return;
            published.Publisher.PublishIfDue(isNeeded: NeedsPose(path));
        }

        private void FindAutomaticPublishers()
        {
            if (Application.isPlaying && _automaticFrame == Time.frameCount) return;
            _automaticFrame = Time.frameCount;
            _automatic.Clear();
            _pinholes.Clear();
            var found = RerunPublisherBase.FindManager();
            foreach (var publisher in UnityEngine.Object.FindObjectsByType<RerunPublisherBase>(FindObjectsSortMode.None))
            {
                if (!publisher.isActiveAndEnabled || !publisher.PublishesAutomatically) continue;
                if ((publisher.Manager != null ? publisher.Manager : found) != _manager) continue;
                var path = publisher.CanonicalEntityPath();
                if (path == null) continue;
                if (publisher is RerunPinholeCameraPublisher pinhole)
                    _pinholes.TryAdd(path, pinhole);
                if (publisher.PosedObject == null) continue;
                if (publisher is RerunTransformPublisher transforms) AddTransforms(path, transforms, transforms.PosedObject);
                else _automatic.TryAdd(path, new PublishedObject(publisher, publisher.PosedObject));
            }
        }

        private void AddTransforms(string path, RerunTransformPublisher publisher, Transform part)
        {
            _automatic[path] = new PublishedObject(publisher, part);
            if (!publisher.IncludeChildren) return;
            foreach (Transform child in part)
                if (child.gameObject.activeSelf)
                    AddTransforms(RerunEntityPath.Canonical(RerunEntityPath.Child(path, child.name)), publisher, child);
        }

        private static RerunPose3D ToCorePose(Pose pose)
            => new RerunPose3D(
                pose.position.x, pose.position.y, pose.position.z,
                pose.rotation.x, pose.rotation.y, pose.rotation.z, pose.rotation.w);

        private static Pose ToUnityPose(RerunPose3D pose)
            => new Pose(
                new Vector3(pose.Px, pose.Py, pose.Pz),
                new Quaternion(pose.Rx, pose.Ry, pose.Rz, pose.Rw));

        private readonly struct PublishedObject
        {
            internal PublishedObject(RerunPublisherBase publisher, Transform part)
            {
                Publisher = publisher;
                Part = part;
            }

            internal RerunPublisherBase Publisher { get; }
            internal Transform Part { get; }
        }
    }
}
