// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: CameraCompressedVideoBuilder empty ByteString reuse test.

using System.Linq;
using System;
using Foxglove.Schemas;
using Google.Protobuf;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class CompressedVideoBuilderTests
    {
        [Fact]
                public void CompressedVideoBuilderUsesSharedEmptyByteString()
                {
                    var nullPayload = CameraCompressedVideoBuilder.Create(1, "camera", null);
                    var emptyPayload = CameraCompressedVideoBuilder.Create(1, "camera", Array.Empty<byte>());

                    Assert.Same(ByteString.Empty, nullPayload.Data);
                    Assert.Same(ByteString.Empty, emptyPayload.Data);
                }
    }
}
