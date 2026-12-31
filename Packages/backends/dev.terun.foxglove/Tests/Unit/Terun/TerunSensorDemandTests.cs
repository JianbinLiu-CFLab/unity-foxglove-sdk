// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed class TerunSensorDemandTests
    {
        [Fact]
        public void ExplicitTopicDoesNotDisableDefaultFoxgloveSampling()
        {
            var sessions = new ITerunTransportSession[] { LegacyMapper(new List<string>()) };
            using var snapshot = new TerunTransportSessionSnapshot(1, sessions, null, sessions);
            snapshot.InheritedPublishIds = new[] { FoxgloveWebSocketTransport.TransportId };
            Assert.True(TerunOrdinaryTransportFanout.SelectsFoxglove(snapshot));
            snapshot.InheritedPublishIds = Array.Empty<TerunTransportId>();
            Assert.False(TerunOrdinaryTransportFanout.SelectsFoxglove(snapshot));
        }

        [Fact]
        public void LegacyMapperDoesNotRequestOrReceiveTypedOnlyFrames()
        {
            var calls = new List<string>();
            var sessions = new ITerunTransportSession[] { LegacyMapper(calls) };
            using var snapshot = new TerunTransportSessionSnapshot(1, sessions, null, sessions);
            var request = new TerunOrdinaryPayloadRequest("imu", "/imu", "Demo.Frame", 1,
                1, 1, TerunDeliveryPolicy.ProviderDefault);
            Assert.False(TerunOrdinaryTransportFanout.HasDemand(snapshot, typeof(int), typedOnly: true));
            Assert.Equal(0, TerunOrdinaryTransportFanout.PublishTyped(snapshot, in request).Matched);
            Assert.Empty(calls);
            Assert.True(TerunOrdinaryTransportFanout.HasDemand(snapshot, typeof(int)));
            Assert.Equal(1, TerunOrdinaryTransportFanout.Publish(sessions, in request).Accepted);
            Assert.Single(calls);
        }

        private static ITerunTransportSession LegacyMapper(List<string> calls)
            => new Unity.FoxgloveSDK.UnitTests.Terun.TerunTransportProviderTests.OrdinarySession(new TerunTransportId("demo.legacy"), 1, calls, false);
    }
}
