// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/TestHelpers/Fixtures
// Purpose: Source text fixture for Terun generation-model equivalence tests.

using System.Collections.Generic;
using Terun;
using Unity.FoxgloveSDK.Components;

namespace UnityEngine
{
    public struct Color
    {
        public float r;
        public float g;
        public float b;
        public float a;
    }

    public struct Vector2
    {
        public float x;
        public float y;
    }

    public struct Vector3
    {
        public float x;
        public float y;
        public float z;
    }

    public struct Quaternion
    {
        public float x;
        public float y;
        public float z;
        public float w;
    }
}

namespace Unity.FoxgloveSDK.Tests.Fixtures
{
    public partial class TerunGenerationModelFixture
    {
        public sealed class Nested
        {
            public int Value;
        }

        [Terun("/debug/value", Hz = 5f)]
        public float _value;

        [Terun("/debug/value", Policy = TerunPolicy.Change, Tolerance = 0.01f)]
        public float _valueMirror { get; set; }

#if TERUN_FIXTURE_EXTRA
        [Terun("/debug/extra", Hz = 0f)]
        public string _extra;

        [Terun("/debug/trigger", Policy = TerunPolicy.Trigger)]
        public int _trigger;

        [Terun("/debug/array", Policy = TerunPolicy.Change)]
        public float[] _samples;

        [Terun("/debug/list", Policy = TerunPolicy.Change)]
        public List<float> _sampleList;

        [Terun("/debug/nullable", Policy = TerunPolicy.Change)]
        public int? _optionalCount;

        // Nested custom payloads are intentionally not a valid Terun contract field after the
        // fail-fast diagnostics added for IL2CPP-safe generation.
        public Nested _nested;

        [Terun("/debug/vector", Policy = TerunPolicy.Change, Tolerance = 0.001f)]
        public UnityEngine.Vector3 _position;
#endif
    }
}
