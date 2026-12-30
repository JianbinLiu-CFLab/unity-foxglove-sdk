// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Core
// Purpose: Runtime utility edge tests covering BackgroundEncodePipeline error/timeout/drain/dispose,
//          PlaybackClock speed-zero handling, RosTransformMath validation, bounded queues, CRC, and debug envelopes.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    /// <summary>Covers runtime utility edge behaviors migrated from transport/session review checks.</summary>
    [Trait("Domain", "Core")]
    public sealed class RuntimeUtilitiesEdgeTests
    {
        [Fact]
        public void BackgroundEncodePipelineReportsErrorsResetsCountAndContinues()
        {
            using var encodeFailed = new ManualResetEventSlim(false);
            using var encodeSucceeded = new ManualResetEventSlim(false);
            var errorCallbackCount = 0;
            var pipeline = new BackgroundEncodePipeline<EncodeRequest, int>(
                "encode-errors",
                completedCapacity: 2,
                stopWaitMs: 100,
                encode: request =>
                {
                    if (request.Throw)
                        throw new InvalidOperationException("expected encode failure");
                    encodeSucceeded.Set();
                    return request.Value;
                },
                onEncodeError: _ =>
                {
                    Interlocked.Increment(ref errorCallbackCount);
                    encodeFailed.Set();
                });

            Assert.True(pipeline.Enqueue(new EncodeRequest { Throw = true }, out _, out _));
            Assert.True(encodeFailed.Wait(1000));

            var results = new List<int>();
            Assert.True(SpinWait.SpinUntil(() =>
            {
                pipeline.Drain(results, out _, out var errors);
                return errors == 1;
            }, 1000));
            pipeline.Drain(results, out _, out var encodeErrors);
            Assert.Equal(0, encodeErrors);

            Assert.True(pipeline.Enqueue(new EncodeRequest { Value = 42 }, out _, out _));
            Assert.True(encodeSucceeded.Wait(1000));
            Assert.True(SpinWait.SpinUntil(() =>
            {
                pipeline.Drain(results, out _, out _);
                return results.Count == 1;
            }, 1000));
            Assert.Equal(42, results[0]);
            Assert.Equal(1, Volatile.Read(ref errorCallbackCount));
            pipeline.Stop(clearCompleted: true, out _);
        }

        [Fact]
        public void BackgroundEncodePipelineTimeoutDiscardsStaleResult()
        {
            using var encodeStarted = new ManualResetEventSlim(false);
            var pipeline = new BackgroundEncodePipeline<EncodeRequest, int>(
                "slow-worker",
                completedCapacity: 2,
                stopWaitMs: 5,
                encode: request =>
                {
                    encodeStarted.Set();
                    Thread.Sleep(75);
                    return request.Value;
                });

            Assert.True(pipeline.Enqueue(new EncodeRequest { Value = 99 }, out _, out _));
            Assert.True(encodeStarted.Wait(1000));
            Assert.False(pipeline.Stop(clearCompleted: true, out var waitedForWorker));
            Assert.True(waitedForWorker);
            Thread.Sleep(100);
            var drained = new List<int>();
            pipeline.Drain(drained, out var dropped);
            Assert.Empty(drained);
            Assert.Equal(0, dropped);
        }

        [Fact]
        public void BackgroundEncodePipelineDrainsIntoReusableListAndDisposeIsIdempotent()
        {
            using var encodeCompleted = new ManualResetEventSlim(false);
            var pipeline = new BackgroundEncodePipeline<EncodeRequest, int>(
                "reusable-drain",
                completedCapacity: 2,
                stopWaitMs: 100,
                encode: request =>
                {
                    encodeCompleted.Set();
                    return request.Value;
                });
            var results = new List<int> { -1 };

            Assert.True(pipeline.Enqueue(new EncodeRequest { Value = 42 }, out _, out _));
            Assert.True(encodeCompleted.Wait(1000));
            Assert.True(SpinWait.SpinUntil(() =>
            {
                pipeline.Drain(results, out _);
                return results.Count > 0;
            }, 1000));
            Assert.Equal(new[] { 42 }, results);
            pipeline.Stop(clearCompleted: true, out _);

            pipeline.Dispose();
            pipeline.Dispose();
            Assert.Throws<ObjectDisposedException>(() => pipeline.Enqueue(new EncodeRequest { Value = 1 }, out _, out _));
            var afterDispose = new List<int> { -1 };
            pipeline.Drain(afterDispose, out var dropped);
            Assert.Empty(afterDispose);
            Assert.Equal(0, dropped);
        }

        [Fact]
        public void PlaybackClockPlaySpeedZeroPreservesSpeedAndValidatesWarnings()
        {
            var clock = new PlaybackClock();
            clock.EnableRange(0, 10_000_000_000UL);
            clock.Apply(0, 2f, false, 0);
            clock.Apply(0, 0f, false, 0);
            var state = clock.ToState(false, "play-zero");

            Assert.Equal(0, state.Status);
            Assert.True(Math.Abs(state.Speed - 2f) < 0.0001f);
            Assert.False(PlaybackClock.ShouldWarnInvalidSpeed(0, 0f));
            Assert.False(PlaybackClock.ShouldWarnInvalidSpeed(1, 0f));
            Assert.True(PlaybackClock.ShouldWarnInvalidSpeed(0, -1f));
        }

        [Fact]
        public void TimeUtilAndCameraPublishOrderEnforceBasicInvariants()
        {
            Assert.True(FoxgloveTimeUtil.NowUnixTimeNs() > 0UL);
            Assert.False(CameraJpegPublishOrderPolicy.ShouldPublish(100UL, 100UL));
        }

        [Fact]
        public void RosTransformMathRejectsNonFiniteAndReturnsNormalizedQuaternion()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => RosTransformMath.RollPitchYawDegreesToQuaternion(double.NaN, 0d, 0d));
            Assert.Throws<ArgumentOutOfRangeException>(() => RosTransformMath.RollPitchYawDegreesToQuaternion(0d, double.PositiveInfinity, 0d));

            var q = RosTransformMath.RollPitchYawDegreesToQuaternion(720d, -360d, 180d);
            var magnitude = Math.Sqrt(q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W);
            Assert.True(Math.Abs(magnitude - 1d) < 0.00001d);
        }

        [Fact]
        public void DropOldestBoundedQueueHandlesConcurrentStressWithBoundedJoins()
        {
            var queue = new DropOldestBoundedQueue<int>(32);
            var errors = new List<Exception>();
            var consumed = 0;
            var done = false;

            var producer = new Thread(() =>
            {
                try
                {
                    for (var i = 0; i < 10_000; i++)
                        queue.Enqueue(i);
                }
                catch (Exception ex)
                {
                    lock (errors)
                        errors.Add(ex);
                }
                finally
                {
                    Volatile.Write(ref done, true);
                }
            });

            var consumer = new Thread(() =>
            {
                try
                {
                    while (!Volatile.Read(ref done) || queue.Count > 0)
                    {
                        if (queue.TryDequeue(out _))
                            consumed++;
                    }
                }
                catch (Exception ex)
                {
                    lock (errors)
                        errors.Add(ex);
                }
            });

            producer.Start();
            consumer.Start();
            Assert.True(producer.Join(TimeSpan.FromSeconds(10)));
            Assert.True(consumer.Join(TimeSpan.FromSeconds(10)));
            Assert.Empty(errors);
            Assert.True(consumed > 0);
        }

        [Fact]
        public void StreamCrcAndSingleValueDebugEnvelopeMatchExpectedOutputs()
        {
            var data = Enumerable.Range(0, 100_000).Select(i => (byte)i).ToArray();
            using var stream = new MemoryStream(data);
            Assert.Equal(Crc32Helper.Compute(data), Crc32Helper.Compute(stream, data.Length));

            Assert.True(FoxgloveDebugOverlayEnvelope.TryCreateValue("/debug/value", "RuntimeUtilitiesEdgeTests", "value", 42, null, out var envelope));
            Assert.Single(envelope.Values);
            Assert.Equal(42, (int)envelope.Values["value"]);
        }

        /// <summary>BoundedEventQueue enforces frame and byte caps, captures enqueue-time sizes, resets drop stats on clear, and disables byte caps when zero.</summary>
        [Fact]
        public void BoundedEventQueueEnforcesFrameByteSnapshotAndUnlimitedByteBudgets()
        {
            var queue = new Unity.FoxgloveSDK.Core.BoundedEventQueue<byte[]>(
                maxFrames: 3, maxBytes: 10, measureBytes: payload => payload?.Length ?? 0);
            Assert.True(queue.TryEnqueue(new byte[3], out _));
            Assert.True(queue.TryEnqueue(new byte[3], out _));
            Assert.True(queue.TryEnqueue(new byte[3], out _));
            Assert.Equal(3, queue.Count);
            Assert.Equal(9L, queue.QueuedBytes);

            Assert.False(queue.TryEnqueue(new byte[1], out var frameOverflow));
            Assert.Equal(3, frameOverflow.QueuedFrames);
            Assert.Equal(9L, frameOverflow.QueuedBytes);
            Assert.Equal(1L, frameOverflow.RejectedBytes);

            Assert.True(queue.TryDequeue(out var first));
            Assert.Equal(3, first.Length);
            Assert.Equal(2, queue.Count);
            Assert.Equal(6L, queue.QueuedBytes);

            Assert.False(queue.TryEnqueue(new byte[5], out var byteOverflow));
            Assert.Equal(2, byteOverflow.QueuedFrames);
            Assert.Equal(6L, byteOverflow.QueuedBytes);
            Assert.Equal(5L, byteOverflow.RejectedBytes);

            Assert.True(queue.TryEnqueue(new byte[4], out _));
            queue.Clear();
            Assert.Equal(0, queue.Count);
            Assert.Equal(0L, queue.QueuedBytes);
            Assert.Equal(0L, queue.DroppedCount);
            Assert.Equal(0L, queue.DroppedBytes);

            var mutableFirst = new MutableQueuePayload { Size = 4 };
            var mutableSecond = new MutableQueuePayload { Size = 4 };
            var snapshotQueue = new Unity.FoxgloveSDK.Core.BoundedEventQueue<MutableQueuePayload>(
                maxFrames: 3, maxBytes: 10, measureBytes: payload => payload.Size);
            Assert.True(snapshotQueue.TryEnqueue(mutableFirst, out _));
            Assert.True(snapshotQueue.TryEnqueue(mutableSecond, out _));
            mutableFirst.Size = 100;
            Assert.True(snapshotQueue.TryDequeue(out _));
            Assert.Equal(4L, snapshotQueue.QueuedBytes);

            var unlimitedBytesQueue = new Unity.FoxgloveSDK.Core.BoundedEventQueue<byte[]>(
                maxFrames: 2, maxBytes: 0, measureBytes: payload => payload?.Length ?? 0);
            Assert.True(unlimitedBytesQueue.TryEnqueue(new byte[1024], out _));
            Assert.True(unlimitedBytesQueue.TryEnqueue(new byte[2048], out _));
            Assert.False(unlimitedBytesQueue.TryEnqueue(new byte[1], out var unlimitedOverflow));
            Assert.Equal(2, unlimitedOverflow.QueuedFrames);
            Assert.Equal(1L, unlimitedOverflow.RejectedBytes);
        }

        /// <summary>BoundedEventQueue.DrainTo delivers FIFO items, empties the queue, and prevents stale replay after caller exceptions.</summary>
        [Fact]
        public void BoundedEventQueueDrainToIsFifoAndExceptionSafe()
        {
            var queue = new Unity.FoxgloveSDK.Core.BoundedEventQueue<int>(maxFrames: 10, maxBytes: 0, measureBytes: _ => 0);
            for (var i = 0; i < 5; i++)
                Assert.True(queue.TryEnqueue(i, out _));
            var drained = new List<int>();
            queue.DrainTo(drained);
            Assert.Equal(new[] { 0, 1, 2, 3, 4 }, drained);
            Assert.Equal(0, queue.Count);

            var retryQueue = new Unity.FoxgloveSDK.Core.BoundedEventQueue<int>(maxFrames: 10, maxBytes: 0, measureBytes: _ => 0);
            for (var i = 0; i < 3; i++)
                Assert.True(retryQueue.TryEnqueue(i, out _));
            var scratch = new List<int>();
            retryQueue.DrainTo(scratch);
            try
            {
                Assert.Throws<InvalidOperationException>(() =>
                {
                    foreach (var item in scratch)
                    {
                        if (item == 1)
                            throw new InvalidOperationException("simulated callback failure");
                    }
                });
            }
            finally
            {
                scratch.Clear();
            }

            for (var i = 10; i < 13; i++)
                Assert.True(retryQueue.TryEnqueue(i, out _));
            var nextBatch = new List<int>();
            retryQueue.DrainTo(nextBatch);
            Assert.Equal(new[] { 10, 11, 12 }, nextBatch);
        }

        private sealed class MutableQueuePayload
        {
            public int Size { get; set; }
        }

        private sealed class EncodeRequest : IBackgroundEncodeRequest
        {
            public int Generation { get; set; }
            public int Value { get; set; }
            public bool Throw { get; set; }
        }
    }
}
