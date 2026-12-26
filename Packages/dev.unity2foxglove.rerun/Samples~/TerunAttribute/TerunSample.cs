// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Samples~/TerunAttribute
// Purpose: Records a pose, a text, a number and the pose of another object without calling RerunManager.

using Unity.RerunSDK.Unity;
using UnityEngine;

namespace Unity.RerunSDK.Samples
{
    /// <summary>Add this to a visible object, for example a cube.</summary>
    [Terun("world/terun_cube", Hz = 30f)]
    public partial class TerunSample : MonoBehaviour
    {
        [Terun("logs/terun", Hz = 1f)]
        private string _status = "hello";

        [Terun("metrics/terun_fps")]
        private float _fps;

        [Tooltip("Another object to record. It can stay empty.")]
        [SerializeField, Terun("world/terun_target")]
        private Transform _target;

        private void Update()
        {
            _fps = Time.deltaTime > 0f ? 1f / Time.deltaTime : 0f;
            _status = $"frame {Time.frameCount}";
        }
    }
}
