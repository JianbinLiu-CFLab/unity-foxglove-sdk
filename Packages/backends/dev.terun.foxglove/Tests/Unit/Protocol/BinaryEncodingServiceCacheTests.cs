// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Protocol
// Purpose: Runtime behavior tests for BinaryEncoding service response encoding caching.

using System;
using System.Reflection;
using System.Text;
using Unity.FoxgloveSDK.Protocol;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    public sealed class BinaryEncodingServiceCacheTests
    {
        [Fact]
        public void ServiceResponseEncodingCachesRos1Bytes()
        {
            var payload = new byte[] { 1, 2, 3 };
            var frame = BinaryEncoding.EncodeServerServiceCallResponse(7U, 9U, "ros1", payload);
            Assert.Equal(ServerOpcode.ServiceCallResponse, frame[0]);
            Assert.Equal(7U, BinaryEncoding.ReadU32LE(frame, 1));
            Assert.Equal(9U, BinaryEncoding.ReadU32LE(frame, 5));
            var encLen = (int)BinaryEncoding.ReadU32LE(frame, 9);
            Assert.Equal(4, encLen);
            Assert.Equal("ros1", Encoding.UTF8.GetString(frame, 13, encLen));

            var getCached = typeof(BinaryEncoding).GetMethod(
                "GetCachedServiceEncodingBytes",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(getCached);
            var first = Assert.IsType<byte[]>(getCached.Invoke(null, new object[] { "ros1" }));
            var second = Assert.IsType<byte[]>(getCached.Invoke(null, new object[] { "ros1" }));
            Assert.True(ReferenceEquals(first, second));
            Assert.Equal(Encoding.UTF8.GetBytes("ros1"), first);
        }
    }
}
