// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun/Transport
// Purpose: Locks Terun transport IDs and the Manager selection value contract.

using System;
using System.Linq;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed class TerunTransportSelectionTests
    {
        [Fact]
        public void TransportIdIsValidatedImmutableAndOrdinal()
        {
            var id = new TerunTransportId("unity2foxglove.example-provider");

            Assert.Equal("unity2foxglove.example-provider", id.Value);
            Assert.Equal(id, new TerunTransportId("unity2foxglove.example-provider"));
            Assert.NotEqual(id, new TerunTransportId("unity2foxglove.other"));
            Assert.Equal(id.GetHashCode(), new TerunTransportId(id.Value).GetHashCode());

            foreach (var invalid in new[]
                     {
                         null,
                         string.Empty,
                         " ",
                         "single",
                         ".leading",
                         "trailing.",
                         "double..dot",
                         "Upper.case",
                         "white space.id",
                         "slash/id",
                         "segment.-bad",
                         "segment.bad-"
                     })
            {
                Assert.ThrowsAny<ArgumentException>(() => new TerunTransportId(invalid));
            }
        }

        [Fact]
        public void BuiltInIdAndCapabilityBitsAreStable()
        {
            Assert.Equal("foxglove.websocket", FoxgloveWebSocketTransport.Id);
            Assert.Equal(1, (int)TerunTransportCapabilities.Publish);
            Assert.Equal(2, (int)TerunTransportCapabilities.Subscribe);
            Assert.Equal(
                3,
                (int)(TerunTransportCapabilities.Publish
                      | TerunTransportCapabilities.Subscribe));
        }

        [Fact]
        public void SelectionCanonicalizesPublishIdsAndKeepsSubscribeScalar()
        {
            var selection = new TerunTransportSelection(
                new[]
                {
                    "unity2foxglove.zeta",
                    FoxgloveWebSocketTransport.Id,
                    "unity2foxglove.alpha"
                },
                subscriptionsEnabled: true,
                subscribeTransportId: "unity2foxglove.alpha");

            Assert.Equal(
                new[]
                {
                    FoxgloveWebSocketTransport.Id,
                    "unity2foxglove.alpha",
                    "unity2foxglove.zeta"
                },
                selection.PublishTransportIds.Select(id => id.Value));
            Assert.True(selection.SubscriptionsEnabled);
            Assert.Equal(
                "unity2foxglove.alpha",
                selection.SubscribeTransportId.Value.Value);

            Assert.Throws<ArgumentException>(() => new TerunTransportSelection(
                new[] { FoxgloveWebSocketTransport.Id, FoxgloveWebSocketTransport.Id },
                subscriptionsEnabled: false,
                subscribeTransportId: null));
            Assert.Throws<ArgumentException>(() => new TerunTransportSelection(
                Array.Empty<string>(),
                subscriptionsEnabled: true,
                subscribeTransportId: null));
        }

        [Fact]
        public void SerializedSelectionCanFailClosedWithoutCouplingPublishToSubscribe()
        {
            Assert.False(TerunTransportSelection.TryCreate(
                new[] { FoxgloveWebSocketTransport.Id },
                subscriptionsEnabled: true,
                subscribeTransportId: string.Empty,
                out var invalid,
                out var reason));
            Assert.Null(invalid);
            Assert.Contains("requires exactly one transport ID", reason);

            Assert.True(TerunTransportSelection.TryCreate(
                new[] { FoxgloveWebSocketTransport.Id },
                subscriptionsEnabled: false,
                subscribeTransportId: null,
                out var publishOnly,
                out reason));
            Assert.Empty(reason);
            Assert.Equal(
                FoxgloveWebSocketTransport.TransportId,
                Assert.Single(publishOnly.PublishTransportIds));
        }
    }
}
