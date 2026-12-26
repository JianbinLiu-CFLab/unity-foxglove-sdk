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

        // Scripts may write poses from any thread. Only the recorded poses need the lock.
        private readonly object _gate = new object();
        private readonly Dictionary<string, RecordedPose> _inFile =
            new Dictionary<string, RecordedPose>(StringComparer.Ordinal);
        private readonly Dictionary<string, RecordedPose> _inViewer =
            new Dictionary<string, RecordedPose>(StringComparer.Ordinal);

        private readonly Dictionary<string, PublishedObject> _automatic =
            new Dictionary<string, PublishedObject>(StringComparer.Ordinal);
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
            lock (_gate)
            {
                _inFile.Clear();
                _inViewer.Clear();
            }
            _automaticFrame = -1;
        }

        private IEnumerable<Dictionary<string, RecordedPose>> RecordedIn(RerunOutputs outputs)
        {
            if ((outputs & RerunOutputs.File) != 0) yield return _inFile;
            if ((outputs & RerunOutputs.Live) != 0) yield return _inViewer;
        }

        /// <summary>Remembers a pose for the outputs that took it. Static poses hide all others.</summary>
        internal void Add(string entityPath, Pose pose, RerunOutputs takenBy, bool isStatic = false)
        {
            if (takenBy == RerunOutputs.None) return;
            var path = RerunEntityPath.Canonical(entityPath);
            lock (_gate)
                foreach (var recorded in RecordedIn(takenBy))
                    if (isStatic || !recorded.TryGetValue(path, out var earlier) || !earlier.IsStatic)
                        recorded[path] = new RecordedPose(pose, isStatic);
        }

        internal void Remove(string entityPath, bool recursive, RerunOutputs takenBy)
        {
            if (takenBy == RerunOutputs.None) return;
            var cleared = RerunEntityPath.Canonical(entityPath);
            lock (_gate)
                foreach (var recorded in RecordedIn(takenBy))
                foreach (var path in recorded.Keys.ToList())
                    if (!recorded[path].IsStatic && (path == cleared || recursive
                        && (cleared.Length == 0 || path.StartsWith(cleared + "/", StringComparison.Ordinal))))
                        recorded.Remove(path);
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

        private RerunOutputs RunningOutputs => _manager.RunningSession?.RunningOutputs ?? RerunOutputs.None;

        private RerunOutputs OutputsWith(string path)
        {
            lock (_gate)
                return (_inFile.ContainsKey(path) ? RerunOutputs.File : RerunOutputs.None)
                    | (_inViewer.ContainsKey(path) ? RerunOutputs.Live : RerunOutputs.None);
        }

        /// <summary>
        /// Where this entity is shown in the world. That is the same place in the file and in the Viewer, unless one of them
        /// did not take a pose. What is placed there then has to be written to each of them separately.
        /// </summary>
        internal (RerunOutputs To, Pose Place)[] PlacesOf(string entityPath) => PlacesAt(RerunEntityPath.Canonical(entityPath));

        private (RerunOutputs To, Pose Place)[] PlacesAt(string path)
        {
            PublishPosesOf(path);
            Pose inFile, inViewer;
            lock (_gate)
            {
                inFile = PlaceIn(_inFile, path);
                inViewer = PlaceIn(_inViewer, path);
            }
            var running = RunningOutputs;
            if (running == RerunOutputs.All && !inFile.Equals(inViewer))
                return new[] { (RerunOutputs.File, inFile), (RerunOutputs.Live, inViewer) };
            return new[] { (RerunOutputs.All, running == RerunOutputs.Live ? inViewer : inFile) };
        }

        private static Pose PlaceIn(Dictionary<string, RecordedPose> recorded, string path)
        {
            var place = Pose.identity;
            for (; path.Length > 0; path = RerunEntityPath.ParentOf(path))
                if (recorded.TryGetValue(path, out var above)) place = place.GetTransformedBy(above.Pose);
            return place;
        }

        /// <summary>
        /// If it is the turn of the components that write the poses along this path, they go first. Otherwise their next poses
        /// would move what is placed now.
        /// </summary>
        private void PublishPosesOf(string path)
        {
            if (path.Length == 0) return;
            PublishPosesOf(RerunEntityPath.ParentOf(path));
            FindAutomaticPublishers();
            if (!_automatic.TryGetValue(path, out var published) || published.Publisher == null) return;
            published.Publisher.PublishIfDue(isNeeded: OutputsWith(path) == RerunOutputs.None);
        }

        private void FindAutomaticPublishers()
        {
            if (Application.isPlaying && _automaticFrame == Time.frameCount) return;
            _automaticFrame = Time.frameCount;
            _automatic.Clear();
            foreach (var publisher in PublishersOf(_manager))
            {
                var path = publisher.PublishesAutomatically ? publisher.CanonicalEntityPath() : null;
                if (path == null) continue;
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

        private readonly struct RecordedPose
        {
            internal RecordedPose(Pose pose, bool isStatic)
            {
                Pose = pose;
                IsStatic = isStatic;
            }

            internal Pose Pose { get; }
            internal bool IsStatic { get; }
        }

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
