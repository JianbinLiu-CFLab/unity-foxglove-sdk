#if MANAGER_PRODUCTION_BOUNDARY
// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Manager
// Purpose: Demand checks, publish helpers and warnings of the publisher base class.

using System;
using Unity.FoxgloveSDK.Components;
using UnityEngine;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Manager
{
    public sealed class PublisherBasePublishingTests : IDisposable
    {
        private readonly FoxgloveManager _manager = new FoxgloveManager { HasOrdinaryTransportDemand = true };
        private readonly ProbePublisher _publisher;

        public PublisherBasePublishingTests()
        {
            Debug.Reset();
            _publisher = new ProbePublisher(_manager) { TopicForTest = "/probe" };
        }

        public void Dispose() => Debug.Reset();

        [Theory]
        [InlineData(GlobalEncoding.Json, "json")]
        [InlineData(GlobalEncoding.Protobuf, "protobuf")]
        [InlineData(GlobalEncoding.MsgPack, "msgpack")]
        public void OnlyTheSelectedEncodingIsPublished(GlobalEncoding selected, string expected)
        {
            _manager.DefaultPublisherEncoding = selected;

            _publisher.PublishJsonForTest();
            _publisher.PublishProtoForTest();
            _publisher.PublishMsgPackForTest();

            Assert.Equal(new[] { expected }, _manager.PublishedEncodingsForTest);
            Assert.Equal(2, Debug.WarningCount);
        }

        [Fact]
        public void RepeatedEncodingMismatchWarnsOnce()
        {
            for (var i = 0; i < 3; i++)
                _publisher.PublishProtoForTest();

            Assert.Empty(_manager.PublishedEncodingsForTest);
            Assert.Equal(1, Debug.WarningCount);
            Assert.Contains("resolved to JSON but attempted to publish Protobuf", Debug.LastWarning, StringComparison.Ordinal);
            _publisher.PublishMsgPackForTest();
            Assert.Equal(2, Debug.WarningCount);
        }

        [Fact]
        public void EncodingFallbackWarnsOnceAndPublishesTheSupportedEncoding()
        {
            _publisher.SupportsOnlyJson = true;
            _manager.DefaultPublisherEncoding = GlobalEncoding.Protobuf;

            for (var i = 0; i < 2; i++)
            {
                Assert.True(_publisher.ShouldPrepareForTest());
                _publisher.PublishJsonForTest();
            }

            Assert.Equal(new[] { "json", "json" }, _manager.PublishedEncodingsForTest);
            Assert.Equal(1, Debug.WarningCount);
            Assert.Contains("does not support Protobuf; publishing JSON", Debug.LastWarning, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData(GlobalEncoding.Json)]
        [InlineData(GlobalEncoding.Protobuf)]
        [InlineData(GlobalEncoding.MsgPack)]
        public void PayloadIsPreparedOnlyForAnOutputWithDemand(GlobalEncoding encoding)
        {
            _manager.DefaultPublisherEncoding = encoding;
            Assert.Equal((true, true, true), _publisher.ShouldPrepareAnyForTest());
            Assert.True(_publisher.ShouldPrepareForTest());

            _manager.HasWebSocketDemandForTest = false;
            Assert.Equal((true, false, true), _publisher.ShouldPrepareAnyForTest());
            Assert.False(_publisher.ShouldPrepareForTest());

            _manager.HasOrdinaryTransportDemand = false;
            Assert.Equal((false, false, false), _publisher.ShouldPrepareAnyForTest());

            _manager.HasWebSocketDemandForTest = true;
            _manager.HasOrdinaryTransportDemand = false;
            Assert.Equal((true, true, false), _publisher.ShouldPrepareAnyForTest());
            Assert.True(_publisher.ShouldPrepareForTest());
            Assert.Equal(0, Debug.WarningCount);
        }

        [Fact]
        public void PayloadIsNotPreparedForAnotherEncodingThanTheSelectedOne()
        {
            Assert.True(_publisher.ShouldPrepareForTest(PublisherEffectiveEncoding.Json));
            Assert.False(_publisher.ShouldPrepareForTest(PublisherEffectiveEncoding.Protobuf));
            Assert.Equal(1, Debug.WarningCount);
        }

        [Fact]
        public void PublisherWithoutATopicWarnsOnceAndPublishesNothing()
        {
            _publisher.TopicForTest = " ";

            Assert.Equal((false, false, false), _publisher.ShouldPrepareAnyForTest());
            _publisher.PublishAllForTest();

            AssertNothingPublished();
            Assert.Equal(1, Debug.WarningCount);
            Assert.Contains("Topic is empty", Debug.LastWarning, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData(GlobalEncoding.Json)]
        [InlineData(GlobalEncoding.Protobuf)]
        [InlineData(GlobalEncoding.MsgPack)]
        public void ReplayOfTheManagerStopsEveryOutput(GlobalEncoding encoding)
        {
            _manager.DefaultPublisherEncoding = encoding;
            _manager.SuppressLivePublishersForReplay = true;

            Assert.Equal((false, false, false), _publisher.ShouldPrepareAnyForTest());
            _publisher.PublishAllForTest();

            AssertNothingPublished();
            Assert.Equal(0, Debug.WarningCount);
        }

        [Fact]
        public void RejectedProviderPayloadWarnsOncePerSchema()
        {
            _manager.OrdinaryTransportResultForTest = new TerunOrdinaryTransportFanoutResult(1, 0, 1, 0, 0);

            _publisher.PublishOrdinaryForTest("schema.one");
            _publisher.PublishOrdinaryForTest("schema.one");
            Assert.Equal(1, Debug.WarningCount);
            Assert.Contains("Provider fanout rejected logical schema 'schema.one'", Debug.LastWarning, StringComparison.Ordinal);

            _publisher.PublishOrdinaryForTest("schema.two");
            Assert.Equal(2, Debug.WarningCount);
            Assert.Equal(3, _manager.OrdinaryTransportPublishCalls);
        }

        private void AssertNothingPublished()
        {
            Assert.Empty(_manager.PublishedEncodingsForTest);
            Assert.Equal(0, _manager.OrdinaryTransportPublishCalls);
        }

        private sealed class ProbePublisher : FoxglovePublisherBase
        {
            public ProbePublisher(FoxgloveManager manager) => _manager = manager;

            public string TopicForTest { set => _topic = value; }
            public bool SupportsOnlyJson { get; set; }
            public override bool SupportsProtobufEncoding => !SupportsOnlyJson;
            public override bool SupportsMsgPackEncoding => !SupportsOnlyJson;
            protected override string SchemaName => "tests.probe";

            public bool ShouldPrepareForTest() => ShouldPreparePublishPayload();
            public bool ShouldPrepareForTest(PublisherEffectiveEncoding encoding) => ShouldPreparePublishPayload(encoding);

            public (bool Any, bool WebSocket, bool Ordinary) ShouldPrepareAnyForTest()
            {
                var any = ShouldPrepareAnyPublishPayload(out var webSocket, out var ordinary, out _);
                return (any, webSocket, ordinary);
            }

            public void PublishJsonForTest() => Publish(new object(), 1UL);
            public void PublishProtoForTest() => PublishProto(Array.Empty<byte>(), 1UL);
            public void PublishMsgPackForTest() => PublishMsgPack(Array.Empty<byte>(), 1UL);
            public void PublishOrdinaryForTest(string schema) => PublishOrdinaryTransport(new object(), schema, 1UL);

            public void PublishAllForTest()
            {
                PublishJsonForTest();
                PublishProtoForTest();
                PublishMsgPackForTest();
                PublishOrdinaryForTest("tests.probe");
            }
        }
    }
}
#endif
