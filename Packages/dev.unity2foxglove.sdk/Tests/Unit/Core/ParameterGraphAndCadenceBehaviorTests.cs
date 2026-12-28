// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Core
// Purpose: Runtime behavior tests covering fixed-rate cadence scheduling, publisher rate policy, parameter token cloning and lookup, connection graph subscriber reuse, and metadata hashing.

using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    public sealed class ParameterGraphAndCadenceBehaviorTests
    {
        [Fact]
        public void FixedRatePublishSchedulerPublishesOnFirstUseAndRespectsDueBoundary()
        {
            var state = default(FixedRatePublishState);
            Assert.True(FixedRatePublishScheduler.ShouldPublish(0d, 10f, ref state, nonPositivePublishesEveryFrame: false));
            Assert.False(FixedRatePublishScheduler.ShouldPublish(0.05d, 10f, ref state, nonPositivePublishesEveryFrame: false));
            Assert.True(FixedRatePublishScheduler.ShouldPublish(0.1d, 10f, ref state, nonPositivePublishesEveryFrame: false));
            Assert.False(FixedRatePublishScheduler.ShouldPublish(0.11d, 0f, ref state, nonPositivePublishesEveryFrame: false));
            Assert.True(FixedRatePublishScheduler.ShouldPublish(0.12d, 0f, ref state, nonPositivePublishesEveryFrame: true));
        }

        [Fact]
        public void PublisherRatePolicyResolvesManagerDefaultAndLocalOverride()
        {
            Assert.Equal(15f, PublisherRatePolicy.Resolve(PublisherRateSource.UseManagerDefault, 15f, 3f, hasManager: true));
            Assert.Equal(3f, PublisherRatePolicy.Resolve(PublisherRateSource.UseManagerDefault, 15f, 3f, hasManager: false));
            Assert.Equal(3f, PublisherRatePolicy.Resolve(PublisherRateSource.OverrideLocal, 15f, 3f, hasManager: true));
            Assert.Equal(0f, PublisherRatePolicy.Resolve(PublisherRateSource.OverrideLocal, 15f, 0f, hasManager: true));
        }

        [Fact]
        public void ParameterStoreTryNormalizeValueForTypeClonesScalarAndArrayTokens()
        {
            var scalar = new JValue(42.5);
            Assert.True(FoxgloveParameterStore.TryNormalizeValueForType("number", scalar, out var normalizedScalar));
            Assert.NotSame(scalar, normalizedScalar);
            Assert.Equal(42.5, normalizedScalar.Value<double>());

            var sourceItem = new JValue(1.5);
            var sourceArray = new JArray(sourceItem, new JValue(2.5));
            Assert.True(FoxgloveParameterStore.TryNormalizeValueForType("number[]", sourceArray, out var normalizedArray));
            Assert.NotSame(sourceArray, normalizedArray);
            var copyArray = Assert.IsType<JArray>(normalizedArray);
            Assert.NotSame(sourceItem, copyArray[0]);
            sourceItem.Value = 99.0;
            sourceArray.Add(new JValue(3.5));
            Assert.Equal(2, copyArray.Count);
            Assert.Equal(1.5, copyArray[0].Value<double>());
        }

        [Fact]
        public void ParameterStoreGetWireParametersByReadOnlyListReturnsMatchingEntries()
        {
            var store = new FoxgloveParameterStore();
            store.Register("alpha", new JValue(1.0), "number", writable: true);
            store.Register("beta", new JValue("ok"), "string", writable: false);

            var lookupNames = new List<string> { "beta", "missing", "alpha" };
            var results = store.GetWireParameters((IReadOnlyList<string>)lookupNames);

            Assert.Equal(2, results.Count);
            Assert.Equal("beta", results[0].Name);
            Assert.Equal("alpha", results[1].Name);
        }

        /// <summary>Observers and readers get copies, so changing them does not change the stored value.</summary>
        [Fact]
        public void ParameterStoreKeepsItsValueWhenObserversAndReadersChangeTheirCopies()
        {
            var store = new FoxgloveParameterStore();
            store.OnParameterChanged += (_, value, _) => ((JArray)value).Add(999);
            store.Register("/values", new JArray(1, 2), "number[]", writable: true);

            ((JArray)store.GetWireParameter("/values").Value).Add(3);

            Assert.Equal(new[] { 1, 2 }, store.GetWireParameter("/values").Value.ToObject<int[]>());
        }

        /// <summary>Unknown types fail, and the short name bool is stored as boolean.</summary>
        [Fact]
        public void ParameterStoreRejectsUnknownTypesAndNormalizesBool()
        {
            var store = new FoxgloveParameterStore();
            Assert.False(FoxgloveParameterStore.TryNormalizeValueForType("int64", new JArray(1), out _));
            Assert.Throws<ArgumentException>(() => store.Register("/bad", new JValue(1), "int64", writable: true));
            Assert.Null(store.GetWireParameter("/bad"));

            store.Register("/enabled", new JValue(true), "bool", writable: true);
            var enabled = store.GetWireParameter("/enabled");
            Assert.Equal("boolean", enabled.Type);
            Assert.Equal(JTokenType.Boolean, enabled.Value.Type);
        }

        /// <summary>The graph rejects entries without a topic name or an identifier and stays empty.</summary>
        [Fact]
        public void ConnectionGraphRegistryRejectsMissingNamesAndIdentifiers()
        {
            var graph = new ConnectionGraphRegistry();
            Assert.ThrowsAny<ArgumentException>(() => graph.AddPublishedTopic(null, "publisher"));
            Assert.ThrowsAny<ArgumentException>(() => graph.AddSubscribedTopic("/topic", null));

            var snapshot = graph.GetSnapshot();
            Assert.Empty(snapshot.PublishedTopics);
            Assert.Empty(snapshot.SubscribedTopics);
        }

        [Fact]
        public void ConnectionGraphRegistryCopySubscribersToClearsAndReusesCallerList()
        {
            var graph = new ConnectionGraphRegistry();
            graph.SubscribeAndGetSnapshot(10u);
            graph.SubscribeAndGetSnapshot(20u);

            var destination = new List<uint> { 999u, 888u };
            graph.CopySubscribersTo(destination);

            Assert.Equal(2, destination.Count);
            Assert.Contains(10u, destination);
            Assert.Contains(20u, destination);
            Assert.DoesNotContain(999u, destination);

            graph.Unsubscribe(10u);
            graph.CopySubscribersTo(destination);
            Assert.Equal(new[] { 20u }, destination);
        }

        [Fact]
        public void TopicMetadataEmitterSha256HexMatchesKnownVectorAndHandlesRepeatedCalls()
        {
            const string expectedAbc = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
            const string expectedEmpty = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

            Assert.Equal(expectedAbc, TopicMetadataEmitter.Sha256Hex("abc"));
            Assert.Equal(expectedEmpty, TopicMetadataEmitter.Sha256Hex(string.Empty));
            Assert.Equal(expectedAbc, TopicMetadataEmitter.Sha256Hex("abc"));
            Assert.Equal(TopicMetadataEmitter.Sha256Hex("γεια"), TopicMetadataEmitter.Sha256Hex("γεια"));
        }
    }
}
