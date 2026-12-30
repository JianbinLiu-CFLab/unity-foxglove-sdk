// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    [Trait("Domain", "Replay")]
    public sealed class ReplayTickBudgetTests
    {
        [Fact]
        public void ReplayTickBudgetTreatsNegativeValuesAsUnlimited()
        {
            var engine = new McapReplayEngine { MaxMessagesPerTick = -1 };

            Assert.Equal(0, engine.MaxMessagesPerTick);
        }
    }
}
