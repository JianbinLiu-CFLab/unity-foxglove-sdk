// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Unity.FoxgloveSDK.Schemas.Camera;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "173-104")]
    public sealed class Phase173104ReviewTests
    {
        [Fact]
        public void CameraReadbackTimingKeepsSlotIndexBounded()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraReadbackTiming.cs");

            Assert.DoesNotContain("_nextSlot++ % _requestKeys.Length", source, StringComparison.Ordinal);
        }

        [Fact]
        public void CameraDtosRejectAmbiguousDimensionsAndExposeBoolEndianness()
        {
            var k = new double[9];
            var r = new double[9];
            var p = new double[12];

            Assert.Throws<ArgumentOutOfRangeException>(
                () => new SensorCameraInfoFrame(0UL, "camera", 0, 1, "plumb_bob", Array.Empty<double>(), k, r, p));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new SensorCameraInfoFrame(0UL, "camera", 1, 0, "plumb_bob", Array.Empty<double>(), k, r, p));

            var frame = new SensorRawImageFrame(0UL, "camera", 1, 1, new byte[3], "rgb8", true);
            Assert.Equal((byte)1, frame.IsBigendian);
        }

        [Fact]
        public void DocumentationAndPythonLoaderAvoidStaleContracts()
        {
            var docs = TestSources.Text("Packages/dev.unity2foxglove.sdk/Documentation~/en/05_Verifying_Basic_Visualization.md");

            Assert.Contains("ws://127.0.0.1:<configured port>", docs, StringComparison.Ordinal);
            Assert.Contains("The default port is `8765`.", docs, StringComparison.Ordinal);
        }
    }
}
