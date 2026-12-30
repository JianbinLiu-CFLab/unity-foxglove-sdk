// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Core
// Purpose: Runtime behavior tests covering fixed-rate cadence scheduling, publisher rate policy, parameter token cloning and lookup, connection graph subscriber reuse, and metadata hashing.

using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Transport;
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

        /// <summary>FixedRatePublishScheduler holds target rates across frame rates, avoids burst catch-up after stalls, and resets on rate changes.</summary>
        [Fact]
        public void FixedRatePublishSchedulerMatchesTargetRatesWithoutStallBurst()
        {
            Assert.False(typeof(FixedRatePublishState).IsByRefLike);
            Assert.Equal(200, SimulatePublishes(20f, 60d, 10d, true));
            Assert.InRange(SimulatePublishes(20f, 50d, 10d, true), 195, 205);
            Assert.InRange(SimulatePublishes(20f, 21d, 10d, true), 195, 212);
            Assert.InRange(SimulatePublishes(20f, 15d, 10d, true), 145, 155);

            var stallState = default(FixedRatePublishState);
            Assert.True(FixedRatePublishScheduler.ShouldPublish(0d, 20f, ref stallState, true));
            Assert.True(FixedRatePublishScheduler.ShouldPublish(1d, 20f, ref stallState, true));
            Assert.False(FixedRatePublishScheduler.ShouldPublish(1.001d, 20f, ref stallState, true));

            var nonPositiveState = default(FixedRatePublishState);
            Assert.True(FixedRatePublishScheduler.ShouldPublish(0d, 0f, ref nonPositiveState, true));
            Assert.False(FixedRatePublishScheduler.ShouldPublish(0d, 0f, ref nonPositiveState, false));

            var resetState = default(FixedRatePublishState);
            Assert.True(FixedRatePublishScheduler.ShouldPublish(0d, 10f, ref resetState, true));
            Assert.False(FixedRatePublishScheduler.ShouldPublish(0.01d, 10f, ref resetState, true));
            Assert.True(FixedRatePublishScheduler.ShouldPublish(0.01d, 20f, ref resetState, true));
        }

        /// <summary>Stale FixedRatePublishState suppresses publishing after time resets until the state is cleared.</summary>
        [Fact]
        public void FixedRatePublishSchedulerRequiresResetAfterTimeReset()
        {
            var staleState = new FixedRatePublishState
            {
                HasSchedule = true,
                LastRateHz = 10f,
                NextDueSec = 100.1d
            };

            Assert.False(FixedRatePublishScheduler.ShouldPublish(0d, 10f, ref staleState, nonPositivePublishesEveryFrame: true));

            staleState = default;
            Assert.True(FixedRatePublishScheduler.ShouldPublish(0d, 10f, ref staleState, nonPositivePublishesEveryFrame: true));
        }

        /// <summary>Parameter store applies per-type defaults, rejects mismatched client writes, removes unregistered entries, and warns on bad registrations.</summary>
        [Fact]
        public void ParameterStoreDefaultsRejectsMismatchedClientWritesAndUnregisters()
        {
            var store = new FoxgloveParameterStore();
            store.Register("/n", null, "number", writable: true);
            store.Register("/s", null, "string", writable: true);
            store.Register("/b", null, "boolean", writable: true);
            store.Register("/a", null, "number[]", writable: true);

            Assert.Equal(JTokenType.Integer, store.GetWireParameter("/n").Value.Type);
            Assert.Equal(0, (int)store.GetWireParameter("/n").Value);
            Assert.Equal(JTokenType.String, store.GetWireParameter("/s").Value.Type);
            Assert.Equal(string.Empty, (string)store.GetWireParameter("/s").Value);
            Assert.Equal(JTokenType.Boolean, store.GetWireParameter("/b").Value.Type);
            Assert.False((bool)store.GetWireParameter("/b").Value);
            Assert.Equal(JTokenType.Array, store.GetWireParameter("/a").Value.Type);
            Assert.False(store.GetWireParameter("/a").Value.HasValues);

            Assert.False(store.TrySetFromClient("/b", JToken.FromObject(1)));
            Assert.True(store.Unregister("/b"));
            Assert.Null(store.GetWireParameter("/b"));
            Assert.False(store.TrySetFromClient("/b", JToken.FromObject(true)));

            var logger = new CapturingParameterLogger();
            var warningStore = new FoxgloveParameterStore(logger);
            warningStore.Register("/bad", JToken.FromObject(1), "boolean", writable: true);
            Assert.Equal(1, logger.WarningCount);
            Assert.Contains("/bad", logger.LastWarning, StringComparison.Ordinal);
            Assert.Contains("boolean", logger.LastWarning, StringComparison.Ordinal);
            Assert.Equal(JTokenType.Boolean, warningStore.GetWireParameter("/bad").Value.Type);
        }

        [Fact]
        public void BroadcastParameterValuesIsolatesSubscribersAcrossDisjointUpdates()
        {
            var transport = new RecordingParameterTransport();
            var store = new FoxgloveParameterStore();
            store.Register("a", new JValue(1.0), "number", writable: true);
            store.Register("b", new JValue(2.0), "number", writable: true);
            using var session = new FoxgloveSession("test", transport, logger: new CapturingParameterLogger(), paramStore: store);
            transport.RaiseText(1, "{\"op\":\"subscribeParameterUpdates\",\"parameterNames\":[\"a\"]}");
            transport.RaiseText(2, "{\"op\":\"subscribeParameterUpdates\",\"parameterNames\":[\"b\"]}");
            transport.Sent.Clear();

            session.BroadcastParameterValues(new[] { "a" });
            var firstRecipients = transport.Sent.Select(m => m.ClientId).ToArray();
            Assert.Equal(new uint[] { 1 }, firstRecipients);

            transport.Sent.Clear();
            session.BroadcastParameterValues(new[] { "b" });
            var secondRecipients = transport.Sent.Select(m => m.ClientId).ToArray();
            Assert.Equal(new uint[] { 2 }, secondRecipients);
        }

        private static int SimulatePublishes(float rateHz, double frameHz, double seconds, bool nonPositivePublishesEveryFrame)
        {
            var state = default(FixedRatePublishState);
            var publishes = 0;
            var frames = (int)Math.Ceiling(frameHz * seconds);
            for (var frame = 0; frame < frames; frame++)
            {
                var nowSec = frame / frameHz;
                if (nowSec >= seconds)
                    break;
                if (FixedRatePublishScheduler.ShouldPublish(nowSec, rateHz, ref state, nonPositivePublishesEveryFrame))
                    publishes++;
            }

            return publishes;
        }

        private sealed class CapturingParameterLogger : IFoxgloveLogger
        {
            public int WarningCount { get; private set; }
            public string LastWarning { get; private set; } = string.Empty;

            public void LogInfo(string message) { }

            public void LogWarning(string message)
            {
                WarningCount++;
                LastWarning = message ?? string.Empty;
            }

            public void LogError(string message) { }
        }

        private sealed class RecordingParameterTransport : IFoxgloveTransport
        {
            public readonly List<(uint ClientId, string Text)> Sent = new();
            public bool IsRunning => true;
            public event Action<uint> OnClientConnected;
            public event Action<uint> OnClientDisconnected;
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived;
            public void RaiseText(uint clientId, string json) => OnTextReceived?.Invoke(clientId, json);
            public void Start(string host, int port) { }
            public void Stop() { }
            public void Dispose() { }
            public void SendText(uint clientId, string json) => Sent.Add((clientId, json));
            public void SendBinary(uint clientId, byte[] data) { }
            public void BroadcastText(string json) { }
            public void BroadcastBinary(byte[] data) { }
        }
    }
}
