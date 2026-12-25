// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Publishing
// Purpose: Finds and completes the poses that transform publishers write along an entity path.

using System;
using Unity.RerunSDK.Core;
using UnityEngine;

namespace Unity.RerunSDK.Unity
{
    /// <summary>
    /// Rerun combines the poses along an entity path. A pose is therefore relative to the closest published object above.
    /// </summary>
    internal static class RerunPublishedPoses
    {
        /// <summary>Finds the enabled transform publisher on an object that publishes this object.</summary>
        internal static bool TryGetPublisher(Transform part, out RerunTransformPublisher publisher)
            => part.TryGetComponent(out publisher) && publisher.isActiveAndEnabled
                && (publisher.Target == null || publisher.Target == part);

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
            for (var above = part; above != null && closest == null; above = above.parent)
            {
                if (!TryGetPublisher(above, out var publisher)) continue;
                var path = publisher.ResolveEntityPath();
                if ((above == part || publisher.IncludeChildren) && PathBelow(path, above, part) == entityPath)
                    return;
                if (above != part && entityPath.StartsWith(path + "/", StringComparison.Ordinal))
                    closest = above;
            }
            var pose = RelativePose(part, closest);
            manager.LogTransform(entityPath, pose.position, pose.rotation);
        }

        private static string PathBelow(string path, Transform above, Transform part)
            => part == above ? path : RerunEntityPath.Child(PathBelow(path, above, part.parent), part.name);
    }
}
