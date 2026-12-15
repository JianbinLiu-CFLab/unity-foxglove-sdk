// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.Tests
{
    public sealed class FoxRunSensorDemandTests
    {
        [Fact]
        public void ExplicitTopicDoesNotDisableDefaultFoxgloveSampling()
        {
            var sessions = new IFoxRunTransportSession[] { LegacyMapper(new List<string>()) };
            using var snapshot = new FoxRunTransportSessionSnapshot(1, sessions, null, sessions);
            snapshot.InheritedPublishIds = new[] { FoxgloveWebSocketTransport.TransportId };
            Assert.True(FoxRunOrdinaryTransportFanout.SelectsFoxglove(snapshot));
            snapshot.InheritedPublishIds = Array.Empty<FoxRunTransportId>();
            Assert.False(FoxRunOrdinaryTransportFanout.SelectsFoxglove(snapshot));
        }

        [Fact]
        public void LegacyMapperDoesNotRequestOrReceiveTypedOnlyFrames()
        {
            var calls = new List<string>();
            var sessions = new IFoxRunTransportSession[] { LegacyMapper(calls) };
            using var snapshot = new FoxRunTransportSessionSnapshot(1, sessions, null, sessions);
            var request = new FoxRunOrdinaryPayloadRequest("imu", "/imu", "Demo.Frame", 1,
                1, 1, FoxRunDeliveryPolicy.ProviderDefault);
            Assert.False(FoxRunOrdinaryTransportFanout.HasDemand(snapshot, typeof(int), typedOnly: true));
            Assert.Equal(0, FoxRunOrdinaryTransportFanout.PublishTyped(snapshot, in request).Matched);
            Assert.Empty(calls);
            Assert.True(FoxRunOrdinaryTransportFanout.HasDemand(snapshot, typeof(int)));
            Assert.Equal(1, FoxRunOrdinaryTransportFanout.Publish(sessions, in request).Accepted);
            Assert.Single(calls);
        }

        private static IFoxRunTransportSession LegacyMapper(List<string> calls)
            => new FoxRunTransportProviderTests.OrdinarySession(new FoxRunTransportId("demo.legacy"), 1, calls, false);
    }
}
