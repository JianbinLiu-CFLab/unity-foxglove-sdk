// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Editor/AsmdefProbe
// Purpose: A script with [Terun] in an assembly definition that references no Editor assembly.

using Terun;
using UnityEngine;

namespace Unity.RerunSDK.Editor.Tests
{
    public sealed partial class TerunAsmdefProbe : MonoBehaviour
    {
        [Terun("probe/speed")] private float _speed = 1f;
    }
}
