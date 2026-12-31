// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class CameraHealthPolicyTests
    {
        [Fact]
        public void CameraHealthPolicyStillTreatsZeroReadbackLimitAsQueuePressure()
        {
            var result = CameraPipelineHealthPolicy.Evaluate(new CameraPipelineHealthInput
            {
                Mode = CameraPipelineHealthMode.Balanced,
                PendingReadbacks = 1,
                MaxPendingReadbacks = 0,
                MaxEncodeQueueDepth = 2,
                MaxCompletedQueueDepth = 2,
                MaxVideoOutputQueueDepth = 1,
                Width = 640,
                Height = 480
            });

            Assert.False(result.AllowCapture);
            Assert.Equal(CameraPipelineHealthSkipReason.ReadbackQueueFull, result.SkipReason);
        }
    }
}
