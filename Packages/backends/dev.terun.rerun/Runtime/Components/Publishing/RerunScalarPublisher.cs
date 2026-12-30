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
    /// Provides Rerun Scalar Publisher support for Unity2Rerun.
    /// </summary>
    [AddComponentMenu("Rerun/Publishers/Rerun Scalar Publisher")]
    public class RerunScalarPublisher : RerunPublisherBase
    {
        [SerializeField, Tooltip("Data source for the scalar value.")]
        private RerunScalarSource _source = RerunScalarSource.Fps;

        [SerializeField, Tooltip("Constant value when source is Constant.")]
        private double _constantValue;

        [SerializeField, Tooltip("Target Transform for position/rotation sources. Leave empty to use self.")]
        private Transform _target;

        public RerunScalarSource Source
        {
            get => _source;
            set => _source = value;
        }

        public double ConstantValue
        {
            get => _constantValue;
            set => _constantValue = value;
        }

        public Transform Target
        {
            get => _target;
            set => _target = value;
        }

        protected override void PublishNowCore(RerunManager manager, string entityPath)
        {
            var transformVal = GetTransformComponent();

            var value = RerunScalarSourceEvaluator.Evaluate(
                _source, _constantValue,
                Time.deltaTime, Time.unscaledDeltaTime,
                Time.realtimeSinceStartupAsDouble, Time.frameCount, transformVal);

            manager.LogScalar(entityPath, value);
        }

        protected override GameObject ResolveDefaultEntityPathGameObject()
        {
            return ResolveScalarTargetGameObject(_source, _target, gameObject);
        }

        internal override GameObject ResolveDefaultEntityPathGameObjectForInspector(
            Func<string, UnityEngine.Object> objectRefReader,
            Func<string, int> enumIntReader)
        {
            var pendingSource = enumIntReader != null ? (RerunScalarSource)enumIntReader("_source") : _source;
            var pendingTarget = objectRefReader != null ? objectRefReader("_target") as Transform : _target;
            return ResolveScalarTargetGameObject(pendingSource, pendingTarget, gameObject);
        }

        private static GameObject ResolveScalarTargetGameObject(
            RerunScalarSource source,
            Transform target,
            GameObject self)
        {
            if (RerunScalarSourceEvaluator.IsTransformSource(source) && target != null)
                return target.gameObject;

            return self;
        }

        private float GetTransformComponent()
        {
            var t = _target != null ? _target : transform;
            return _source switch
            {
                RerunScalarSource.TransformPositionX => t.position.x,
                RerunScalarSource.TransformPositionY => t.position.y,
                RerunScalarSource.TransformPositionZ => t.position.z,
                RerunScalarSource.TransformRotationEulerX => t.rotation.eulerAngles.x,
                RerunScalarSource.TransformRotationEulerY => t.rotation.eulerAngles.y,
                RerunScalarSource.TransformRotationEulerZ => t.rotation.eulerAngles.z,
                _ => 0f,
            };
        }
    }
}
