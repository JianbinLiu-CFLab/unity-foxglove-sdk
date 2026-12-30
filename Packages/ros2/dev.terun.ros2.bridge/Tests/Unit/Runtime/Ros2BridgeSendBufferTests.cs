// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2BridgeRuntimeValidation
// Purpose: Outgoing payload buffers are used again, and never while someone can still read them.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity2Foxglove.Ros2Bridge.Protocol;
using Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Runtime
{
    public sealed class Ros2BridgeSendBufferTests
    {
        private const string Topic = "/send_buffer/cloud";

        public enum End
        {
            Sent,
            DroppedAsOldest,
            ReplacedAsLatest,
            DroppedBeforeSending,
            QueueClosed
        }

        [Theory]
        [InlineData(End.Sent)]
        [InlineData(End.DroppedAsOldest)]
        [InlineData(End.ReplacedAsLatest)]
        [InlineData(End.DroppedBeforeSending)]
        [InlineData(End.QueueClosed)]
        public void BufferIsGivenBackOnceWhenTheMessageLeavesTheQueue(End end)
        {
            var pool = new RecordingPool();
            using var scheduler = Scheduler(queueDepth: 1);
            var frame = Frame(pool, 1);
            Enqueue(scheduler, frame);
            Assert.Empty(pool.Returned);

            switch (end)
            {
                case End.Sent:
                case End.DroppedBeforeSending:
                    Assert.True(scheduler.TryBeginWrite(out var lease));
                    Assert.Empty(pool.Returned);
                    if (end == End.Sent)
                        lease.Complete();
                    else
                        lease.Drop();
                    break;
                case End.DroppedAsOldest:
                    scheduler.Enqueue(Frame(new RecordingPool(), 2), U2R2QueueOverflowPolicy.DropOldest);
                    break;
                case End.ReplacedAsLatest:
                    scheduler.Enqueue(Frame(new RecordingPool(), 2), U2R2QueueOverflowPolicy.ReplaceLatest);
                    break;
                case End.QueueClosed:
                    scheduler.Close();
                    break;
            }

            Assert.Same(Assert.Single(pool.Rented), Assert.Single(pool.Returned));
            Assert.Throws<InvalidOperationException>(() => frame.PayloadMemory);
            scheduler.Close();
            Assert.Single(pool.Returned);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void BufferIsNotUsedAgainAfterSendingFailed(bool withError)
        {
            var pool = new RecordingPool();
            using var scheduler = Scheduler(queueDepth: 1);
            var frame = Frame(pool, 1);
            Enqueue(scheduler, frame);
            Assert.True(scheduler.TryBeginWrite(out var lease));
            scheduler.Close();

            if (withError)
                lease.Fault(new TimeoutException());
            else
                lease.Dispose();

            Assert.Empty(pool.Returned);
            Assert.Equal(1, frame.PayloadMemory.Span[4]);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void RefusedMessageGivesItsBufferBack(bool isRunning)
        {
            var pool = new RecordingPool();
            using var runtime = Runtime(new CheckingSink());
            if (isRunning)
                runtime.Start(enabled: true, autoConnect: false);

            Assert.False(runtime.TryEnqueue(Frame(pool, 1), out var reason));

            Assert.NotEmpty(reason);
            Assert.Single(pool.Returned);
        }

        [Fact]
        public void PoolKeepsLargeBuffersAndNeverSharesOne()
        {
            const int size = 12 * 1024 * 1024;
            var pool = Ros2BridgeSendBuffer.CreatePool();
            var first = new Ros2BridgeSendBuffer(pool);
            var second = new Ros2BridgeSendBuffer(pool);
            var storage = first.Rent(size);
            Assert.NotSame(storage, second.Rent(size));

            first.Release();
            first.Release();

            Assert.Same(storage, new Ros2BridgeSendBuffer(pool).Rent(size));
            Assert.NotSame(storage, new Ros2BridgeSendBuffer(pool).Rent(size));
        }

        [Fact]
        public void PoolKeepsAtMostTheMemoryOfAFullQueue()
        {
            const int size = 32 * 1024 * 1024;
            var pool = Ros2BridgeSendBuffer.CreatePool();
            var used = UseAtTheSameTime(pool, size, 9);

            Assert.Equal(8, UseAtTheSameTime(pool, size, 9).Intersect(used).Count());
        }

        [Fact]
        public void BuffersOfAnEarlierSizeMakeRoomForTheCurrentSize()
        {
            var pool = new Ros2BridgeSendBufferPool(maximumArrayBytes: 64, maximumIdleBytes: 256);
            var small = UseAtTheSameTime(pool, 4, 8);
            var medium = UseAtTheSameTime(pool, 16, 8);
            var large = UseAtTheSameTime(pool, 64, 3);

            Assert.Equal(large.ToHashSet(), UseAtTheSameTime(pool, 64, 3).ToHashSet());
            Assert.Equal(4, UseAtTheSameTime(pool, 16, 8).Intersect(medium).Count());
            Assert.Empty(UseAtTheSameTime(pool, 4, 8).Intersect(small));
        }

        [Fact]
        public void BuffersOfSeveralSizesAreKeptWhileThereIsRoom()
        {
            var pool = new Ros2BridgeSendBufferPool(maximumArrayBytes: 64, maximumIdleBytes: 256);
            var used = new[] { 3, 9, 33, 64 }.SelectMany(size => UseAtTheSameTime(pool, size, 1)).ToArray();

            Assert.Equal(new[] { 4, 16, 64, 64 }, used.Select(array => array.Length));
            Assert.Equal(used[..2], new[] { 4, 16 }.SelectMany(size => UseAtTheSameTime(pool, size, 1)));
            Assert.Same(used[2], used[3]);
        }

        [Fact]
        public void ArrayAboveTheMessageLimitTakesNoRoom()
        {
            var pool = new Ros2BridgeSendBufferPool(maximumArrayBytes: 64, maximumIdleBytes: 256);
            var used = UseAtTheSameTime(pool, 64, 4);

            Assert.Equal(65, Assert.Single(UseAtTheSameTime(pool, 65, 1)).Length);
            Assert.Equal(used.ToHashSet(), UseAtTheSameTime(pool, 64, 4).ToHashSet());
        }

        [Fact]
        public void BufferIsGivenBackIfNoFrameTookIt()
        {
            var pool = new RecordingPool();
            using (var unused = new Ros2BridgeSendBuffer(pool))
                unused.Rent(8);
            Assert.Same(Assert.Single(pool.Rented), Assert.Single(pool.Returned));

            using (new Ros2BridgeSendBuffer(pool))
            {
            }
            Assert.Single(pool.Returned);

            Ros2BridgeFrame frame;
            using (var taken = new Ros2BridgeSendBuffer(pool))
                frame = Frame(taken, 1);
            Assert.Single(pool.Returned);
            Assert.Equal(1, frame.PayloadMemory.Span[4]);
        }

        [Theory]
        [InlineData("")]
        [InlineData("a")]
        [InlineData("map")]
        [InlineData("base_link")]
        [InlineData("点云")]
        public void UsedBufferGivesTheSameMessageAsANewOne(string name)
        {
            var data = Enumerable.Range(1, 24).Select(value => (byte)value).ToArray();
            var fields = new[]
            {
                new PointCloudPackedField(name + "x", 0, PointCloudPackedNumericType.Float32),
                new PointCloudPackedField(name, 4, PointCloudPackedNumericType.Uint8)
            };

            var cloud = Ros2CdrSensorPointCloud2Builder.SerializeOwned(
                5, name, 1, 3, fields, 8, data, isDense: true, new Ros2BridgeSendBuffer(new RecordingPool()));
            var image = Ros2CdrSensorCompressedImageBuilder.SerializeOwned(
                5, name, data, name, new Ros2BridgeSendBuffer(new RecordingPool()));

            Assert.Equal(
                Ros2CdrSensorPointCloud2Builder.Serialize(5, name, 1, 3, fields, 8, data, isDense: true),
                cloud.ToArray());
            Assert.Equal(Ros2CdrSensorCompressedImageBuilder.Serialize(5, name, data, name), image.ToArray());
        }

        [Fact]
        public void EveryReceivedMessageIsUnchangedWhileBuffersAreUsedAgain()
        {
            const int count = 2000;
            var pool = new RecordingPool(Ros2BridgeSendBuffer.CreatePool());
            var sink = new CheckingSink();
            using (var runtime = Runtime(sink))
            {
                runtime.Start(enabled: true, autoConnect: true);
                for (var sequence = 1; sequence <= count; sequence++)
                {
                    Assert.True(runtime.TryEnqueue(Frame(pool, sequence, 4096), out var reason), reason);
                    if (sequence % 16 == 0)
                        Thread.Sleep(1);
                }
                Assert.True(SpinWait.SpinUntil(() => runtime.GetStatsSnapshot().QueuedFrames == 0, 5000));
                Assert.Equal(0L, (long)runtime.GetStatsSnapshot().FailedFrames);
            }

            Assert.Empty(sink.Damaged);
            Assert.InRange(sink.Received, 100, count);
            Assert.Equal(count, pool.Returned.Count);
            Assert.InRange(pool.Rented.Distinct().Count(), 1, 10);
        }

        private static Ros2BridgeRuntime Runtime(IRos2BridgeSink sink)
            => new Ros2BridgeRuntime(
                "127.0.0.1", 19484, queueCapacity: 8, reconnectIntervalMs: 10, sendTimeoutMs: 100, () => sink);

        private static Ros2BridgeOutboundScheduler Scheduler(ulong queueDepth)
            => new Ros2BridgeOutboundScheduler(
                U2R2ProtocolLimits.Default.With(("maxPerContractQueueDepth", queueDepth)), sessionGeneration: 1);

        private static void Enqueue(Ros2BridgeOutboundScheduler scheduler, Ros2BridgeFrame frame)
            => Assert.Equal(
                Ros2BridgeOutboundEnqueueDisposition.Accepted,
                scheduler.Enqueue(frame, U2R2QueueOverflowPolicy.Reject));

        private static byte[][] UseAtTheSameTime(ArrayPool<byte> pool, int size, int count)
        {
            var arrays = Enumerable.Range(0, count).Select(_ => pool.Rent(size)).ToArray();
            foreach (var array in arrays)
                pool.Return(array);
            return arrays;
        }

        /// <summary>Every payload byte after the CDR header has the low byte of the sequence.</summary>
        private static Ros2BridgeFrame Frame(ArrayPool<byte> pool, int sequence, int size = 5)
            => Frame(new Ros2BridgeSendBuffer(pool), sequence, size);

        private static Ros2BridgeFrame Frame(Ros2BridgeSendBuffer buffer, int sequence, int size = 5)
        {
            var payload = buffer.Rent(size).AsMemory(0, size);
            payload.Span.Fill((byte)sequence);
            new byte[] { 0, 1, 0, 0 }.CopyTo(payload);
            return Ros2BridgeFrame.CreateOwned(
                Topic, "sensor_msgs/msg/PointCloud2", Ros2BridgeFrame.CdrEncoding,
                logTimeNs: 1, (ulong)sequence, payload, sendBuffer: buffer);
        }

        private sealed class CheckingSink : IRos2BridgeSink
        {
            internal List<ulong> Damaged { get; } = new List<ulong>();
            internal int Received { get; private set; }
            public bool IsConnected { get; private set; }
            public void Connect(string host, int port, int timeoutMs) => IsConnected = true;
            public void Disconnect() => IsConnected = false;
            public void Dispose() => Disconnect();

            public void Send(Ros2BridgeFrame frame, int timeoutMs)
            {
                Received++;
                for (var pass = 0; pass < 2; pass++)
                {
                    if (frame.PayloadMemory.Span[4..].ContainsAnyExcept((byte)frame.Sequence))
                        Damaged.Add(frame.Sequence);
                    Thread.SpinWait(2000);
                }
            }
        }

        /// <summary>Hands out buffers full of old content and records them.</summary>
        private sealed class RecordingPool : ArrayPool<byte>
        {
            private readonly ArrayPool<byte> _inner;

            internal RecordingPool(ArrayPool<byte> inner = null) => _inner = inner;

            internal List<byte[]> Rented { get; } = new List<byte[]>();
            internal List<byte[]> Returned { get; } = new List<byte[]>();

            public override byte[] Rent(int minimumLength)
            {
                var storage = _inner?.Rent(minimumLength) ?? new byte[minimumLength + 3];
                storage.AsSpan().Fill(0xA5);
                lock (Rented)
                    Rented.Add(storage);
                return storage;
            }

            public override void Return(byte[] array, bool clearArray = false)
            {
                lock (Rented)
                    Returned.Add(array);
                array.AsSpan().Fill(0x5A);
                _inner?.Return(array, clearArray);
            }
        }
    }
}
