// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Publishing
// Purpose: Keeps objects and points at their place in the world when an entity above them has a pose.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Unity.Publishers;
using UnityEngine;

namespace Unity.RerunSDK.Unity
{
    /// <summary>
    /// Knows where the Viewer shows the entities of one recording. Rerun combines the poses along an entity path, so
    /// poses and points are relative to the closest pose above them, whoever wrote it.
    /// </summary>
    internal sealed class RerunPublishedPoses
    {
        private readonly RerunManager _manager;

        // Scripts may write poses from any thread. Everything else here runs on the main thread.
        private readonly ConcurrentDictionary<string, (Pose Pose, bool IsStatic)> _written =
            new ConcurrentDictionary<string, (Pose, bool)>(StringComparer.Ordinal);

        // Components that publish by themselves may write their pose a moment later, so their objects count as they are now.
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
            _written.Clear();
            _automaticFrame = -1;
        }

        /// <summary>Remembers a pose that was written. Static poses hide all others.</summary>
        internal void Add(string entityPath, Pose pose, bool isStatic = false)
            => _written.AddOrUpdate(RerunEntityPath.Canonical(entityPath), (pose, isStatic),
                (_, earlier) => earlier.IsStatic && !isStatic ? earlier : (pose, isStatic));

        internal void Remove(string entityPath, bool recursive)
        {
            var cleared = RerunEntityPath.Canonical(entityPath);
            foreach (var written in _written)
                if (!written.Value.IsStatic && (written.Key == cleared || recursive
                    && (cleared.Length == 0 || written.Key.StartsWith(cleared + "/", StringComparison.Ordinal))))
                    _written.TryRemove(written.Key, out _);
        }

        /// <summary>The pose that puts an object to its place in the world when it is written to this entity.</summary>
        internal Pose PoseFor(string entityPath, Transform part)
        {
            FindAutomaticPublishers();
            var above = PlaceAt(RerunEntityPath.ParentOf(RerunEntityPath.Canonical(entityPath)));
            return RelativeTo(above, new Pose(part.position, part.rotation));
        }

        /// <summary>Writes the pose of an object, unless a transform publisher already does.</summary>
        internal void WriteIfMissing(string entityPath, Transform part)
        {
            var pose = PoseFor(entityPath, part);
            if (_automatic.TryGetValue(RerunEntityPath.Canonical(entityPath), out var published)
                && published.IsWrittenByTransformPublisher && published.Part == part)
                return;
            _manager.LogTransform(entityPath, pose.position, pose.rotation);
        }

        /// <summary>Where the Viewer shows this entity in the world.</summary>
        internal Pose PlaceOf(string entityPath)
        {
            FindAutomaticPublishers();
            return PlaceAt(RerunEntityPath.Canonical(entityPath));
        }

        private Pose PlaceAt(string path)
        {
            if (path.Length == 0) return Pose.identity;

            var isWritten = _written.TryGetValue(path, out var written);
            if (!(isWritten && written.IsStatic) && _automatic.TryGetValue(path, out var published)
                && published.Part != null)
            {
                if (!published.IsRelative) return new Pose(published.Part.position, published.Part.rotation);
                written.Pose = RelativePose(published.Part, published.Part.parent);
                isWritten = true;
            }
            var above = PlaceAt(RerunEntityPath.ParentOf(path));
            return isWritten ? written.Pose.GetTransformedBy(above) : above;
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
                if (publisher is RerunTransformPublisher transforms)
                    AddTransforms(path, transforms.PosedObject, transforms.UseLocalTransform, transforms.IncludeChildren);
                else _automatic.TryAdd(path, new PublishedObject(publisher.PosedObject, false, false));
            }
        }

        private void AddTransforms(string path, Transform part, bool isRelative, bool withChildren)
        {
            _automatic[path] = new PublishedObject(part, isRelative, true);
            if (!withChildren) return;
            foreach (Transform child in part)
                if (child.gameObject.activeSelf)
                    AddTransforms(RerunEntityPath.Canonical(RerunEntityPath.Child(path, child.name)), child, true, true);
        }

        private readonly struct PublishedObject
        {
            internal PublishedObject(Transform part, bool isRelative, bool isWrittenByTransformPublisher)
            {
                Part = part;
                IsRelative = isRelative;
                IsWrittenByTransformPublisher = isWrittenByTransformPublisher;
            }

            internal Transform Part { get; }

            /// <summary>The pose is relative to the parent object and not to the place of the entity above.</summary>
            internal bool IsRelative { get; }
            internal bool IsWrittenByTransformPublisher { get; }
        }
    }
}
