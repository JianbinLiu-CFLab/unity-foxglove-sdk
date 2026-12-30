// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2Bridge.Tests/Unit/Schemas
// Purpose: Byte-level, growth, and budget enforcement tests for Ros2CdrWriter.

using System;
using System.Linq;
using Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Schemas
{
    [Trait("Domain", "Schemas")]
    public sealed class Ros2CdrWriterTests
    {
        [Fact]
        public void CdrWriterEncodesScalarsStringsAndSpanBytesWithoutExtraPadding()
        {
            var scalarWriter = new Ros2CdrWriter();
            scalarWriter.WriteUInt8(0x7f);
            scalarWriter.WriteUInt32(0x01020304);
            Assert.True(scalarWriter.ToArray().SequenceEqual(new byte[]
            {
                0x00, 0x01, 0x00, 0x00,
                0x7f, 0x00, 0x00, 0x00,
                0x04, 0x03, 0x02, 0x01
            }));

            var stringWriter = new Ros2CdrWriter();
            stringWriter.WriteString("A");
            Assert.True(stringWriter.ToArray().SequenceEqual(new byte[]
            {
                0x00, 0x01, 0x00, 0x00,
                0x02, 0x00, 0x00, 0x00,
                0x41, 0x00
            }));

            var byteWriter = new Ros2CdrWriter();
            byteWriter.WriteByteArray(new byte[] { 0x01, 0x02, 0x03 }.AsSpan());
            Assert.True(byteWriter.ToArray().SequenceEqual(new byte[]
            {
                0x00, 0x01, 0x00, 0x00,
                0x03, 0x00, 0x00, 0x00,
                0x01, 0x02, 0x03
            }));
        }

        [Fact]
        public void CdrWriterGrowthAndBudgetExceededFailClosed()
        {
            var writer = new Ros2CdrWriter(capacityBytes: 4, maximumBytes: 12);
            writer.WriteByteArray(new byte[] { 10, 20, 30, 40 }.AsSpan());
            Assert.Equal(12, writer.Position);
            Assert.Equal(new byte[] { 0, 1, 0, 0, 4, 0, 0, 0, 10, 20, 30, 40 }, writer.ToArray());

            Assert.Throws<Ros2CdrWriterBudgetExceededException>(() => writer.WriteUInt8(1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new Ros2CdrWriter(capacityBytes: 4, maximumBytes: 3));
            Assert.Throws<ArgumentOutOfRangeException>(() => new Ros2CdrWriter(capacityBytes: 16, maximumBytes: 8));
        }
    }
}
