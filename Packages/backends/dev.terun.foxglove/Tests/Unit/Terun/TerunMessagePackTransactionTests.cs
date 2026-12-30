// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Schemas.MsgPack;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.Terun
{
    public sealed class TerunMessagePackTransactionTests
    {
        [Fact]
        [Trait("Phase", "185-C")]
        public void StreamReservationIsSingleFlightAndConsumesRateOnCancel()
        {
            long now = 100;
            var stream = new TerunStream<OwnedProbe>(
                new TerunStreamOptions(
                    capacity: 1,
                    maxBatch: 1,
                    maxInputHz: 10,
                    overflow: TerunStreamOverflowPolicy.DropNewest),
                () => now,
                timestampFrequency: 1000);
            var ingress =
                Assert.IsAssignableFrom<ITerunStreamInputIngress<OwnedProbe>>(
                    stream);

            Assert.True(ingress.TryReserveInput(out var first));
            Assert.False(ingress.TryReserveInput(out _));
            ingress.CancelInput(first);
            Assert.False(ingress.TryReserveInput(out _));

            now += 100;
            Assert.True(ingress.TryReserveInput(out var second));
            var probe = new OwnedProbe();
            Assert.True(
                ingress.CommitOwnedInput(
                    second,
                    probe,
                    value => value.Dispose()));
            Assert.True(stream.TryTake(out var sample));
            sample.Dispose();
            Assert.Equal(1, probe.DisposeCount);
        }

        [Fact]
        [Trait("Phase", "185-C")]
        public void CommitAfterDisposeRejectsAndReleasesExactlyOnce()
        {
            var stream = new TerunStream<OwnedProbe>();
            var ingress =
                (ITerunStreamInputIngress<OwnedProbe>)stream;
            Assert.True(ingress.TryReserveInput(out var reservation));
            stream.Dispose();
            var probe = new OwnedProbe();

            Assert.False(
                ingress.CommitOwnedInput(
                    reservation,
                    probe,
                    value => value.Dispose()));
            Assert.Equal(1, probe.DisposeCount);
            Assert.Equal(0, stream.Count);
        }

        [Fact]
        [Trait("Phase", "185-C")]
        public void CommitAfterCancelRejectsAndReleasesExactlyOnce()
        {
            var stream = new TerunStream<OwnedProbe>();
            var ingress = (ITerunStreamInputIngress<OwnedProbe>)stream;
            Assert.True(ingress.TryReserveInput(out var reservation));
            ingress.CancelInput(reservation);
            var probe = new OwnedProbe();

            Assert.False(
                ingress.CommitOwnedInput(
                    reservation,
                    probe,
                    value => value.Dispose()));
            Assert.Equal(1, probe.DisposeCount);
            Assert.Equal(0, stream.Count);
        }

        [Theory]
        [Trait("Phase", "185-C")]
        [InlineData(TerunStreamOverflowPolicy.DropNewest)]
        [InlineData(TerunStreamOverflowPolicy.DropOldest)]
        public void ReservedCommitAppliesOverflowWithExactlyOnceOwnership(
            TerunStreamOverflowPolicy overflow)
        {
            long now = 100;
            var stream = new TerunStream<OwnedProbe>(
                new TerunStreamOptions(
                    capacity: 1,
                    maxInputHz: 1000,
                    maxBatch: 1,
                    overflow),
                () => now,
                timestampFrequency: 1000);
            var ingress = (ITerunStreamInputIngress<OwnedProbe>)stream;
            var first = new OwnedProbe();
            var second = new OwnedProbe();

            Assert.True(ingress.TryReserveInput(out var firstReservation));
            Assert.True(
                ingress.CommitOwnedInput(
                    firstReservation,
                    first,
                    value => value.Dispose()));
            now++;
            Assert.True(ingress.TryReserveInput(out var secondReservation));
            var secondAccepted = ingress.CommitOwnedInput(
                secondReservation,
                second,
                value => value.Dispose());

            if (overflow == TerunStreamOverflowPolicy.DropNewest)
            {
                Assert.False(secondAccepted);
                Assert.Equal(0, first.DisposeCount);
                Assert.Equal(1, second.DisposeCount);
            }
            else
            {
                Assert.True(secondAccepted);
                Assert.Equal(1, first.DisposeCount);
                Assert.Equal(0, second.DisposeCount);
            }

            Assert.True(stream.TryTake(out var sample));
            Assert.Same(
                overflow == TerunStreamOverflowPolicy.DropNewest
                    ? first
                    : second,
                sample.Value);
            sample.Dispose();
            Assert.Equal(1, first.DisposeCount);
            Assert.Equal(1, second.DisposeCount);
        }

        [Fact]
        [Trait("Phase", "185-C")]
        public void RouterFreezesPayloadLimitAndUsesTransactionalIndexSpace()
        {
            const string topic = "/phase185/frozen";
            var source = new TransactionSource(topic);
            var router = new TerunInputRouter(maxPayloadBytes: 4)
            {
                DefaultSubscriptionEncoding = TerunEncoding.MessagePack,
                DefaultSubscribeTransportId =
                    FoxgloveWebSocketTransport.Id
            };
            RegisterManifest(source, topic);
            try
            {
                router.Register(source);
                router.MaxPayloadBytes = 64;

                Assert.Equal(
                    TerunInputDispatchStatus.PayloadTooLarge,
                    router.Dispatch(
                        topic,
                        new byte[5],
                        "msgpack",
                        1d).Status);
                Assert.Equal(0, source.LegacyStageCount);
                Assert.Equal(0, source.TransactionStageCount);

                router.Unregister(source);
                Assert.Equal(new[] { 0 }, source.ClearedTransactions);
                router.Register(source);

                Assert.Equal(
                    TerunInputDispatchStatus.Staged,
                    router.Dispatch(
                        topic,
                        new byte[5],
                        "msgpack",
                        2d).Status);
                Assert.Equal(0, source.LegacyStageCount);
                Assert.Equal(1, source.TransactionStageCount);
                Assert.Equal(64, source.LastLimits.MaxStringBytes);
            }
            finally
            {
                router.Unregister(source);
                TerunSchemaInfoRegistry.ClearForTests();
            }
        }

        private static void RegisterManifest(
            TransactionSource source,
            string topic)
        {
            TerunSchemaInfoRegistry.ClearForTests();
            var declaringType = source.GetType().FullName!.Replace('+', '.');
            TerunSchemaInfoRegistry.RegisterGenerated(
                new TerunSchemaManifestInfo(
                    5,
                    "Unity2Foxglove",
                    "Terun",
                    1,
                    "phase185-transaction",
                    "phase185-transaction",
                    new[]
                    {
                        new TerunSchemaTypeInfo(
                            declaringType,
                            new[]
                            {
                                new TerunSchemaContractInfo(
                                    declaringType,
                                    topic,
                                    string.Empty,
                                    "msgpack",
                                    "msgpack",
                                    "msgpack",
                                    "policy",
                                    "FixedRate",
                                    10f,
                                    0f,
                                    Array.Empty<TerunSchemaFieldInfo>(),
                                    flow: "Subscribe",
                                    subscribeAvailable: true)
                            })
                    }));
        }

        private sealed class TransactionSource :
            IFoxgloveInputSource,
            IFoxgloveTransactionalInputSource
        {
            private readonly FoxgloveInputTopicInfo _topic;

            internal TransactionSource(string topic)
            {
                _topic = new FoxgloveInputTopicInfo(
                    topic,
                    TerunEncoding.MessagePack,
                    TerunFlow.Subscribe,
                    publishTransportIds: null,
                    subscribeTransportId:
                        FoxgloveWebSocketTransport.Id,
                    hasExplicitEncoding: true,
                    supportsWebSocket: true,
                    deliveryPolicy:
                        TerunDeliveryPolicy.ProviderDefault,
                    hasExplicitDeliveryPolicy: false);
            }

            internal int LegacyStageCount { get; private set; }
            internal int TransactionStageCount { get; private set; }
            internal FoxgloveMsgPackReadLimits LastLimits { get; private set; }
            internal List<int> ClearedTransactions { get; } = new();

            public int FoxgloveInput_TopicCount => 1;
            public FoxgloveInputTopicInfo FoxgloveInput_GetTopic(int index)
                => _topic;
            public bool FoxgloveInput_TryStage(
                int topicIndex,
                byte[] payload,
                string encoding,
                out string error)
            {
                LegacyStageCount++;
                error = string.Empty;
                return true;
            }
            public int FoxgloveInput_Flush(
                double nowSeconds,
                int inheritedSubscribeRateHz)
                => 0;

            public int FoxgloveInput_TransactionCount => 1;
            public FoxgloveInputTopicInfo FoxgloveInput_GetTransaction(
                int transactionIndex)
                => _topic;
            public bool FoxgloveInput_TryStageTransaction(
                int transactionIndex,
                byte[] payload,
                FoxgloveMsgPackReadLimits limits,
                out string error)
            {
                TransactionStageCount++;
                LastLimits = limits;
                error = string.Empty;
                return true;
            }
            public void FoxgloveInput_ClearTransaction(int transactionIndex)
                => ClearedTransactions.Add(transactionIndex);
        }

        private sealed class OwnedProbe : IDisposable
        {
            internal int DisposeCount { get; private set; }
            public void Dispose() => DisposeCount++;
        }
    }
}
