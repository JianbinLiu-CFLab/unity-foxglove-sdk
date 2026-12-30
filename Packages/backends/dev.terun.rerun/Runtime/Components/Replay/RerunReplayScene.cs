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
        // Shared, so that two replays at the same time restore the state of the project and not the one of each other.
        private static readonly List<RerunReplayScene> OpenScenes = new List<RerunReplayScene>();
        private static List<MovedObject> _allObjects = new List<MovedObject>();
        private static SimulationMode _physicsBefore;
        private static readonly Dictionary<Transform, Place> PlacesBefore = new Dictionary<Transform, Place>();

        private readonly IReadOnlyList<RrdReplayEntity> _entities;
        private readonly Pose[] _poses;
        private readonly List<MovedObject> _objects;
        private readonly RerunReplayBoxes _boxes;
        private RrdReplayValues _values;

        internal RerunReplayScene(IReadOnlyList<RrdReplayEntity> entities, IEnumerable<RerunReplayTarget> chosenTargets)
        {
            _entities = entities;
            _poses = new Pose[entities.Count];
            var withPose = Enumerable.Range(0, entities.Count).Where(entity => entities[entity].HasPose).ToList();
            var targets = RerunReplayTargets.Find(withPose.Select(entity => entities[entity].Path), chosenTargets);
            // Box publishers can be on any object, not only on the one that they show.
            var boxPublishers = UnityEngine.Object.FindObjectsByType<RerunBoxPublisher>(FindObjectsInactive.Include, FindObjectsSortMode.InstanceID)
                .ToLookup(box => (box.PosedObject, RerunReplayTargets.PathOf(box)));
            _objects = withPose.Where(entity => targets.ContainsKey(entities[entity].Path))
                .Select(entity => (Entity: entity, Object: targets[entities[entity].Path]))
                .Select(pair => (pair.Entity, pair.Object, Box: boxPublishers[(pair.Object, entities[pair.Entity].Path)].FirstOrDefault()))
                .GroupBy(part => part.Object, part => (part.Entity, part.Box))
                .Select(parts => new MovedObject(this, parts.Key, parts.ToList())).ToList();
            MissingPaths = withPose.Select(entity => entities[entity].Path).Where(path => !targets.ContainsKey(path)).ToList();
            _boxes = new RerunReplayBoxes(Enumerable.Range(0, entities.Count)
                .Where(entity => entities[entity].HasBoxes && !targets.ContainsKey(entities[entity].Path)).ToList());
            if (OpenScenes.Count == 0) _physicsBefore = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;
            OpenScenes.Add(this);
            SortObjects();
        }

        internal int ObjectCount => _objects.Count;

        /// <summary>Entities with a pose, but without an object in the scene.</summary>
        internal IReadOnlyList<string> MissingPaths { get; }

        /// <summary>
        /// Moves the objects of all replays again, because a parent of another replay takes the objects of this one along.
        /// </summary>
        internal void Show(RrdReplayValues values)
        {
            _values = values;
            // Like in the Viewer, the pose of an entity is relative to the entity above.
            for (var i = 0; i < _poses.Length; i++)
            {
                _poses[i] = PoseIn(values, i);
                var parent = _entities[i].Parent;
                if (parent >= 0) _poses[i] = _poses[i].GetTransformedBy(_poses[parent]);
            }
            foreach (var moved in _allObjects) moved.Show();
            _boxes.Show(values, _poses);
        }

        public void Dispose()
        {
            foreach (var moved in _objects) moved.Release();
            _boxes.Dispose();
            OpenScenes.Remove(this);
            SortObjects();
            if (OpenScenes.Count == 0) Physics.simulationMode = _physicsBefore;
        }

        /// <summary>An object takes its children along, so it moves before them.</summary>
        private static void SortObjects()
            => _allObjects = OpenScenes.SelectMany(scene => scene._objects).OrderBy(moved => moved.Depth).ToList();

        private static Pose PoseIn(RrdReplayValues values, int entity)
        {
            var position = values.NumbersOf(entity, RrdReplayColumn.Translation);
            var rotation = values.NumbersOf(entity, RrdReplayColumn.Rotation);
            return new Pose(
                position.Length < 3 ? Vector3.zero : RerunCoordinateConverter.ToUnityPosition(position, 0),
                rotation.Length < 4 ? Quaternion.identity : RerunCoordinateConverter.ToUnityRotation(rotation, 0));
        }

        /// <summary>Where an object was before the first replay moved it.</summary>
        private sealed class Place
        {
            private readonly Vector3 _position;
            private readonly Quaternion _rotation;

            internal Place(Transform part)
            {
                part.GetLocalPositionAndRotation(out _position, out _rotation);
                Scale = part.localScale;
            }

            internal Vector3 Scale { get; }

            /// <summary>The number of replays that move the object.</summary>
            internal int Users { get; set; }

            internal void PutBack(Transform part)
            {
                part.SetLocalPositionAndRotation(_position, _rotation);
                part.localScale = Scale;
            }
        }

        /// <summary>An object with all entities that it shows. Several entities can have the same object.</summary>
        private sealed class MovedObject
        {
            private readonly RerunReplayScene _scene;
            private readonly Transform _object;
            private readonly List<(int Entity, RerunBoxPublisher Box)> _parts;
            private readonly Place _before;

            internal MovedObject(RerunReplayScene scene, Transform target, List<(int Entity, RerunBoxPublisher Box)> parts)
            {
                _scene = scene;
                _object = target;
                _parts = parts;
                if (!PlacesBefore.TryGetValue(target, out _before)) PlacesBefore.Add(target, _before = new Place(target));
                _before.Users++;
                for (var above = target.parent; above != null; above = above.parent) Depth++;
            }

            internal int Depth { get; }

            internal void Show()
            {
                // The object can be destroyed at any time.
                var values = _scene._values;
                if (_object == null || values == null) return;
                _before.PutBack(_object);
                // Publishers of one object can have different rates, so the newest pose counts.
                RrdRowAge? newest = null;
                var pose = default(Pose);
                foreach (var (entity, _) in _parts)
                {
                    if (!(values.PoseAgeOf(entity) is RrdRowAge age) || (newest != null && age.CompareTo(newest.Value) <= 0)) continue;
                    newest = age;
                    pose = _scene._poses[entity];
                }
                if (newest != null) _object.SetPositionAndRotation(pose.position, pose.rotation);
                // Below a stretched object, the size depends on the rotation.
                foreach (var (entity, box) in _parts)
                    if (box != null) ShowSize(box, values.NumbersOf(entity, RrdReplayColumn.BoxHalfSizes));
            }

            internal void Release()
            {
                if (--_before.Users > 0) return;
                PlacesBefore.Remove(_object);
                if (_object != null) _before.PutBack(_object);
            }

            private void ShowSize(RerunBoxPublisher box, float[] halfSizes)
            {
                if (halfSizes.Length != 3) return;
                _object.localScale = _before.Scale;
                var size = Vector3.Scale(box.Size, _object.lossyScale);
                var scale = _before.Scale;
                for (var axis = 0; axis < 3; axis++)
                    if (size[axis] != 0) scale[axis] *= 2 * halfSizes[axis] / Mathf.Abs(size[axis]);
                _object.localScale = scale;
            }
        }
    }
}
