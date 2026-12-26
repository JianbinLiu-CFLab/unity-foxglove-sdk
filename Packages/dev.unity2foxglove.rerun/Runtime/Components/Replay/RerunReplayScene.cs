// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Replay
// Purpose: Puts objects of the scene at their recorded poses.

using System;
using System.Collections.Generic;
using System.Linq;
using Unity.RerunSDK.IO.Rrd;
using Unity.RerunSDK.Unity.Publishers;
using UnityEngine;

namespace Unity.RerunSDK.Unity
{
    /// <summary>
    /// Shows the values of a replay. Physics stands still meanwhile, because it would move the objects too. Dispose puts
    /// everything back.
    /// </summary>
    internal sealed class RerunReplayScene : IDisposable
    {
        // Shared, so that two replays at the same time restore the mode of the project and not the one of each other.
        private static int _openScenes;
        private static SimulationMode _physicsBefore;

        private readonly IReadOnlyList<RrdReplayEntity> _entities;
        private readonly Pose[] _poses;
        private readonly List<MovedObject> _objects = new List<MovedObject>();
        private readonly RerunReplayBoxes _boxes;

        internal RerunReplayScene(IReadOnlyList<RrdReplayEntity> entities, IEnumerable<RerunReplayTarget> chosenTargets)
        {
            _entities = entities;
            _poses = new Pose[entities.Count];
            var withPose = Enumerable.Range(0, entities.Count).Where(entity => entities[entity].HasPose).ToList();
            var targets = RerunReplayTargets.Find(withPose.Select(entity => entities[entity].Path), chosenTargets);
            // Box publishers can be on any object, not only on the one that they show.
            var boxPublishers = UnityEngine.Object.FindObjectsByType<RerunBoxPublisher>(FindObjectsInactive.Include, FindObjectsSortMode.InstanceID)
                .ToLookup(box => (box.PosedObject, RerunReplayTargets.PathOf(box)));
            foreach (var entity in withPose)
                if (targets.TryGetValue(entities[entity].Path, out var target))
                    _objects.Add(new MovedObject(entity, target, boxPublishers[(target, entities[entity].Path)].FirstOrDefault()));

            // An object takes its children along, so it moves before them.
            _objects.Sort((a, b) => a.Depth.CompareTo(b.Depth));
            MissingPaths = withPose.Select(entity => entities[entity].Path).Where(path => !targets.ContainsKey(path)).ToList();
            _boxes = new RerunReplayBoxes(Enumerable.Range(0, entities.Count)
                .Where(entity => entities[entity].HasBoxes && !targets.ContainsKey(entities[entity].Path)).ToList());
            if (_openScenes++ == 0) _physicsBefore = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;
        }

        internal int ObjectCount => _objects.Count;

        /// <summary>Entities with a pose, but without an object in the scene.</summary>
        internal IReadOnlyList<string> MissingPaths { get; }

        internal void Show(RrdReplayValues values)
        {
            // Like in the Viewer, the pose of an entity is relative to the entity above.
            for (var i = 0; i < _poses.Length; i++)
            {
                _poses[i] = PoseIn(values, i);
                var parent = _entities[i].Parent;
                if (parent >= 0) _poses[i] = _poses[i].GetTransformedBy(_poses[parent]);
            }
            foreach (var moved in _objects) moved.Show(values, _poses[moved.Entity]);
            _boxes.Show(values, _poses);
        }

        public void Dispose()
        {
            foreach (var moved in _objects) moved.PutBack();
            _boxes.Dispose();
            if (--_openScenes == 0) Physics.simulationMode = _physicsBefore;
        }

        private static Pose PoseIn(RrdReplayValues values, int entity)
        {
            var position = values.NumbersOf(entity, RrdReplayColumn.Translation);
            var rotation = values.NumbersOf(entity, RrdReplayColumn.Rotation);
            return new Pose(
                position.Length < 3 ? Vector3.zero : RerunCoordinateConverter.ToUnityPosition(position, 0),
                rotation.Length < 4 ? Quaternion.identity : RerunCoordinateConverter.ToUnityRotation(rotation, 0));
        }

        private sealed class MovedObject
        {
            private readonly Transform _object;
            private readonly Vector3 _position;
            private readonly Quaternion _rotation;
            private readonly Vector3 _scale;
            private readonly RerunBoxPublisher _box;

            internal MovedObject(int entity, Transform target, RerunBoxPublisher box)
            {
                Entity = entity;
                _object = target;
                target.GetLocalPositionAndRotation(out _position, out _rotation);
                _scale = target.localScale;
                for (var above = target.parent; above != null; above = above.parent) Depth++;
                _box = box;
            }

            internal int Entity { get; }
            internal int Depth { get; }

            internal void Show(RrdReplayValues values, Pose pose)
            {
                // The object can be destroyed at any time.
                if (_object == null) return;
                PutBack();
                if (_box != null) ShowSize(values.NumbersOf(Entity, RrdReplayColumn.BoxHalfSizes));
                if (values.NumbersOf(Entity, RrdReplayColumn.Translation).Length > 0 || values.NumbersOf(Entity, RrdReplayColumn.Rotation).Length > 0)
                    _object.SetPositionAndRotation(pose.position, pose.rotation);
            }

            internal void PutBack()
            {
                if (_object == null) return;
                _object.SetLocalPositionAndRotation(_position, _rotation);
                _object.localScale = _scale;
            }

            private void ShowSize(float[] halfSizes)
            {
                if (halfSizes.Length != 3) return;
                var size = Vector3.Scale(_box.Size, _object.lossyScale);
                var scale = _scale;
                for (var axis = 0; axis < 3; axis++)
                    if (size[axis] != 0) scale[axis] *= 2 * halfSizes[axis] / Mathf.Abs(size[axis]);
                _object.localScale = scale;
            }
        }
    }
}
