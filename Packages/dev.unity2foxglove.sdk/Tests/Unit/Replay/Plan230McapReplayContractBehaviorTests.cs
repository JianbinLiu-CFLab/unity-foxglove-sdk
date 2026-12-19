using System;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Replay
{
    public sealed class Plan230McapReplayContractBehaviorTests
    {
        [Fact]
        public void PendingQueueSortTracksNewMessagesWithoutRedundantComparison()
        {
            var queue = new McapReplayPendingQueue();
            queue.Add(new McapMessage { LogTime = 30, ChannelId = 3 });
            queue.Add(new McapMessage { LogTime = 10, ChannelId = 1 });

            var comparisons = 0;
            Comparison<McapMessage> order = (left, right) =>
            {
                comparisons++;
                return left.LogTime.CompareTo(right.LogTime);
            };

            queue.Sort(order);
            Assert.True(comparisons > 0);
            var afterFirstSort = comparisons;

            queue.Sort(order);
            Assert.Equal(afterFirstSort, comparisons);

            queue.Add(new McapMessage { LogTime = 20, ChannelId = 2 });
            queue.Sort(order);
            Assert.True(comparisons > afterFirstSort);
            Assert.Equal(10UL, queue.Pop().LogTime);
            Assert.Equal(20UL, queue.Pop().LogTime);
            Assert.Equal(30UL, queue.Pop().LogTime);
            Assert.Equal(0, queue.Count);
        }

    }
}
