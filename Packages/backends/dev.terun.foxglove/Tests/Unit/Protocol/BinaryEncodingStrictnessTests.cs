// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Unity.FoxgloveSDK.Protocol;
using Xunit;
using System.Diagnostics;
using Newtonsoft.Json.Linq;
using System.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;

namespace Unity.FoxgloveSDK.UnitTests
{
    [Trait("Phase", "187")]
    [Trait("Domain", "Protocol")]
    public sealed class BinaryEncodingStrictnessTests
    {
        [Fact]
        public void ServiceEncodingRejectsMalformedUtf8()
        {
            AssertServiceEncodingRejected(new byte[] { 0xff });
            AssertServiceEncodingRejected(new byte[] { 0x80 });
            AssertServiceEncodingRejected(new byte[] { 0xc0, 0xaf });

            var valid = Encoding.UTF8.GetBytes("编码");
            var frame = BuildServiceRequest(valid);
            Assert.True(BinaryEncoding.TryDecodeClientServiceCallRequest(
                frame, out _, out _, out var encoding, out var payload));
            Assert.Equal("编码", encoding);
            Assert.Empty(payload);
        }

        [Fact]
        public void PlaybackRequestIdRejectsMalformedUtf8AndTrailingBytes()
        {
            AssertPlaybackRequestIdRejected(new byte[] { 0xff });
            AssertPlaybackRequestIdRejected(new byte[] { 0x80 });
            AssertPlaybackRequestIdRejected(new byte[] { 0xc0, 0xaf });

            var valid = Encoding.UTF8.GetBytes("播放");
            Assert.False(TryDecodePlayback(BuildPlaybackRequest(valid, trailingByteCount: 1), out _));

            var boundary = Encoding.UTF8.GetBytes(new string('é', 128));
            Assert.Equal(BinaryEncoding.MaxPlaybackRequestIdBytes, boundary.Length);
            Assert.True(TryDecodePlayback(BuildPlaybackRequest(boundary), out var requestId));
            Assert.Equal(new string('é', 128), requestId);
        }

        [Fact]
        public void AcceptedSubprotocolsCannotBeMutatedThroughThePublicSurface()
        {
            var accepted = Assert.IsAssignableFrom<IList<string>>(Subprotocol.Accepted);
            var original = accepted[0];
            try
            {
                Assert.Throws<NotSupportedException>(() => accepted[0] = "phase187-mutated");
            }
            finally
            {
                if (!string.Equals(accepted[0], original, StringComparison.Ordinal))
                    accepted[0] = original;
            }

            Assert.Equal(Subprotocol.SdkV1, accepted[0]);
            Assert.Equal(Subprotocol.WebSocketV1, accepted[1]);
        }

        [Fact]
        public void CustomServiceEncodingsDoNotCreateAnUnboundedStaticCache()
        {
            Assert.DoesNotContain(
                typeof(BinaryEncoding).GetFields(BindingFlags.Static | BindingFlags.NonPublic),
                field => field.FieldType.IsGenericType
                         && field.FieldType.GetGenericTypeDefinition() == typeof(ConcurrentDictionary<,>));

            for (var i = 0; i < 32; i++)
            {
                var encoding = "phase187-custom-" + i;
                var frame = BinaryEncoding.EncodeServerServiceCallResponse(1, 2, encoding, Array.Empty<byte>());
                var length = checked((int)BinaryEncoding.ReadU32LE(frame, 9));
                Assert.Equal(encoding, Encoding.UTF8.GetString(frame, 13, length));
            }
        }

        [Fact]
        public void CachedRos1ServiceEncodingPreservesWireBytes()
        {
            var response = BinaryEncoding.EncodeServerServiceCallResponse(1, 2, "ros1", new byte[] { 3 });

            Assert.Equal(4u, BinaryEncoding.ReadU32LE(response, 9));
            Assert.Equal(Encoding.UTF8.GetBytes("ros1"), response.AsSpan(13, 4).ToArray());
            Assert.Equal(3, response[17]);
        }

        [Fact]
        public void DataTimestampNormalizesOverflowRegardlessOfFieldOrInitializerOrder()
        {
            var normal = Newtonsoft.Json.JsonConvert.DeserializeObject<DataTimestamp>("{\"sec\":5,\"nsec\":1500000000}");
            var reversed = Newtonsoft.Json.JsonConvert.DeserializeObject<DataTimestamp>("{\"nsec\":1500000000,\"sec\":5}");
            var initialized = new DataTimestamp { Nsec = 1_500_000_000U, Sec = 5UL };

            Assert.Equal((6UL, 500_000_000U), (normal.Sec, normal.Nsec));
            Assert.Equal((6UL, 500_000_000U), (reversed.Sec, reversed.Nsec));
            Assert.Equal((6UL, 500_000_000U), (initialized.Sec, initialized.Nsec));
        }

        [Fact]
        public void PlaybackEncodingAndAssetResponseEnforceProtocolBoundsAndVisibility()
        {
            var oversizedRequest = new byte[19];
            oversizedRequest[0] = ClientOpcode.PlaybackControlRequest;
            BinaryEncoding.WriteF32LE(oversizedRequest, 2, 1f);
            BinaryEncoding.WriteU32LE(oversizedRequest, 15, uint.MaxValue);
            Assert.False(BinaryEncoding.TryDecodePlaybackControlRequest(oversizedRequest, out _, out _, out _, out _, out var requestId));
            Assert.Null(requestId);

            var atCap = new string('a', BinaryEncoding.MaxPlaybackRequestIdBytes);
            var encoded = BinaryEncoding.EncodePlaybackState(0, 123UL, 1f, false, atCap);
            Assert.Equal((uint)BinaryEncoding.MaxPlaybackRequestIdBytes, BinaryEncoding.ReadU32LE(encoded, 15));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                BinaryEncoding.EncodePlaybackState(0, 123UL, 1f, false, new string('b', BinaryEncoding.MaxPlaybackRequestIdBytes + 1)));

