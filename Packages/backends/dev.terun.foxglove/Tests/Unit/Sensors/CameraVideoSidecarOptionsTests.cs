// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using Foxglove.Schemas.Video;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class CameraVideoSidecarOptionsTests
    {
        [Fact]
        public void CameraVideoSidecarOptionsFactoryCreatesH264OptionsWithClampedBounds()
        {
            var options = CameraVideoSidecarOptionsFactory.CreateH264Options(
                ffmpegPath: null,
                width: 0,
                height: -4,
                frameRate: 0,
                bitrateKbps: -10,
                keyframeInterval: 0,
                maxInputQueue: 0,
                maxOutputQueue: 0);

            Assert.IsType<FfmpegH264EncoderOptions>(options);
            Assert.Equal(string.Empty, options.FfmpegPath);
            Assert.Equal(1, options.Width);
            Assert.Equal(1, options.Height);
            Assert.Equal(1, options.FrameRate);
            Assert.Equal(1, options.BitrateKbps);
            Assert.Equal(1, options.KeyframeInterval);
            Assert.Equal(1, options.MaxInputQueue);
            Assert.Equal(1, options.MaxOutputQueue);
        }
    }
}
