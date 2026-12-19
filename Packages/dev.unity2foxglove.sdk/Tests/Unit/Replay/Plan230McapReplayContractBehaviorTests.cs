using System;
using System.IO;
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

        [Fact]
        public void ReplayEngineAdmitsAndSortsMessagesThroughPendingQueueAcrossTicks()
        {
            var path = Path.Combine(
                Path.GetTempPath(),
                "plan230-replay-pending-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                using (var stream = File.Create(path))
                using (var recorder = new McapRecorder(stream))
                {
                    recorder.AddChannel(1, "/plan230/replay", "json", "", "", "");
                    recorder.WriteMessage(1, 40, new byte[] { 40 });
                    recorder.WriteMessage(1, 30, new byte[] { 30 });
                    recorder.WriteMessage(1, 10, new byte[] { 10 });
                    recorder.WriteMessage(1, 20, new byte[] { 20 });
                    recorder.Close();
                }

                using var engine = new McapReplayEngine();
                engine.Load(path);
                engine.MaxMessagesPerTick = 1;
                engine.Play();

                Assert.Equal(10UL, Assert.Single(engine.Tick(40)).LogTime);
                Assert.Equal(McapReplayEngine.Status.Buffering, engine.CurrentStatus);
                Assert.Equal(20UL, Assert.Single(engine.Tick(40)).LogTime);
                Assert.Equal(30UL, Assert.Single(engine.Tick(40)).LogTime);
                Assert.Equal(40UL, Assert.Single(engine.Tick(40)).LogTime);
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }
    }
}
