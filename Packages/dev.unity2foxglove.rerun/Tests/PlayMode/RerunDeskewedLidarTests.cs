// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.Collections;
using UnityEngine.TestTools;

namespace Unity.FoxgloveSDK.Rerun.PlayModeTests
{
    public sealed class RerunDeskewedLidarTests
    {
        [UnityTest]
        public IEnumerator ReplaceOutputUsesScanEndWithoutNativeListener()
            => RerunSensorPlayModeTests.CaptureSensors(false, true, packed: true, providerOnly: true, replace: true);

        [UnityTest]
        public IEnumerator ReplaceOutputSharesDeskewedFrameWithNativeListener()
            => RerunSensorPlayModeTests.CaptureSensors(false, true, packed: true, replace: true);
    }
}
