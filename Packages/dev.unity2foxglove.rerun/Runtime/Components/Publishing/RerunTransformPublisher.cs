// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Publishing
// Purpose: Integrates managed Rerun logging with Unity runtime components.

using System;
using UnityEngine;

namespace Unity.RerunSDK.Unity
{
    /// <summary>
    /// Provides Rerun Transform Publisher support for Unity2Rerun.
    /// </summary>
    [AddComponentMenu("Rerun/Publishers/Rerun Transform Publisher")]
    public class RerunTransformPublisher : RerunPublisherBase
    {
        [SerializeField, Tooltip("Transform to publish. Leave empty to use this GameObject's transform.")]
        private Transform _target;

        public Transform Target
        {
            get => _target;
            set => _target = value;
        }

        protected override void PublishNowCore(RerunManager manager, string entityPath)
        {
            var t = _target != null ? _target : transform;
            manager.LogTransform(entityPath, t);
        }

        protected override GameObject ResolveDefaultEntityPathGameObject()
        {
            return ResolveTargetGameObject(_target, transform);
        }

        internal override GameObject ResolveDefaultEntityPathGameObjectForInspector(
            Func<string, UnityEngine.Object> objectRefReader,
            Func<string, int> enumIntReader)
        {
            var pendingTarget = objectRefReader != null ? objectRefReader("_target") as Transform : _target;
            return ResolveTargetGameObject(pendingTarget, transform);
        }

        private static GameObject ResolveTargetGameObject(Transform target, Transform self)
        {
            return (target != null ? target : self).gameObject;
        }
    }
}
