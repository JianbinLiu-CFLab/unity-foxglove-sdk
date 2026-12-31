// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using Unity.FoxgloveSDK.Core;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    [Trait("Domain", "Replay")]
    public sealed class ReplayContextIdentityTests
    {
        [Fact]
        public void ReplayContextCarriesSessionIdDistinctFromStartTime()
        {
            var payload = new byte[] { 1, 2, 3 };
            var first = new ReplayMessageContext(1, "/a", "json", "s", "jsonschema", 1000UL, 500UL, payload, replaySessionId: 11UL);
            var second = new ReplayMessageContext(1, "/a", "json", "s", "jsonschema", 1000UL, 500UL, payload, replaySessionId: 12UL);

            Assert.Equal(11UL, first.ReplaySessionId);
            Assert.Equal(12UL, second.ReplaySessionId);
            Assert.NotEqual(first.ReplaySessionId, second.ReplaySessionId);

            var batch = new ReplayBatchContext(1000UL, 500UL, 2, "tick", replaySessionId: 12UL);
            Assert.Equal(12UL, batch.ReplaySessionId);
            Assert.Equal(2, batch.MessageCount);
        }
    }
}
