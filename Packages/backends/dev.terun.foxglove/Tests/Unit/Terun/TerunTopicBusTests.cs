// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using Unity.FoxgloveSDK.Components;
using Xunit;

using Terun;
namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed partial class TerunTopicBusTests
    {
        [Fact]
        public void PublicContractRetainsTheSevenParameterConstructor()
        {
            var constructor = typeof(TerunTopicContract).GetConstructor(
                new[]
                {
                    typeof(string), typeof(string), typeof(string), typeof(string),
                    typeof(string), typeof(TerunTopicVisibility), typeof(TerunTopicWriterPolicy)
                });

            Assert.NotNull(constructor);
        }

        [Fact]
        public void ContractNormalizesNullInputsAndRejectsMissingTopic()
        {
            Assert.Throws<ArgumentException>(() => new TerunTopicContract(null, "", "json", "", "", TerunTopicVisibility.Exported, TerunTopicWriterPolicy.SingleWriter));

            var contract = new TerunTopicContract("/pose", null, null, null, null, TerunTopicVisibility.LocalOnly, TerunTopicWriterPolicy.SingleWriter);

            Assert.Equal("/pose", contract.Topic);
            Assert.Equal(string.Empty, contract.SchemaName);
            Assert.Equal("json", contract.Encoding);
            Assert.Equal(string.Empty, contract.CanonicalType);
            Assert.Equal(string.Empty, contract.StableFingerprint);
            Assert.Equal(TerunTopicVisibility.LocalOnly, contract.Visibility);
            Assert.Equal(TerunTopicWriterPolicy.SingleWriter, contract.WriterPolicy);
        }

        [Fact]
        public void BusDispatchesTypedPayloadWithoutObjectEnvelope()
        {
            var bus = new TerunTopicBus();
            var contract = Contract("/scalar");
            var received = new List<int>();

            bus.Register(contract, "source-a");
            bus.Subscribe<int>("/scalar", envelope => received.Add(envelope.Payload));
            var payload = 42;

            bus.Publish(contract, 123UL, in payload, "source-a");

            Assert.Equal(new[] { 42 }, received);
        }

        [Fact]
        public void SingleWriterRejectsSecondOriginAndKeepsFirstActive()
        {
            var bus = new TerunTopicBus();
            var contract = Contract("/pose");

            var first = bus.Register(contract, "source-a");
            var second = bus.Register(contract, "source-b");

            Assert.True(first.Accepted);
            Assert.False(second.Accepted);
            Assert.Contains("single writer", second.Diagnostic, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("source-a", bus.GetRegisteredOrigin("/pose"));
        }

        [Fact]
        public void SameOriginCannotReplaceItsAcceptedContract()
        {
            var bus = new TerunTopicBus();
            var accepted = Contract("/pose");
            var conflicting = new TerunTopicContract(
                accepted.Topic,
                "terun.Other",
                "json",
                "terun.Other",
                "other",
                TerunTopicVisibility.Exported,
                TerunTopicWriterPolicy.SingleWriter);

            Assert.True(bus.Register(accepted, "source-a").Accepted);
            var result = bus.Register(conflicting, "source-a");

            Assert.False(result.Accepted);
            Assert.True(bus.IsRegistered(accepted, "source-a"));
            Assert.False(bus.IsRegistered(conflicting, "source-a"));
        }

        [Fact]
        public void UnregisterReleasesSingleWriterTopicForReplacementOrigin()
        {
            var bus = new TerunTopicBus();
            var contract = Contract("/pose");

            Assert.True(bus.Register(contract, "source-a").Accepted);

            Assert.True(bus.Unregister("/pose", "source-a"));
            var replacement = bus.Register(contract, "source-b");

            Assert.True(replacement.Accepted);
            Assert.Equal("source-b", bus.GetRegisteredOrigin("/pose"));
        }

        [Fact]
        public void MultiWriterPolicyAcceptsMultipleOrigins()
        {
            var bus = new TerunTopicBus();
            var contract = new TerunTopicContract("/multi", "", "json", "", "", TerunTopicVisibility.Exported, TerunTopicWriterPolicy.MultiWriter);

            Assert.True(bus.Register(contract, "source-a").Accepted);
            Assert.True(bus.Register(contract, "source-b").Accepted);
        }

        [Fact]
        public void MultiWriterRejectsMismatchedContract()
        {
            var bus = new TerunTopicBus();
            var first = new TerunTopicContract("/multi", "terun.A", "json", "terun.A", "a", TerunTopicVisibility.Exported, TerunTopicWriterPolicy.MultiWriter);
            var second = new TerunTopicContract("/multi", "terun.B", "json", "terun.B", "b", TerunTopicVisibility.Exported, TerunTopicWriterPolicy.MultiWriter);

            Assert.True(bus.Register(first, "source-a").Accepted);
            var result = bus.Register(second, "source-b");

            Assert.False(result.Accepted);
            Assert.Contains("contract", result.Diagnostic, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        [Trait("Phase", "187")]
        public void MultiWriterRejectsSingleWriterCandidateWithAccurateDiagnostic()
        {
            var bus = new TerunTopicBus();
            var existing = new TerunTopicContract(
                "/multi",
                "terun.A",
                "json",
                "terun.A",
                "a",
                TerunTopicVisibility.Exported,
                TerunTopicWriterPolicy.MultiWriter);
            var candidate = new TerunTopicContract(
                "/multi",
                "terun.A",
                "json",
                "terun.A",
                "a",
                TerunTopicVisibility.Exported,
                TerunTopicWriterPolicy.SingleWriter);

            Assert.True(bus.Register(existing, "source-a").Accepted);
            var result = bus.Register(candidate, "source-b");

            Assert.False(result.Accepted);
            Assert.Contains("writer policy", result.Diagnostic, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("already has a single writer", result.Diagnostic, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void SubscriberExceptionIsBoundedAndDoesNotStopRemainingSubscribers()
        {
            var bus = new TerunTopicBus();
            var contract = Contract("/health");
            var received = 0;
            var faults = new List<TerunTopicSubscriberFault>();

            bus.Register(contract, "source-a");
            bus.SubscriberFaulted += fault => faults.Add(fault);
            bus.Subscribe<int>("/health", _ => throw new InvalidOperationException("boom"));
            bus.Subscribe<int>("/health", _ => received++);

            var payload = 1;
            bus.Publish(contract, 1UL, in payload, "source-a");
            bus.Publish(contract, 2UL, in payload, "source-a");

            Assert.Equal(2, received);
            Assert.Single(faults);
            Assert.Equal("/health", faults[0].Topic);
        }

        [Fact]
        public void UnsubscribeRemovesMatchingTypedCallbackOnly()
        {
            var bus = new TerunTopicBus();
            var contract = Contract("/health");
            var received = 0;
            Action<TerunTopicEnvelope<int>> callback = _ => received++;

            bus.Subscribe("/health", callback);
            Assert.True(bus.HasSubscribers("/health"));

            var payload = 1;
            bus.Publish(contract, 1UL, in payload, "source-a");
            Assert.True(bus.Unsubscribe("/health", callback));
            bus.Publish(contract, 2UL, in payload, "source-a");

            Assert.Equal(1, received);
            Assert.False(bus.HasSubscribers("/health"));
        }

        [Fact]
        public void PublishUsesTheStartingSubscriberSnapshotDuringSelfUnsubscribe()
        {
            var bus = new TerunTopicBus();
            var contract = Contract("/snapshot/publish");
            var deliveries = new List<string>();
            Action<TerunTopicEnvelope<int>> first = null;
            first = _ =>
            {
                deliveries.Add("first");
                Assert.True(bus.Unsubscribe(contract.Topic, first));
            };
            Action<TerunTopicEnvelope<int>> second = _ => deliveries.Add("second");
            bus.Subscribe(contract.Topic, first);
            bus.Subscribe(contract.Topic, second);
            var payload = 14;

            bus.Publish(contract, 1UL, in payload, "source");
            bus.Publish(contract, 2UL, in payload, "source");

            Assert.Equal(
                new[] { "first", "second", "second" },
                deliveries);
        }

        [Fact]
        public void ObserverPublishDefersReentrantAddAndRemoveUntilTheNextEnvelope()
        {
            var bus = new TerunTopicBus();
            var contract = Contract("/snapshot/observers");
            var firstCalls = 0;
            var secondCalls = 0;
            var lateCalls = 0;
            Action<TerunTopicEnvelope<int>> late = _ => lateCalls++;
            Action<TerunTopicEnvelope<int>> first = null;
            first = _ =>
            {
                firstCalls++;
                Assert.True(bus.Unsubscribe(contract.Topic, first));
                bus.Subscribe(contract.Topic, late);
            };
            bus.Subscribe(contract.Topic, first);
            bus.Subscribe<int>(contract.Topic, _ => secondCalls++);
            var payload = 14;

            bus.PublishToObservers(contract, 1UL, in payload, "source");

            Assert.Equal(1, firstCalls);
            Assert.Equal(1, secondCalls);
            Assert.Equal(0, lateCalls);

            bus.PublishToObservers(contract, 2UL, in payload, "source");

            Assert.Equal(1, firstCalls);
            Assert.Equal(2, secondCalls);
            Assert.Equal(1, lateCalls);
        }

        [Fact]
        public void ResultPublishCountsTheStartingSnapshotDuringSelfUnsubscribe()
        {
            var bus = new TerunTopicBus();
            var contract = Contract("/snapshot/results");
            var firstCalls = 0;
            var secondCalls = 0;
            Func<TerunTopicEnvelope<int>, bool> first = null;
            first = _ =>
            {
                firstCalls++;
                Assert.True(bus.UnsubscribeResult(
                    contract.Topic,
                    "source",
                    first));
                return true;
            };
            bus.SubscribeResult(contract.Topic, "source", first);
            bus.SubscribeResult<int>(
                contract.Topic,
                "source",
                _ =>
                {
                    secondCalls++;
                    return true;
                });
            var payload = 14;

            var firstResult = bus.PublishToResultSubscribers(
                contract,
                1UL,
                in payload,
                "source");
            var secondResult = bus.PublishToResultSubscribers(
                contract,
                2UL,
                in payload,
                "source");

            Assert.Equal(2, firstResult.Matched);
            Assert.Equal(2, firstResult.Succeeded);
            Assert.Equal(0, firstResult.Failed);
            Assert.Equal(1, secondResult.Matched);
            Assert.Equal(1, secondResult.Succeeded);
            Assert.Equal(0, secondResult.Failed);
            Assert.Equal(1, firstCalls);
            Assert.Equal(2, secondCalls);
        }

        [Fact]
        public void TypeMismatchedSubscriberIsReportedInsteadOfSilentlySkipped()
        {
            var bus = new TerunTopicBus();
            var contract = Contract("/health");
            var faults = new List<TerunTopicSubscriberFault>();
            bus.SubscriberFaulted += fault => faults.Add(fault);

            bus.Subscribe<string>("/health", _ => { });
            var payload = 1;

            bus.Publish(contract, 1UL, in payload, "source-a");
            bus.Publish(contract, 2UL, in payload, "source-a");

            Assert.Single(faults);
            Assert.Equal("/health", faults[0].Topic);
            Assert.Contains("incompatible subscriber type", faults[0].Exception.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void UnsubscribeClearsReportedFaultForNewSubscription()
        {
            var bus = new TerunTopicBus();
            var contract = Contract("/health");
            var faults = new List<TerunTopicSubscriberFault>();
            Action<TerunTopicEnvelope<int>> throwing = _ => throw new InvalidOperationException("boom");
            bus.SubscriberFaulted += fault => faults.Add(fault);

            bus.Subscribe("/health", throwing);
            var payload = 1;
            bus.Publish(contract, 1UL, in payload, "source-a");
            Assert.True(bus.Unsubscribe("/health", throwing));
            bus.Subscribe("/health", throwing);
            bus.Publish(contract, 2UL, in payload, "source-a");

            Assert.Equal(2, faults.Count);
        }

        [Fact]
        public void TransportResultsAndOrdinaryObserversUseIndependentPublishPaths()
        {
            var bus = new TerunTopicBus();
            var contract = Contract("/native/result");
            var observerCalls = 0;
            var transportCalls = 0;
            var faults = new List<TerunTopicSubscriberFault>();
            bus.SubscriberFaulted += faults.Add;
            bus.Subscribe<int>(
                contract.Topic,
                _ =>
                {
                    observerCalls++;
                    throw new InvalidOperationException("observer failure");
                });
            bus.Subscribe<string>(contract.Topic, _ => { });
            bus.SubscribeResult<int>(
                contract.Topic,
                "source",
                _ =>
                {
                    transportCalls++;
                    return true;
                });
            var payload = 7;

            var result = bus.PublishToResultSubscribers(
                contract,
                184UL,
                in payload,
                "source",
                9UL);

            Assert.Equal(1, result.Matched);
            Assert.Equal(1, result.Succeeded);
            Assert.Equal(0, result.Failed);
            Assert.True(result.AllSucceeded);
            Assert.Equal(0, observerCalls);
            Assert.Equal(1, transportCalls);

            bus.PublishToObservers(
                contract,
                184UL,
                in payload,
                "source",
                9UL);

            Assert.Equal(1, observerCalls);
            Assert.Equal(1, transportCalls);
            Assert.Equal(2, faults.Count);
            Assert.Contains(
                faults,
                fault => fault.Exception.Message.Contains(
                    "observer failure",
                    StringComparison.Ordinal));
            Assert.Contains(
                faults,
                fault => fault.Exception.Message.Contains(
                    "incompatible subscriber type",
                    StringComparison.Ordinal));
        }

        /// <summary>Topic bus isolates origins and throwing observers, enforces single-writer collisions, and bounded streams rate-limit and dispose displaced values exactly once.</summary>
        [Fact]
        public void TopicBusIsolatesOriginsObserversWritersAndStreamDisposesOnce()
        {
            var bus = new TerunTopicBus();
            var originContract = BusContract("/test/provider-origin", TerunTopicWriterPolicy.SingleWriter);
            var providerA = 0; var providerB = 0;
            bus.SubscribeResult<int>(originContract.Topic, "provider.a", _ => { providerA++; return true; });
            bus.SubscribeResult<int>(originContract.Topic, "provider.b", _ => { providerB++; return true; });
            var payload = 42;
            Assert.True(bus.PublishToResultSubscribers(originContract, 184UL, in payload, "provider.a", sequence: 7).AllSucceeded);
            Assert.True(bus.PublishToResultSubscribers(originContract, 185UL, in payload, "provider.b", sequence: 8).AllSucceeded);
            Assert.Equal(1, providerA);
            Assert.Equal(1, providerB);

            var obsContract = BusContract("/test/observer", TerunTopicWriterPolicy.SingleWriter);
            var observerCalls = 0; var targetCalls = 0;
            bus.Subscribe<int>(obsContract.Topic, _ => { observerCalls++; throw new InvalidOperationException("observer failure"); });
            bus.SubscribeResult<int>(obsContract.Topic, "provider.target", _ => { targetCalls++; return true; });
            bus.PublishToObservers(obsContract, 1UL, in payload, "local");
            Assert.True(bus.PublishToResultSubscribers(obsContract, 1UL, in payload, "provider.target").AllSucceeded);
            Assert.Equal(1, observerCalls);
            Assert.Equal(1, targetCalls);

            var single = BusContract("/test/single-writer", TerunTopicWriterPolicy.SingleWriter);
            var multi = BusContract("/test/multi-writer", TerunTopicWriterPolicy.MultiWriter);
            Assert.True(bus.Register(single, "writer.a").Accepted);
            Assert.False(bus.Register(single, "writer.b").Accepted);
            Assert.True(bus.Register(multi, "writer.a").Accepted);
            Assert.True(bus.Register(multi, "writer.b").Accepted);
            Assert.True(bus.IsRegistered(multi, "writer.a"));
            Assert.True(bus.IsRegistered(multi, "writer.b"));

            var defaults = new TerunStreamOptions();
            Assert.Equal(1024, defaults.Capacity);
            Assert.Equal(1000d, defaults.MaxInputHz);
            Assert.Equal(128, defaults.MaxBatch);
            Assert.Equal(TerunStreamOverflowPolicy.DropOldest, defaults.Overflow);
            Assert.Null(typeof(TerunStream<int>).GetProperty("Latest"));

            long ticks = 0;
            var disposed = new List<int>();
            using (var stream = new TerunStream<int>(new TerunStreamOptions(2, 10d, 2, TerunStreamOverflowPolicy.DropOldest), () => ticks, timestampFrequency: 100))
            {
                Assert.True(stream.TryAdmitInput());
                Assert.False(stream.TryAdmitInput());
                ticks = 10;
                Assert.True(stream.TryAdmitInput());
                stream.TryEnqueueOwnedAfterAdmission(1, disposed.Add);
                stream.TryEnqueueOwnedAfterAdmission(2, disposed.Add);
                ticks = 20;
                Assert.True(stream.TryAdmitInput());
                stream.TryEnqueueOwnedAfterAdmission(3, disposed.Add);
                Assert.Equal(new[] { 1 }, disposed);
                Assert.Equal(2, stream.Count);
                Assert.Equal(1L, stream.Stats.DroppedOldest);
                Assert.Equal(1L, stream.Stats.RateDropped);
                Assert.Equal(2L, stream.Stats.HighWater);
                Assert.True(stream.TryTakeLatest(out var latest) && latest.Value == 3);
                latest.Dispose();
                latest.Dispose();
                Assert.Equal(new[] { 1, 2, 3 }, disposed);
                Assert.Equal(0, stream.Count);
                Assert.Equal(1L, stream.Stats.Cleared);
                Assert.Equal(1L, stream.Stats.Taken);
            }
        }

        private static TerunTopicContract BusContract(string topic, TerunTopicWriterPolicy writerPolicy)
            => new TerunTopicContract(topic, "Demo.Value", "json", "int32", "demo-value-v1", TerunTopicVisibility.Exported, writerPolicy);
    }
}
