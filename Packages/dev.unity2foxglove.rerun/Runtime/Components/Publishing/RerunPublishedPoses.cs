// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Publishing
// Purpose: Finds and completes the poses that transform publishers write along an entity path.

using System;
using System.Collections.Generic;
using System.Linq;
using Unity.RerunSDK.Core;
using UnityEngine;

namespace Unity.RerunSDK.Unity
{
    /// <summary>
    /// Rerun combines the poses along an entity path. A pose is therefore relative to the closest published object above.
    /// </summary>
    internal static class RerunPublishedPoses
    {
        private static RerunTransformPublisher[] _publishers;
        private static int _publishersFrame;

        /// <summary>
        /// All enabled transform publishers. They can be anywhere, because a publisher can have another object as target.
        /// </summary>
        internal static IEnumerable<RerunTransformPublisher> EnabledPublishers()
        {
            if (_publishers == null || !Application.isPlaying || _publishersFrame != Time.frameCount)
            {
                _publishers = UnityEngine.Object.FindObjectsByType<RerunTransformPublisher>(FindObjectsSortMode.None);
                _publishersFrame = Time.frameCount;
            }
            return _publishers.Where(publisher => publisher != null && publisher.isActiveAndEnabled);
        }

        /// <summary>
        /// The pose of an object relative to another one, or in the world. Entities have no scale, so the distance is
        /// measured in the world and not in the scaled space of the other object.
        /// </summary>
        internal static Pose RelativePose(Transform part, Transform other)
        {
            if (other == null) return new Pose(part.position, part.rotation);
            var toOther = Quaternion.Inverse(other.rotation);
            return new Pose(toOther * (part.position - other.position), toOther * part.rotation);
        }

        /// <summary>Writes the pose of an object, unless a transform publisher already writes it to this entity.</summary>
        internal static void WriteIfMissing(RerunManager manager, string entityPath, Transform part)
        {
            Transform closest = null;
            var closestPath = string.Empty;
            foreach (var publisher in EnabledPublishers())
            {
                var published = publisher.PublishedObject;
                if (!part.IsChildOf(published)) continue;
                for (var path = publisher.ResolveEntityPath(); ; path = RerunEntityPath.Child(path, published.name))
                {
                    if (published == part && path == entityPath) return;
                    if (path.Length > closestPath.Length && entityPath.StartsWith(path + "/", StringComparison.Ordinal))
                    {
                        closest = published;
                        closestPath = path;
                    }
                    if (published == part || !publisher.IncludeChildren) break;
                    published = ChildTowards(part, published);
                    if (!published.gameObject.activeSelf) break;
                }
            }
            var pose = RelativePose(part, closest);
            manager.LogTransform(entityPath, pose.position, pose.rotation);
        }

        private static Transform ChildTowards(Transform part, Transform above)
        {
            while (part.parent != above) part = part.parent;
            return part;
        }
    }
}
