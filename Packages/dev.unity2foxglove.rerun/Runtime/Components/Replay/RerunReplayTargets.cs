// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Replay
// Purpose: Finds the objects of the scene that belong to the entities of a recording.

using System;
using System.Collections.Generic;
using System.Linq;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.IO.Rrd;
using UnityEngine;

namespace Unity.RerunSDK.Unity
{
    /// <summary>Selects the object that a replay moves for an entity path.</summary>
    [Serializable]
    public struct RerunReplayTarget
    {
        [Tooltip("Entity path in the recording, for example world/robot.")]
        public string EntityPath;

        [Tooltip("Object that follows the recorded pose.")]
        public Transform Target;
    }

    /// <summary>
    /// Looks for an object in this order: targets chosen by the user, components that publish a pose to the path, objects
    /// whose place in the hierarchy gives the path. Active objects come before inactive ones.
    /// </summary>
    internal sealed class RerunReplayTargets
    {
        private const string HierarchyRoot = "/world";

        private readonly Dictionary<string, Transform> _found = new Dictionary<string, Transform>(StringComparer.Ordinal);
        private readonly HashSet<string> _wanted;
        private readonly HashSet<string> _above = new HashSet<string>(StringComparer.Ordinal);

        private RerunReplayTargets(IEnumerable<string> paths)
        {
            _wanted = new HashSet<string>(paths, StringComparer.Ordinal);
            foreach (var path in _wanted)
                for (var above = path; above != null && _above.Add(above);)
                    above = RrdLatestSearch.ParentOf(above);
        }

        /// <summary>Returns the objects of the paths that have one. The paths start with a slash.</summary>
        internal static Dictionary<string, Transform> Find(IEnumerable<string> paths, IEnumerable<RerunReplayTarget> chosen)
        {
            var search = new RerunReplayTargets(paths);
            foreach (var target in chosen)
                if (target.Target != null) search.Offer(PathOf(target.EntityPath), target.Target);
            foreach (var publisher in ActiveFirst(FindAll<RerunPublisherBase>()))
                search.OfferPublished(publisher);
            foreach (var root in ActiveFirst(FindAll<Transform>().Where(part => part.parent == null)))
                search.OfferTree(root, RerunEntityPath.Child(HierarchyRoot, root.name));
            return search._found;
        }

        /// <summary>The path as the reader returns it.</summary>
        internal static string PathOf(string entityPath) => RrdMessageReader.PathWithSlash(entityPath ?? "");

        /// <summary>Returns null if the object has a name that gives no path. Such a component cannot publish.</summary>
        internal static string PathOf(RerunPublisherBase publisher)
        {
            try
            {
                return PathOf(publisher.ResolveEntityPath());
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        private static T[] FindAll<T>() where T : Component
            => UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.InstanceID);

        private static IEnumerable<T> ActiveFirst<T>(IEnumerable<T> components) where T : Component
            => components.OrderBy(component => component.gameObject.activeInHierarchy ? 0 : 1);

        private void Offer(string path, Transform part)
        {
            if (_wanted.Contains(path) && !_found.ContainsKey(path)) _found.Add(path, part);
        }

        private void OfferPublished(RerunPublisherBase publisher)
        {
            var part = publisher.PosedObject;
            var path = PathOf(publisher);
            if (part == null || path == null) return;
            if (publisher is RerunTransformPublisher transforms && transforms.IncludeChildren) OfferTree(part, path);
            else Offer(path, part);
        }

        private void OfferTree(Transform part, string path)
        {
            if (!_above.Contains(path)) return;
            Offer(path, part);
            foreach (var child in ActiveFirst(part.Cast<Transform>()))
                OfferTree(child, RerunEntityPath.Child(path, child.name));
        }
    }
}
