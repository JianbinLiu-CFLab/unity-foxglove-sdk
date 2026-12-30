// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using System.IO;
using Unity.FoxgloveSDK.Core;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    public sealed partial class ExternalReplayCursorProgressTests
    {
        [Fact]
        public void ExplicitForwardCursorSeekAppliesLatestSceneSample()
        {
            var path = WriteSceneDispatchRecording();
            try
            {
                using var runtime = OpenReplayCursorRuntime(path);
                var lease = new ReplayCursorGenerationLease();
                var scenePayloads = new List<byte>();
                runtime.OnReplayMessageContext += context => scenePayloads.Add(context.Payload[0]);

                AdmitReplayCursor(runtime, lease, 1, ReplayStartNs + 1, didSeek: false);
                runtime.Tick();
                Assert.Equal(new byte[] { 1 }, scenePayloads);

                AdmitReplayCursor(runtime, lease, 2, CursorTargetNs, didSeek: true);
                runtime.Tick();
                Assert.Equal(new byte[] { 1, 3 }, scenePayloads);
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
