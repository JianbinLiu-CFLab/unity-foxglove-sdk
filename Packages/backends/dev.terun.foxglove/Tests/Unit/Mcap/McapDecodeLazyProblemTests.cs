// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: CRC32 null rejection and lazy McapDecodedMessage.Problems behavior tests.

using System;
using System.Reflection;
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

            var backingField = typeof(McapDecodedMessage).GetField("_problems", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(backingField);
            Assert.Null(backingField.GetValue(decoded));
            Assert.False(decoded.IsDecoded);
            Assert.Null(backingField.GetValue(decoded));

            Assert.Empty(decoded.Problems);
            Assert.NotNull(backingField.GetValue(decoded));
            decoded.Problems.Add(new McapDecodeProblem { Code = "lazy-decode" });
            Assert.Single(decoded.Problems);
        }
    }
}
