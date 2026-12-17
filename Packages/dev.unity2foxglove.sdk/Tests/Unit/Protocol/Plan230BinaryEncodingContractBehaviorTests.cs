using System;
using Unity.FoxgloveSDK.Protocol;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Protocol
{
    public sealed class Plan230BinaryEncodingContractBehaviorTests
    {
        [Fact]
        public void MessageDataWritesWireHeaderAndPayloadAtOffset()
        {
            var destination = new byte[20];
            Array.Fill(destination, (byte)0xCC);
            BinaryEncoding.EncodeServerMessageData(destination, 2, 0x10203040, 0x0102030405060708UL, new byte[] { 0xA1, 0xB2 });

            Assert.Equal(ServerOpcode.MessageData, destination[2]);
            Assert.Equal(new byte[] { 0x40, 0x30, 0x20, 0x10 }, new[] { destination[3], destination[4], destination[5], destination[6] });
            Assert.Equal(new byte[] { 0x08, 0x07, 0x06, 0x05, 0x04, 0x03, 0x02, 0x01 }, new[] { destination[7], destination[8], destination[9], destination[10], destination[11], destination[12], destination[13], destination[14] });
            Assert.Equal(0xA1, destination[15]);
            Assert.Equal(0xB2, destination[16]);
            Assert.Equal(0xCC, destination[0]);
            Assert.Equal(0xCC, destination[19]);
        }

        [Fact]
        public void TimeFrameWritesOpcodeAndLittleEndianTimestampAtOffset()
        {
            var destination = new byte[12];
            Array.Fill(destination, (byte)0xCC);
            BinaryEncoding.EncodeTime(destination, 1, 0x8877665544332211UL);

            Assert.Equal(ServerOpcode.Time, destination[1]);
            Assert.Equal(new byte[] { 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88 }, new[] { destination[2], destination[3], destination[4], destination[5], destination[6], destination[7], destination[8], destination[9] });
            Assert.Equal(0xCC, destination[0]);
            Assert.Equal(0xCC, destination[10]);
        }

        [Fact]
        public void BufferBoundsRejectShortMessageFrameWithoutPartialWrite()
        {
            var destination = new byte[16];
            Array.Fill(destination, (byte)0xCC);

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                BinaryEncoding.EncodeServerMessageData(destination, 4, 7, 9, new byte[] { 1, 2, 3, 4 }));
            Assert.All(destination, value => Assert.Equal(0xCC, value));
        }

        [Fact]
        public void BufferBoundsRejectShortTimeFrameWithoutPartialWrite()
        {
            var destination = new byte[9];
            Array.Fill(destination, (byte)0xCC);

            Assert.Throws<ArgumentOutOfRangeException>(() => BinaryEncoding.EncodeTime(destination, 1, 5));
            Assert.All(destination, value => Assert.Equal(0xCC, value));
        }

        [Fact]
        public void MessageDataFrameLengthRejectsNegativeAndOverflowPayloads()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => BinaryEncoding.GetServerMessageDataFrameLength(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => BinaryEncoding.GetServerMessageDataFrameLength(int.MaxValue));
            Assert.Equal(15, BinaryEncoding.GetServerMessageDataFrameLength(2));
        }

        [Fact]
        public void MessageDataRoundTripPreservesIdentityAndPayload()
        {
            var frame = BinaryEncoding.EncodeServerMessageData(0xAABBCCDD, 0x1122334455667788UL, new byte[] { 3, 5, 8 });

            Assert.True(BinaryEncoding.TryDecodeServerMessageData(frame, out var subscriptionId, out var logTimeNs, out var payload));
            Assert.Equal(0xAABBCCDDu, subscriptionId);
            Assert.Equal(0x1122334455667788UL, logTimeNs);
            Assert.Equal(new byte[] { 3, 5, 8 }, payload);
        }

        [Fact]
        public void NullMessagePayloadProducesHeaderOnlyFrame()
        {
            var frame = BinaryEncoding.EncodeServerMessageData(4, 5, null);

            Assert.Equal(BinaryEncoding.ServerMessageDataHeaderLength, frame.Length);
            Assert.True(BinaryEncoding.TryDecodeServerMessageData(frame, out _, out _, out var payload));
            Assert.Empty(payload);
        }
    }
}
