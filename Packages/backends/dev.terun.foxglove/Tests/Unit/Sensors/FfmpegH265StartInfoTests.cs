// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: FfmpegH265EncoderOptions.CreateStartInfo validation tests.

using System;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class FfmpegH265StartInfoTests
    {
        [Fact]
                public void FfmpegH265CreateStartInfoStillEnforcesValidation()
                {
                    Assert.Throws<ArgumentException>(() => new Foxglove.Schemas.Video.FfmpegH265EncoderOptions
                    {
                        Preset = "invalid-preset"
                    }.CreateStartInfo());
                }
    }
}
