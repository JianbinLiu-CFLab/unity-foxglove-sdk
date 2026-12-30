// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Replay
// Purpose: Draws recorded boxes that have no object in the scene.

using System;
using System.Collections.Generic;
using System.Linq;
using Unity.RerunSDK.IO.Rrd;
using UnityEngine;

namespace Unity.RerunSDK.Unity
{
    /// <summary>Boxes as wireframes, like in the Viewer. The objects exist only during the replay.</summary>
    internal sealed class RerunReplayBoxes : IDisposable
    {
        internal const int MaximumBoxes = 1000;

        // Unity adds this shader to every Player, unless a project removes it. The built-in and the universal render pipeline
        // draw it.
        private const string ShaderName = "Sprites/Default";

        private static readonly int ColorProperty = Shader.PropertyToID("_Color");

        private readonly List<Group> _groups;
        private readonly Stack<MeshRenderer> _unused = new Stack<MeshRenderer>();
        private readonly MaterialPropertyBlock _look = new MaterialPropertyBlock();
        private GameObject _root;
        private Mesh _mesh;
        private Material _material;
        private bool _hasWarned;

        internal RerunReplayBoxes(IEnumerable<int> entities) => _groups = entities.Select(entity => new Group(entity)).ToList();

        internal void Show(RrdReplayValues values, Pose[] poses)
        {
            // The first entities get their boxes first. All groups give back boxes before the others take them.
            var free = MaximumBoxes;
            foreach (var group in _groups)
            {
                var shape = new Shape(values, group.Entity);
                var count = Math.Min(shape.HalfSizes.Length / 3, free);
                free -= count;
                if (count < shape.HalfSizes.Length / 3) WarnOnce();
                group.HasChanged = count != group.Count || !shape.Equals(group.Shape);
                group.Shape = shape;
                group.Count = count;
                while (group.Boxes.Count > count) GiveBackLast(group.Boxes);
            }
            foreach (var group in _groups)
            {
                if (group.HasChanged) Build(group);
                if (group.Parent != null) group.Parent.SetPositionAndRotation(poses[group.Entity].position, poses[group.Entity].rotation);
            }
        }

        public void Dispose()
        {
            Remove(_root);
            Remove(_mesh);
            Remove(_material);
        }

        private void WarnOnce()
        {
            if (_hasWarned) return;
            _hasWarned = true;
            Debug.LogWarning($"[Rerun] The replay shows only {MaximumBoxes} boxes. Open the recording in the Viewer to see all of them.");
        }

        private void GiveBackLast(List<MeshRenderer> boxes)
        {
            var box = boxes[boxes.Count - 1];
            boxes.RemoveAt(boxes.Count - 1);
            if (box == null) return;
            box.gameObject.SetActive(false);
            _unused.Push(box);
        }

        private void Build(Group group)
        {
            var shape = group.Shape;
            while (group.Boxes.Count < group.Count) group.Boxes.Add(TakeBox(group));
            for (var i = 0; i < group.Boxes.Count; i++)
            {
                var box = group.Boxes[i];
                if (box == null) continue;
                box.transform.localPosition = 3 * i + 3 > shape.Centers.Length ? Vector3.zero : RerunCoordinateConverter.ToUnityPosition(shape.Centers, i);
                box.transform.localRotation = 4 * i + 4 > shape.Rotations.Length ? Quaternion.identity : RerunCoordinateConverter.ToUnityRotation(shape.Rotations, i);
                box.transform.localScale = new Vector3(shape.HalfSizes[3 * i], shape.HalfSizes[3 * i + 1], shape.HalfSizes[3 * i + 2]);
                _look.SetColor(ColorProperty, 4 * i + 4 > shape.Colors.Length ? Color.white
                    : new Color(shape.Colors[4 * i], shape.Colors[4 * i + 1], shape.Colors[4 * i + 2], shape.Colors[4 * i + 3]));
                box.SetPropertyBlock(_look);
            }
        }

        private MeshRenderer TakeBox(Group group)
        {
            if (_root == null)
            {
                _root = new GameObject("Rerun Replay Boxes");
                _mesh = NewWireframe();
                var shader = Shader.Find(ShaderName);
                if (shader != null) _material = new Material(shader);
            }
            if (group.Parent == null)
            {
                group.Parent = new GameObject("Boxes").transform;
                group.Parent.SetParent(_root.transform, false);
            }
            while (_unused.Count > 0)
            {
                var unused = _unused.Pop();
                if (unused == null) continue;
                unused.transform.SetParent(group.Parent, false);
                unused.gameObject.SetActive(true);
                return unused;
            }
            var box = new GameObject("Box", typeof(MeshFilter), typeof(MeshRenderer));
            box.transform.SetParent(group.Parent, false);
            box.GetComponent<MeshFilter>().sharedMesh = _mesh;
            var renderer = box.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = _material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return renderer;
        }

        /// <summary>The 12 edges of a box from -1 to 1.</summary>
        private static Mesh NewWireframe()
        {
            var corners = Enumerable.Range(0, 8).Select(i => new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1)).ToArray();
            var edges = Enumerable.Range(0, 8).SelectMany(from => new[] { 1, 2, 4 }
                .Where(axis => (from & axis) == 0).SelectMany(axis => new[] { from, from | axis })).ToArray();
            var mesh = new Mesh { vertices = corners };
            mesh.SetIndices(edges, MeshTopology.Lines, 0);
            return mesh;
        }

        private static void Remove(UnityEngine.Object created)
        {
            if (created == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(created);
            else UnityEngine.Object.DestroyImmediate(created);
        }

        private sealed class Group
        {
            internal Group(int entity) => Entity = entity;

            internal int Entity { get; }
            internal List<MeshRenderer> Boxes { get; } = new List<MeshRenderer>();
            internal Transform Parent { get; set; }
            internal Shape Shape { get; set; }

            /// <summary>The number of boxes that are shown.</summary>
            internal int Count { get; set; }
            internal bool HasChanged { get; set; }
        }

        /// <summary>The arrays change only when the recorded values change.</summary>
        private readonly struct Shape
        {
            internal Shape(RrdReplayValues values, int entity)
            {
                HalfSizes = values.NumbersOf(entity, RrdReplayColumn.BoxHalfSizes);
                Centers = values.NumbersOf(entity, RrdReplayColumn.BoxCenters);
                Rotations = values.NumbersOf(entity, RrdReplayColumn.BoxRotations);
                Colors = values.NumbersOf(entity, RrdReplayColumn.BoxColors);
            }

            internal float[] HalfSizes { get; }
            internal float[] Centers { get; }
            internal float[] Rotations { get; }
            internal float[] Colors { get; }

            internal bool Equals(Shape other)
                => HalfSizes == other.HalfSizes && Centers == other.Centers && Rotations == other.Rotations && Colors == other.Colors;
        }
    }
}
