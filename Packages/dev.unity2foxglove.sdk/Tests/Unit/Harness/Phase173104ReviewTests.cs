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
            => new UnitPhase173102To109AndWorkflowContractsTests().Phase173103To107ReviewContractsHold();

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
            => new UnitPhase173102To109AndWorkflowContractsTests().Phase173103To107ReviewContractsHold();
    }
}
