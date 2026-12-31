// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    [Trait("Domain", "Mcap")]
    public sealed class DataLoaderBackfillDefaultTests
    {
        [Fact]
        public void BackfillQueryDefaultsAvoidFilterListAllocation()
        {
            var query = new McapDataLoaderBackfillQuery();

            query.ChannelIds.Add(1);
            query.Topics.Add("/phase173109/default");
            Assert.Equal(new ushort[] { 1 }, query.ChannelIds);
            Assert.Equal(new[] { "/phase173109/default" }, query.Topics);

        }
    }
}
