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
        private readonly Dictionary<string, RecordedPose> _recorded =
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
            lock (_gate) _recorded.Clear();
            _automaticFrame = -1;
        }

        /// <summary>
        /// Remembers a pose. Static poses hide all others. If the pose is not written yet, call <see cref="Finish"/> with the
        /// result as soon as it is.
        /// </summary>
        internal RecordedPose Add(string entityPath, Pose pose, bool isStatic = false, bool isWritten = true)
        {
            var path = RerunEntityPath.Canonical(entityPath);
            lock (_gate)
            {
                _recorded.TryGetValue(path, out var earlier);
                var added = new RecordedPose(path, pose, isStatic, isWritten ? null : earlier);
                if (earlier == null || !earlier.IsStatic || isStatic) _recorded[path] = added;
                return added;
            }
        }

        /// <summary>If the output did not take a pose, the one before it counts again.</summary>
        internal void Finish(RecordedPose pose, bool isWritten)
        {
            lock (_gate)
            {
                if (!isWritten && _recorded.TryGetValue(pose.Path, out var latest))
                {
                    if (latest == pose && pose.Earlier == null) _recorded.Remove(pose.Path);
                    else if (latest == pose) _recorded[pose.Path] = pose.Earlier;
                    for (var later = latest; later != null; later = later.Earlier)
                        if (later.Earlier == pose) later.Earlier = pose.Earlier;
                }
                else pose.Earlier = null;
            }
        }

        internal void Remove(string entityPath, bool recursive)
        {
            var cleared = RerunEntityPath.Canonical(entityPath);
            lock (_gate)
                foreach (var recorded in _recorded.Values.ToList())
                    if (!recorded.IsStatic && (recorded.Path == cleared || recursive
                        && (cleared.Length == 0 || recorded.Path.StartsWith(cleared + "/", StringComparison.Ordinal))))
                        _recorded.Remove(recorded.Path);
        }

        /// <summary>The pose that puts an object to its place in the world when it is written to this entity.</summary>
        internal Pose PoseFor(string entityPath, Transform part)
        {
            var above = PlaceAt(RerunEntityPath.ParentOf(RerunEntityPath.Canonical(entityPath)));
            return RelativeTo(above, new Pose(part.position, part.rotation));
        }

        /// <summary>Writes the pose of an object, unless a transform publisher already does.</summary>
        internal void WriteIfMissing(string entityPath, Transform part)
        {
            FindAutomaticPublishers();
            if (_automatic.TryGetValue(RerunEntityPath.Canonical(entityPath), out var published)
                && published.Publisher is RerunTransformPublisher && published.Part == part)
                return;
            var pose = PoseFor(entityPath, part);
            _manager.LogTransform(entityPath, pose.position, pose.rotation);
        }

        /// <summary>Where the Viewer shows this entity in the world.</summary>
        internal Pose PlaceOf(string entityPath) => PlaceAt(RerunEntityPath.Canonical(entityPath));

        private Pose PlaceAt(string path)
        {
            PublishPosesOf(path);
            var place = Pose.identity;
            lock (_gate)
                for (; path.Length > 0; path = RerunEntityPath.ParentOf(path))
                    if (_recorded.TryGetValue(path, out var recorded)) place = place.GetTransformedBy(recorded.Pose);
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
            bool isRecorded;
            lock (_gate) isRecorded = _recorded.ContainsKey(path);
            published.Publisher.PublishIfDue(isNeeded: !isRecorded);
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

        internal sealed class RecordedPose
        {
            internal RecordedPose(string path, Pose pose, bool isStatic, RecordedPose earlier)
            {
                Path = path;
                Pose = pose;
                IsStatic = isStatic;
                Earlier = earlier;
            }

            internal string Path { get; }
            internal Pose Pose { get; }
            internal bool IsStatic { get; }

            /// <summary>What counts if this pose is not written after all.</summary>
            internal RecordedPose Earlier { get; set; }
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
