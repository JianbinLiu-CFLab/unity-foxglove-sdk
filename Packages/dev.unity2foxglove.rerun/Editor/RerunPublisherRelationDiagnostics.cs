// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor
// Purpose: Explains in the Inspector when publishers in one hierarchy affect each other.

using System;
using System.Collections.Generic;
using Unity.RerunSDK.Unity;
using UnityEngine;

namespace Unity.RerunSDK.Editor
{
    internal static class RerunPublisherRelationDiagnostics
    {
        /// <summary>Rerun combines the poses along an entity path, so a pose depends on the objects above it.</summary>
        internal static void AddPoseMessages(
            RerunTransformPublisher publisher, string entityPath, List<RerunInspectorDiagnostic> diagnostics)
        {
            var target = publisher.Target != null ? publisher.Target : publisher.transform;
            if (publisher.IncludeChildren)
                AddSharedNameMessage(target, diagnostics);

            var parentIsPublished = false;
            for (var above = target.parent; above != null; above = above.parent)
            {
                if (!RerunPublishedPoses.TryGetPublisher(above, out var other)
                    || !entityPath.StartsWith(other.ResolveEntityPath() + "/", StringComparison.Ordinal))
                    continue;

                if (other.IncludeChildren)
                {
                    Warn(diagnostics, $"'{above.name}' already publishes this object with Include Children. "
                        + "Remove this component.");
                    return;
                }
                if (!publisher.UseLocalTransform)
                {
                    Warn(diagnostics, $"'{above.name}' publishes its pose too. Rerun combines both, so this object "
                        + $"appears at the wrong place. Turn on Include Children on '{above.name}' and remove this "
                        + "component, or turn on Use Local Transform on every object below it.");
                    return;
                }
                parentIsPublished |= above == target.parent;
            }

            if (publisher.UseLocalTransform && target.parent != null && !parentIsPublished)
                Warn(diagnostics, $"'{target.parent.name}' does not publish its pose, so this object appears at the "
                    + "wrong place. Publish the parent too or turn off Use Local Transform.");
        }

        private static bool AddSharedNameMessage(Transform parent, List<RerunInspectorDiagnostic> diagnostics)
        {
            var counts = new Dictionary<string, int>();
            foreach (Transform child in parent)
            {
                if (!child.gameObject.activeSelf) continue;
                counts.TryGetValue(child.name, out var count);
                counts[child.name] = count + 1;
            }
            foreach (var name in counts)
            {
                if (name.Value < 2) continue;
                Warn(diagnostics, $"{name.Value} active objects below '{parent.name}' are named '{name.Key}'. "
                    + "They share one entity path. Rename them to see each of them.");
                return true;
            }
            foreach (Transform child in parent)
                if (child.gameObject.activeSelf && AddSharedNameMessage(child, diagnostics))
                    return true;
            return false;
        }

        private static void Warn(List<RerunInspectorDiagnostic> diagnostics, string message)
            => diagnostics.Add(new RerunInspectorDiagnostic(RerunInspectorDiagnosticSeverity.Warning, message));
    }
}
