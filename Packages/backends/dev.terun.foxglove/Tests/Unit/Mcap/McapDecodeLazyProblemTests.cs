// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: CRC32 null rejection and lazy McapDecodedMessage.Problems behavior tests.

using System;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    [Trait("Domain", "Mcap")]
    public sealed class McapDecodeLazyProblemTests
    {
        [Fact]
                public void Crc32ByteArrayOverloadRejectsNull()
                {
                    Assert.Throws<ArgumentNullException>(() => Crc32Helper.Compute((byte[])null));
                }

        [Fact]
                public void McapDecodedMessageProblemsAreLazyUntilNeeded()
                {
                    var decoded = new McapDecodedMessage
                    {
                        Payload = McapDecodedPayload.Raw(Array.Empty<byte>())
                    };

                    Assert.Empty(decoded.Problems);
                    decoded.Problems.Add(new McapDecodeProblem { Code = "phase173-086" });
                    Assert.Single(decoded.Problems);
                }
    }
}