            var asset = BinaryEncoding.EncodeFetchAssetResponseSuccess(42U, new byte[] { 1, 2, 3 });
            Assert.Equal(0U, BinaryEncoding.ReadU32LE(asset, 6));

            var decoder = typeof(BinaryEncoding).GetMethod(nameof(BinaryEncoding.TryDecodeServerMessageData), BindingFlags.Public | BindingFlags.Static);
            var browsable = Assert.Single(decoder.GetCustomAttributes(typeof(System.ComponentModel.EditorBrowsableAttribute), inherit: false));
            Assert.Equal(System.ComponentModel.EditorBrowsableState.Never, ((System.ComponentModel.EditorBrowsableAttribute)browsable).State);
        }

        [Fact]
        public void DataTimestampNanosecondOverflowLeavesThePreviousStateIntact()
        {
            var timestamp = new DataTimestamp { Sec = ulong.MaxValue, Nsec = 0 };

            Assert.Throws<ArgumentOutOfRangeException>(() => timestamp.Nsec = 1_000_000_000U);

            Assert.Equal(ulong.MaxValue, timestamp.Sec);
            Assert.Equal(0U, timestamp.Nsec);
        }

        [Fact]
        public void ServerMessageFrameLengthRejectsIntegerOverflow()
        {
            var maximumPayload = int.MaxValue - BinaryEncoding.ServerMessageDataHeaderLength;

            Assert.Equal(int.MaxValue, BinaryEncoding.GetServerMessageDataFrameLength(maximumPayload));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                BinaryEncoding.GetServerMessageDataFrameLength(maximumPayload + 1));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                BinaryEncoding.GetServerMessageDataFrameLength(int.MaxValue));
        }

        [Fact]
        public void ServerServiceCallResponseFrameLengthRejectsIntegerOverflow()
        {
            var maximumPayload = int.MaxValue - BinaryEncoding.ServerServiceCallResponseHeaderLength;

            Assert.Equal(
                int.MaxValue,
                BinaryEncoding.GetServerServiceCallResponseFrameLength(0, maximumPayload));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                BinaryEncoding.GetServerServiceCallResponseFrameLength(1, maximumPayload));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                BinaryEncoding.GetServerServiceCallResponseFrameLength(-1, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                BinaryEncoding.GetServerServiceCallResponseFrameLength(0, -1));
        }

        private static void AssertServiceEncodingRejected(byte[] encoding)
        {
            Assert.False(BinaryEncoding.TryDecodeClientServiceCallRequest(
                BuildServiceRequest(encoding), out _, out _, out _, out _));
        }

        private static void AssertPlaybackRequestIdRejected(byte[] requestId)
        {
            Assert.False(TryDecodePlayback(BuildPlaybackRequest(requestId), out _));
        }

        private static byte[] BuildServiceRequest(byte[] encoding)
        {
            var frame = new byte[13 + encoding.Length];
            frame[0] = ClientOpcode.ServiceCallRequest;
            BinaryEncoding.WriteU32LE(frame, 1, 1);
            BinaryEncoding.WriteU32LE(frame, 5, 2);
            BinaryEncoding.WriteU32LE(frame, 9, (uint)encoding.Length);
            Buffer.BlockCopy(encoding, 0, frame, 13, encoding.Length);
            return frame;
        }

        private static byte[] BuildPlaybackRequest(byte[] requestId, int trailingByteCount = 0)
        {
            var frame = new byte[19 + requestId.Length + trailingByteCount];
            frame[0] = ClientOpcode.PlaybackControlRequest;
            frame[1] = 1;
            BinaryEncoding.WriteF32LE(frame, 2, 1f);
            frame[6] = 0;
            BinaryEncoding.WriteU64LE(frame, 7, 0);
            BinaryEncoding.WriteU32LE(frame, 15, (uint)requestId.Length);
            Buffer.BlockCopy(requestId, 0, frame, 19, requestId.Length);
            return frame;
        }

        private static bool TryDecodePlayback(byte[] frame, out string requestId)
        {
            return BinaryEncoding.TryDecodePlaybackControlRequest(
                frame, out _, out _, out _, out _, out requestId);
        }

        [Fact]
        public void EncodeServerMessageDataWithNullPayloadProducesEmptyFrame()
        {
            var frame = BinaryEncoding.EncodeServerMessageData(7, 123UL, null);
            Assert.Equal(13, frame.Length);
            Assert.True(BinaryEncoding.TryDecodeServerMessageData(frame, out var subId, out var logTime, out var payload));
            Assert.Equal(7U, subId);
            Assert.Equal(123UL, logTime);
            Assert.Empty(payload);
        }

        [Fact]
                public void TimeFrameFormat()
                {
                    var frame = BinaryEncoding.EncodeTime(12345678901234567890UL);
                    Assert.True(frame[0] == 2, "Time frame opcode is 2");
                    Assert.True(frame.Length == 9, "Time frame is 9 bytes (opcode + 8 byte timestamp)");
                    var decoded = BitConverter.ToUInt64(frame, 1);
                    Assert.True(decoded == 12345678901234567890UL, "Time frame timestamp roundtrips");
                }
}
}
