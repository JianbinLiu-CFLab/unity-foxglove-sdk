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
        public void ReplayEngineSortsOutOfOrderMessagesThroughPendingQueue()
        {
            var path = Path.Combine(Path.GetTempPath(), $"plan230-replay-{Guid.NewGuid():N}.mcap");
            try
            {
                using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read))
                using (var recorder = new McapRecorder(stream, null, new McapWriterOptions
                {
                    UseChunking = true,
                    IndexTypes = McapIndexTypes.Chunk | McapIndexTypes.Message
                }, leaveOpen: true))
                {
                    recorder.AddChannel(1, "/plan230/replay", "json", "plan230.Replay", "jsonschema", "{}");
                    recorder.WriteMessage(1, 30, new byte[] { 30 });
                    recorder.WriteMessage(1, 10, new byte[] { 10 });
                    recorder.WriteMessage(1, 20, new byte[] { 20 });
                    recorder.Close();
                }

                using var engine = new McapReplayEngine();
                engine.Load(path);
                engine.Play();

                var batch = engine.Tick(30);

                Assert.Collection(batch,
                    first => Assert.Equal(10UL, first.LogTime),
                    second => Assert.Equal(20UL, second.LogTime),
                    third => Assert.Equal(30UL, third.LogTime));
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }
    }
}
