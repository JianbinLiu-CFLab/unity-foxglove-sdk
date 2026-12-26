// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Publishing
// Purpose: Publishes an object as a box.

using System;
using Unity.RerunSDK.Unity;
using UnityEngine;

namespace Unity.RerunSDK.Unity.Publishers
{
    /// <summary>
    /// Publishes a box around the origin of an object, together with the pose of the object if no transform publisher
    /// writes it.
    /// </summary>
    [AddComponentMenu("Rerun/Publishers/Rerun Box Publisher")]
    public class RerunBoxPublisher : RerunPublisherBase
    {
        [SerializeField, Tooltip("Object to show as a box. Leave empty to use this GameObject.")]
        private Transform _target;

        [SerializeField, Tooltip("Edge lengths before the scale of the object. A Unity cube has the size 1, 1, 1.")]
        private Vector3 _size = Vector3.one;

        [SerializeField, Tooltip("Box color.")]
        private Color _color = new Color(0.2f, 0.8f, 1f, 1f);

        internal override Transform PosedObject => _target != null ? _target : transform;

        public Transform Target
        {
            get => _target;
            set => _target = value;
        }

        /// <summary>Edge lengths before the scale of the object.</summary>
        public Vector3 Size
        {
            get => _size;
            set => _size = value;
        }

        public Color Color
        {
            get => _color;
            set => _color = value;
        }

        protected override void PublishNowCore(RerunManager manager, string entityPath)
        {
            var target = PosedObject;
            RerunPublishedPoses.WriteIfMissing(manager, entityPath, target);
            manager.LogBox3D(entityPath, Vector3.zero, Vector3.Scale(_size, target.lossyScale) * 0.5f,
                Quaternion.identity, _color);
        }

        protected override GameObject ResolveDefaultEntityPathGameObject()
            => _target != null ? _target.gameObject : gameObject;

        internal override GameObject ResolveDefaultEntityPathGameObjectForInspector(
            Func<string, UnityEngine.Object> objectRefReader,
            Func<string, int> enumIntReader)
        {
            var pendingTarget = objectRefReader != null ? objectRefReader("_target") as Transform : _target;
            return pendingTarget != null ? pendingTarget.gameObject : gameObject;
        }
    }
}
