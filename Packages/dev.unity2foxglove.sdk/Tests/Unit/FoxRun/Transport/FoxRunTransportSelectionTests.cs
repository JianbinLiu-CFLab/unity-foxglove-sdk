// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/FoxRun/Transport
// Purpose: Locks FoxRun transport IDs and the Manager selection value contract.

using System;
using System.Linq;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.Tests
{
    public sealed class FoxRunTransportSelectionTests
    {
        [Fact]
        public void TransportIdIsValidatedImmutableAndOrdinal()
        {
            var id = new FoxRunTransportId("unity2foxglove.example-provider");

            Assert.Equal("unity2foxglove.example-provider", id.Value);
            Assert.Equal(id, new FoxRunTransportId("unity2foxglove.example-provider"));
            Assert.NotEqual(id, new FoxRunTransportId("unity2foxglove.other"));
            Assert.Equal(id.GetHashCode(), new FoxRunTransportId(id.Value).GetHashCode());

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
                Assert.ThrowsAny<ArgumentException>(() => new FoxRunTransportId(invalid));
            }
        }

        [Fact]
        public void BuiltInIdAndCapabilityBitsAreStable()
        {
            Assert.Equal("foxglove.websocket", FoxgloveWebSocketTransport.Id);
            Assert.Equal(1, (int)FoxRunTransportCapabilities.Publish);
            Assert.Equal(2, (int)FoxRunTransportCapabilities.Subscribe);
            Assert.Equal(
                3,
                (int)(FoxRunTransportCapabilities.Publish
                      | FoxRunTransportCapabilities.Subscribe));
        }

        [Fact]
        public void SelectionCanonicalizesPublishIdsAndKeepsSubscribeScalar()
        {
            var selection = new FoxRunTransportSelection(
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

            Assert.Throws<ArgumentException>(() => new FoxRunTransportSelection(
                new[] { FoxgloveWebSocketTransport.Id, FoxgloveWebSocketTransport.Id },
                subscriptionsEnabled: false,
                subscribeTransportId: null));
            Assert.Throws<ArgumentException>(() => new FoxRunTransportSelection(
                Array.Empty<string>(),
                subscriptionsEnabled: true,
                subscribeTransportId: null));
        }

        [Fact]
        public void SerializedSelectionCanFailClosedWithoutCouplingPublishToSubscribe()
        {
            Assert.False(FoxRunTransportSelection.TryCreate(
                new[] { FoxgloveWebSocketTransport.Id },
                subscriptionsEnabled: true,
                subscribeTransportId: string.Empty,
                out var invalid,
                out var reason));
            Assert.Null(invalid);
            Assert.Contains("requires exactly one transport ID", reason);

            Assert.True(FoxRunTransportSelection.TryCreate(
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
