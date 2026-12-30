// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2ForUnity
// Purpose: Locks main-thread typed-bus custom publisher ownership and sequencing.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Linq;
using System.Collections.Generic;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2ForUnity.Native;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    [Trait("Phase", "181-D")]
    [Trait("Domain", "CustomNativePublisher")]
    public sealed partial class TerunRos2CustomPublisherBindingTests
    {
        [Fact]
        public void BindingSubscribesPublishesAndUnsubscribesBeforeReleasingItsEndpoint()
        {
            var bus = new TerunTopicBus();
            var backend = new FakePublisherBackend();
            var binding = CreateBinding(bus, backend, initialSequence: 7UL);

            Assert.True(binding.TryStart().Succeeded);
            Assert.True(bus.HasSubscribers("/phase181/custom"));
            Assert.Equal(TerunResolvedQos.Default, backend.RegisteredQos);
            Assert.Equal(TerunQosProfile.Default, backend.RegisteredQos.Profile);
            Assert.Equal(TerunQosReliability.Reliable, backend.RegisteredQos.Reliability);
            Assert.Equal(TerunQosDurability.Volatile, backend.RegisteredQos.Durability);
            Assert.Equal(TerunQosHistory.KeepLast, backend.RegisteredQos.History);
            Assert.Equal(10, backend.RegisteredQos.Depth);

            bus.Publish(TopicContract(), 123UL, new TestDto { Value = 42 }, "local-origin");

            var published = Assert.Single(backend.Published);
            Assert.Equal("local-origin", published.Origin);
            Assert.Equal(7UL, published.Sequence);
            Assert.Equal(123UL, published.TimestampNs);
            Assert.Equal(42, published.Value);
            Assert.Equal(1, published.DisposeCount);
            Assert.Equal(1, binding.PublishedCount);

            binding.Stop();

            Assert.False(bus.HasSubscribers("/phase181/custom"));
            Assert.Equal(new[] { "remove", "release" }, backend.StopOrder);
            bus.Publish(TopicContract(), 124UL, new TestDto { Value = 99 }, "local-origin");
            Assert.Single(backend.Published);
        }

        [Fact]
        public void MapperFailureDoesNotConsumeTheNextSequence()
        {
            var bus = new TerunTopicBus();
            var backend = new FakePublisherBackend();
            var calls = 0;
            var binding = CreateBinding(
                bus,
                backend,
                initialSequence: 0UL,
                map: (dto, origin, sequence, timestamp, budget) =>
                {
                    calls++;
                    if (calls == 1)
                        throw new InvalidOperationException("mapper failure");
                    return new TestEnvelope
                    {
                        Origin = origin,
                        Sequence = sequence,
                        TimestampNs = timestamp,
                        Value = dto.Value
                    };
                });

            Assert.True(binding.TryStart().Succeeded);
            bus.Publish(TopicContract(), 100UL, new TestDto { Value = 1 }, "local-origin");
            bus.Publish(TopicContract(), 101UL, new TestDto { Value = 2 }, "local-origin");

            var published = Assert.Single(backend.Published);
            Assert.Equal(0UL, published.Sequence);
            Assert.Equal(1, binding.MapperFailureCount);
            binding.Stop();
        }

        [Fact]
        public void RecoverableBackendPublishFailureIsIsolatedAndTheNextSampleCanPublish()
        {
            var bus = new TerunTopicBus();
            var backend = new FakePublisherBackend
            {
                PublishFailure = new InvalidOperationException("native publisher unavailable")
            };
            var binding = CreateBinding(bus, backend, initialSequence: 11UL);

            Assert.True(binding.TryStart().Succeeded);
            var failed = bus.PublishToResultSubscribers(
                TopicContract(),
                100UL,
                new TestDto { Value = 1 },
                "local-origin");

            Assert.Equal(1, failed.Matched);
            Assert.Equal(0, failed.Succeeded);
            Assert.Equal(1, failed.Failed);
            Assert.Equal(0, binding.MapperFailureCount);
            Assert.Equal(1, binding.PublishFailureCount);

            backend.PublishFailure = null;
            var succeeded = bus.PublishToResultSubscribers(
                TopicContract(),
                101UL,
                new TestDto { Value = 2 },
                "local-origin");

            Assert.Equal(1, succeeded.Succeeded);
            Assert.Equal(1, binding.PublishedCount);
            binding.Stop();
        }

        [Fact]
        public void FatalBackendPublishFailurePassesThroughTheTypedTransportBoundary()
        {
            var bus = new TerunTopicBus();
            var backend = new FakePublisherBackend
            {
                PublishFailure = new OutOfMemoryException("fatal")
            };
            var binding = CreateBinding(bus, backend, initialSequence: 12UL);

            Assert.True(binding.TryStart().Succeeded);
            Assert.Throws<OutOfMemoryException>(() =>
                bus.PublishToResultSubscribers(
                    TopicContract(),
                    100UL,
                    new TestDto { Value = 1 },
                    "local-origin"));

            binding.Stop();
        }

        [Fact]
        public void FatalPublishRemainsPrimaryWhenEnvelopeDisposeAlsoFails()
        {
            var bus = new TerunTopicBus();
            var backend = new FakePublisherBackend
            {
                PublishFailure = new OutOfMemoryException("publish-primary")
            };
            TestEnvelope mapped = null;
            var binding = CreateBinding(
                bus,
                backend,
                initialSequence: 12UL,
                map: (dto, origin, sequence, timestamp, budget) =>
                {
                    mapped = new TestEnvelope
                    {
                        Origin = origin,
                        Sequence = sequence,
                        TimestampNs = timestamp,
                        Value = dto.Value
                    };
                    return mapped;
                },
                dispose: value =>
                {
                    value.Dispose();
                    throw new OutOfMemoryException("dispose-secondary");
                });

            Assert.True(binding.TryStart().Succeeded);
            var fatal = Assert.Throws<OutOfMemoryException>(() =>
                bus.PublishToResultSubscribers(
                    TopicContract(),
                    100UL,
                    new TestDto { Value = 1 },
                    "local-origin"));

            Assert.Equal("publish-primary", fatal.Message);
            Assert.NotNull(mapped);
            Assert.Equal(1, mapped.DisposeCount);
            binding.Stop();
        }

        [Fact]
        public void FatalTokenUsabilityGetterStillOwnsAndCleansPublisher()
        {
            var bus = new TerunTopicBus();
            var backend = new FakePublisherBackend
            {
                TokenUsabilityFailure =
                    new OutOfMemoryException("token-primary"),
                RemoveFailure =
                    new OutOfMemoryException("remove-secondary")
            };
            var binding = CreateBinding(bus, backend, initialSequence: 0UL);

            var fatal = Assert.Throws<OutOfMemoryException>(
                () => binding.TryStart());

            Assert.Equal("token-primary", fatal.Message);
            Assert.Equal(new[] { "remove" }, backend.StopOrder);
            Assert.Equal(0, backend.ReleaseCount);
            Assert.True(binding.CleanupRetryExhausted);
            Assert.False(binding.TryRetryCleanup());
            backend.RemoveFailure = null;
            Assert.True(binding.TryForceRetryCleanup());
            Assert.Equal(new[] { "remove", "remove", "release" }, backend.StopOrder);
            Assert.Equal(1, backend.ReleaseCount);
            Assert.False(bus.HasSubscribers("/phase181/custom"));
        }

        [Fact]
        public void SequenceExhaustionStopsTheBindingWithoutWrappingTheOriginPair()
        {
            var bus = new TerunTopicBus();
            var backend = new FakePublisherBackend();
            var binding = CreateBinding(bus, backend, initialSequence: ulong.MaxValue);

            Assert.True(binding.TryStart().Succeeded);
            bus.Publish(TopicContract(), 1UL, new TestDto { Value = 1 }, "local-origin");
            bus.Publish(TopicContract(), 2UL, new TestDto { Value = 2 }, "local-origin");

            var published = Assert.Single(backend.Published);
            Assert.Equal(ulong.MaxValue, published.Sequence);
            Assert.True(binding.IsStopped);
            Assert.Equal(1, binding.SequenceExhaustedCount);
            Assert.False(bus.HasSubscribers("/phase181/custom"));
        }

        [Fact]
        public void NonReadyTypesupportPreventsEndpointCreationAndLeavesNoBusDelegate()
        {
            var bus = new TerunTopicBus();
            var backend = new FakePublisherBackend();
            var binding = CreateBinding(
                bus,
                backend,
                initialSequence: 0UL,
                readiness: () => TerunRos2CustomTypesupportReadiness.From(
                    TerunRos2CustomTypesupportReadinessCode.MissingCatalog));

            var result = binding.TryStart();

            Assert.False(result.Succeeded);
            Assert.Equal(TerunRos2RegistrationError.RegistrationRejected, result.Error);
            Assert.Equal(0, backend.RegisterCount);
            Assert.False(bus.HasSubscribers("/phase181/custom"));
            binding.Stop();
            Assert.Equal(1, backend.ReleaseCount);
        }

        [Fact]
        public void FailedPublishDisposesOwnedEnvelopeAndStopRunsOriginCleanupOnlyOnce()
        {
            var bus = new TerunTopicBus();
            var backend = new FakePublisherBackend { PublishSucceeds = false };
            var originCleanupCount = 0;
            var binding = CreateBinding(
                bus,
                backend,
                initialSequence: 4UL,
                onStopped: () => originCleanupCount++);

            Assert.True(binding.TryStart().Succeeded);
            bus.Publish(TopicContract(), 123UL, new TestDto { Value = 9 }, "local-origin");

            var envelope = Assert.Single(backend.Published);
            Assert.Equal(1, binding.PublishFailureCount);
            Assert.Equal(1, envelope.DisposeCount);
            Assert.Equal(0, binding.PublishedCount);

            binding.Stop();
            binding.Stop();
            Assert.Equal(1, originCleanupCount);
            Assert.Equal(new[] { "remove", "release" }, backend.StopOrder);
        }

        [Fact]
        public void StopRetainsPublisherRemovalFailureForAControlledRetry()
        {
            var bus = new TerunTopicBus();
            var backend = new FakePublisherBackend
            {
                RemoveFailure = new InvalidOperationException("native runtime already shut down")
            };
            var binding = CreateBinding(bus, backend, initialSequence: 0UL);

            Assert.True(binding.TryStart().Succeeded);

            binding.Stop();

            Assert.False(bus.HasSubscribers("/phase181/custom"));
            Assert.True(binding.CleanupPending);
            Assert.Equal(new[] { "remove" }, backend.StopOrder);
            Assert.Equal(0, backend.ReleaseCount);

            backend.RemoveFailure = null;
            Assert.True(binding.TryRetryCleanup());
            Assert.False(binding.CleanupPending);
            Assert.Equal(new[] { "remove", "remove", "release" }, backend.StopOrder);
            Assert.Equal(1, backend.ReleaseCount);
        }

        [Fact]
        public void PersistentPublisherRemovalFailureStopsRetryingAfterTheBound()
        {
            var bus = new TerunTopicBus();
            var backend = new FakePublisherBackend
            {
                RemoveFailure = new InvalidOperationException("native endpoint gone")
            };
            var binding = CreateBinding(bus, backend, initialSequence: 0UL);

            Assert.True(binding.TryStart().Succeeded);
            binding.Stop();

            for (var attempt = 0; attempt < 6; attempt++)
            {
                Assert.False(binding.TryRetryCleanup());
                Assert.True(binding.CleanupPending);
            }

            Assert.False(binding.TryRetryCleanup());
            Assert.True(binding.CleanupRetryExhausted);
            Assert.True(binding.CleanupPending);
            Assert.Equal(8, backend.StopOrder.Count(item => item == "remove"));
            Assert.Equal(0, backend.ReleaseCount);

            backend.RemoveFailure = null;
            Assert.True(binding.TryForceRetryCleanup());
            Assert.False(binding.CleanupPending);
            Assert.Equal(1, backend.ReleaseCount);
        }

        [Fact]
        public void StopRetainsNodeReleaseFailureForAControlledRetry()
        {
            var bus = new TerunTopicBus();
            var backend = new FakePublisherBackend
            {
                ReleaseFailure = new InvalidOperationException("node graph already stopped")
            };
            var originCleanupCount = 0;
            var binding = CreateBinding(
                bus,
                backend,
                initialSequence: 0UL,
                onStopped: () => originCleanupCount++);

            Assert.True(binding.TryStart().Succeeded);

            binding.Stop();
            Assert.False(bus.HasSubscribers("/phase181/custom"));
            Assert.Equal(new[] { "remove", "release" }, backend.StopOrder);
            Assert.Equal(1, backend.ReleaseCount);
            Assert.Equal(0, originCleanupCount);
            Assert.True(binding.CleanupPending);

            backend.ReleaseFailure = null;
            Assert.True(binding.TryRetryCleanup());
            Assert.False(binding.CleanupPending);
            Assert.Equal(new[] { "remove", "release", "release" }, backend.StopOrder);
            Assert.Equal(2, backend.ReleaseCount);
            Assert.Equal(1, originCleanupCount);
        }
    }
}
#endif
