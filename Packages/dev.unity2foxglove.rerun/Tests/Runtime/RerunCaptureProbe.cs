// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Packages/dev.unity2foxglove.rerun/Tests/Runtime
// Purpose: Exercises the installed FoxRun source generator with a side-effecting getter.

using Unity.FoxgloveSDK.Components;
using UnityEngine;

namespace Unity.FoxgloveSDK.Rerun.Tests
{
    public sealed partial class RerunCaptureProbe : MonoBehaviour
    {
        private int _readCount;
        public int Reads => _readCount;

        [FoxRun("/test/capture", Policy = FoxRunPolicy.Trigger, Encoding = FoxRunEncoding.JSON)]
        private int CaptureValue => ++_readCount;

        [FoxRun("/test/slow", Hz = 0.01f, Encoding = FoxRunEncoding.JSON)]
        private int SlowValue => ++SlowReads;

        public int SlowReads { get; private set; }
    }
}
