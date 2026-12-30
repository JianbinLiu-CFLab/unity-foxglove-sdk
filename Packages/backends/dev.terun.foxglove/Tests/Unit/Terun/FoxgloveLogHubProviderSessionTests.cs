// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Runtime regressions for frozen Provider selection and hidden MCAP semantics.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Terun;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed class FoxgloveLogHubProviderSessionTests
    {
        private static readonly FieldInfo InstanceField =
            typeof(FoxgloveLogHub).GetField(
                "_instance",
                BindingFlags.Static | BindingFlags.NonPublic);

        private static readonly FieldInfo ManagerField =
            typeof(FoxgloveLogHub).GetField(
                "_manager",
                BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly MethodInfo AddSourceMethod =
            typeof(FoxgloveLogHub).GetMethod(
                "AddSourceNow",
                BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly MethodInfo TryPublishMethod =
            typeof(FoxgloveLogHub).GetMethod(
                "TryPublish",
                BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly FieldInfo SourcesField =
            typeof(FoxgloveLogHub).GetField(
                "_sources",
                BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly FieldInfo IteratingField =
            typeof(FoxgloveLogHub).GetField(
                "_iterating",
                BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly MethodInfo ApplyDeferredMethod =
            typeof(FoxgloveLogHub).GetMethod(
                "ApplyDeferred",
                BindingFlags.Instance | BindingFlags.NonPublic);

        [Theory]
        [InlineData(TerunEncoding.JSON, "msgpack")]
        [InlineData(TerunEncoding.MessagePack, "json")]
        public void InheritedPublishUsesFrozenWebSocketSelection(
            TerunEncoding frozenEncoding, string sourceEncoding)
        {
            using var fixture = new Fixture(
                activeProviderIds: new[]
                {
                    FoxgloveWebSocketTransport.TransportId
                },
                nextSessionProviderIds: new[]
                {
                    new TerunTransportId("unity2foxglove.r2fu")
                },
                frozenEncoding: frozenEncoding,
                sourceEncoding: sourceEncoding);

            Assert.True(fixture.Publish());
            Assert.Equal(1, fixture.Source.WebSocketPublishes);
            Assert.Equal(0, fixture.Source.RecordingReadinessChecks);
            Assert.Equal(0, fixture.Source.RecordingPublishes);
            Assert.Equal(1, fixture.Source.WebSocketEncodingSets);
            Assert.Equal((0, frozenEncoding), fixture.Source.EncodingAtCapture);
        }

        [Fact]
        public void HiddenRecordingCannotConsumeUnavailableSelectedProvider()
        {
            using var fixture = new Fixture(
                activeProviderIds: new[]
                {
                    new TerunTransportId("unity2foxglove.r2fu")
                },
                nextSessionProviderIds: new[]
                {
                    FoxgloveWebSocketTransport.TransportId
                });

            Assert.False(fixture.Publish());
            Assert.Equal(0, fixture.Source.WebSocketPublishes);
            Assert.Equal(1, fixture.Source.RecordingReadinessChecks);
            Assert.Equal(1, fixture.Source.RecordingPublishes);
            Assert.Equal(1, fixture.Source.CaptureEnds);
            Assert.Equal(0, fixture.Source.WebSocketEncodingSets);
        }

        [Fact]
        public void HiddenRecordingDoesNotRepeatForUnchangedPendingChange()
        {
            using var fixture = new Fixture(
                activeProviderIds: new[]
                {
                    new TerunTransportId("unity2foxglove.r2fu")
                },
                nextSessionProviderIds: new[]
                {
                    FoxgloveWebSocketTransport.TransportId
                },
                policy: TerunPolicy.Change);

            Assert.False(fixture.Publish(explicitTrigger: false));
            Assert.False(fixture.Publish(explicitTrigger: false));
            Assert.Equal(1, fixture.Source.RecordingPublishes);
            Assert.Equal(1, fixture.Source.RecordingReadinessChecks);
            Assert.Equal(1, fixture.Source.RecordingPolicyMarks);

            fixture.Source.Revision++;
            Assert.False(fixture.Publish(explicitTrigger: false));
            Assert.Equal(2, fixture.Source.RecordingPublishes);
            Assert.Equal(2, fixture.Source.RecordingReadinessChecks);
            Assert.Equal(2, fixture.Source.RecordingPolicyMarks);
        }

        [Fact]
        public void ProviderlessDeclarationMayReportRecordingOnlySuccess()
        {
            using var fixture = new Fixture(
                activeProviderIds: Array.Empty<TerunTransportId>(),
                nextSessionProviderIds: new[]
                {
                    FoxgloveWebSocketTransport.TransportId
                });

            Assert.True(fixture.Publish());
            Assert.Equal(0, fixture.Source.WebSocketPublishes);
            Assert.Equal(1, fixture.Source.RecordingReadinessChecks);
            Assert.Equal(1, fixture.Source.RecordingPublishes);
            Assert.Equal(0, fixture.Source.WebSocketEncodingSets);
        }

        [Fact]
        public void MissingFrozenTransportSessionCannotFallbackToNextWebSocketSelection()
        {
            using var fixture = new Fixture(
                activeProviderIds: new[]
                {
                    FoxgloveWebSocketTransport.TransportId
                },
                nextSessionProviderIds: new[]
                {
                    FoxgloveWebSocketTransport.TransportId
                },
                hasFrozenTransportSession: false);

            Assert.False(fixture.Publish());
            Assert.Equal(0, fixture.Source.WebSocketPublishes);
            Assert.Equal(1, fixture.Source.RecordingReadinessChecks);
            Assert.Equal(1, fixture.Source.RecordingPublishes);
            Assert.Equal(0, fixture.Source.WebSocketEncodingSets);
        }

        [Fact]
        public void RosOnlyInheritedPublishRegistersAdditiveSinkAsSelectedEncoding()
        {
            using var fixture = new Fixture(
                activeProviderIds: new[]
                {
                    new TerunTransportId("unity2foxglove.r2fu")
                },
                nextSessionProviderIds: new[]
                {
                    FoxgloveWebSocketTransport.TransportId
                },
                addSink: true);

            var registered =
                Assert.Single(fixture.Sink.Registered);
            Assert.Equal("msgpack", registered.Encoding);
            Assert.True(fixture.Publish());
            var published =
                Assert.Single(fixture.Sink.Published);
            Assert.Equal("msgpack", published.Encoding);
            Assert.Equal(0, fixture.Source.WebSocketPublishes);
            Assert.Equal(0, fixture.Source.WebSocketEncodingSets);
        }

        [Fact]
        public void ReentrantTriggerDefersRegistrationUntilSourceEnumerationCompletes()
        {
            using var fixture = new Fixture(
                activeProviderIds: new[]
                {
                    FoxgloveWebSocketTransport.TransportId
                },
                nextSessionProviderIds: new[]
                {
                    FoxgloveWebSocketTransport.TransportId
                });
            Assert.NotNull(SourcesField);
            Assert.NotNull(IteratingField);
            Assert.NotNull(ApplyDeferredMethod);

            var sources = Assert.IsAssignableFrom<IDictionary>(
                SourcesField.GetValue(fixture.Hub));
            var enumerator = sources.GetEnumerator();
            Assert.True(enumerator.MoveNext());
            var deferred = new RecordingSource(
                TerunTopicVisibility.LocalOnly,
                "/phase187/reentrant-trigger",
                "phase187-reentrant-trigger-source");

            IteratingField.SetValue(fixture.Hub, true);
            FoxgloveLogHub.RegisterSource(deferred);
            var publishedSynchronously =
                FoxgloveLogHub.Trigger(deferred, 0);

            Assert.Null(Record.Exception(
                () => enumerator.MoveNext()));
            Assert.False(publishedSynchronously);
            Assert.False(sources.Contains(deferred));
            Assert.Equal(0, deferred.WebSocketPublishes);

            IteratingField.SetValue(fixture.Hub, false);
            ApplyDeferredMethod.Invoke(fixture.Hub, null);

            Assert.True(sources.Contains(deferred));
            Assert.Equal(1, deferred.WebSocketPublishes);
        }

        private sealed class Fixture : IDisposable
        {
            private readonly FoxgloveLogHub _hub;

            internal Fixture(
                IReadOnlyList<TerunTransportId> activeProviderIds,
                IReadOnlyList<TerunTransportId> nextSessionProviderIds,
                bool addSink = false,
                bool hasFrozenTransportSession = true,
                TerunPolicy policy = TerunPolicy.Trigger,
                TerunEncoding frozenEncoding = TerunEncoding.MessagePack,
                string sourceEncoding = "msgpack")
            {
                if (InstanceField == null
                    || ManagerField == null
                    || AddSourceMethod == null
                    || TryPublishMethod == null)
                {
                    throw new InvalidOperationException(
                        "FoxgloveLogHub private test surface changed.");
                }

                Source = new RecordingSource(
                    addSink
                        ? TerunTopicVisibility.Exported
                        : TerunTopicVisibility.LocalOnly,
                    policy: policy,
                    sourceEncoding: sourceEncoding);
                var manager = new FoxgloveManager
                {
                    ActiveTerunPublishEncoding = frozenEncoding,
                    ActiveTerunPublishSessionPolicy =
                        new TerunPublishSessionPolicy(
                            sessionGeneration: 7,
                            sessionActive: true,
                            publishTransportIds:
                                activeProviderIds,
                            webSocketEncoding: frozenEncoding,
                            defaultPublishRateHz: 10f,
                            defaultDeliveryPolicy:
                                TerunDeliveryPolicy
                                    .ProviderDefault),
                    ConfiguredTerunPublishTransportIds =
                        nextSessionProviderIds
                };
                manager.ActiveTerunTransportSession =
                    hasFrozenTransportSession
                        ? new TerunTransportSessionSnapshot(
                            generation: 7,
                            publishTransports:
                                Array.Empty<ITerunTransportSession>(),
                            subscribeTransport: null,
                            allSessions:
                                Array.Empty<ITerunTransportSession>())
                        : null;

                _hub = new FoxgloveLogHub();
                ManagerField.SetValue(_hub, manager);
                InstanceField.SetValue(null, _hub);
                if (addSink)
                {
                    Sink = new RecordingSink();
                    _hub.TopicSinkRouter.AddSink(Sink);
                }

                Assert.True(
                    (bool)AddSourceMethod.Invoke(
                        _hub,
                        new object[] { Source }));
            }

            internal RecordingSource Source { get; }
            internal RecordingSink Sink { get; }
            internal FoxgloveLogHub Hub => _hub;

            internal bool Publish(bool explicitTrigger = true)
                => (bool)TryPublishMethod.Invoke(
                    _hub,
                    new object[]
                    {
                        Source,
                        0,
                        explicitTrigger
                    });

            public void Dispose()
            {
                if (Sink != null)
                    _hub.TopicSinkRouter.RemoveSink(Sink);
                var destroy = typeof(FoxgloveLogHub).GetMethod(
                    "OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(destroy);
                destroy.Invoke(_hub, null);
            }
        }

        private sealed class RecordingSource :
            IFoxgloveLogSource,
            IFoxgloveTopicContractSource,
            IFoxgloveTopicSinkSource,
            IFoxglovePublishCaptureSource,
            IFoxglovePublishRecordingSource,
            IFoxglovePublishRecordingPolicySource,
            ITerunWebSocketCaptureSource
        {
            private readonly TerunTopicContract _contract;
            private readonly TerunPolicy _policy;
            private int _recordedRevision = -1;

            internal RecordingSource(
                TerunTopicVisibility visibility,
                string topic = "/phase186/frozen-provider",
                string origin = "phase186-frozen-provider-source",
                TerunPolicy policy = TerunPolicy.Trigger,
                string sourceEncoding = "msgpack")
            {
                Origin = origin;
                _policy = policy;
                _contract = new TerunTopicContract(
                    topic,
                    string.Empty,
                    sourceEncoding,
                    "phase186.frozen-provider",
                    origin,
                    visibility,
                    TerunTopicWriterPolicy.SingleWriter);
            }

            public int WebSocketPublishes { get; private set; }
            public int RecordingReadinessChecks { get; private set; }
            public int RecordingPublishes { get; private set; }
            public int RecordingPolicyMarks { get; private set; }
            public int CaptureEnds { get; private set; }
            public int WebSocketEncodingSets { get; private set; }
            private (int Topic, TerunEncoding Encoding) _requestedEncoding;
            internal (int Topic, TerunEncoding Encoding) EncodingAtCapture { get; private set; }
            public int Revision { get; set; }

            public int FoxgloveLog_TopicCount => 1;

            public string Origin { get; }

            public string FoxgloveLog_Origin => Origin;

            public FoxgloveLogTopicInfo FoxgloveLog_GetTopic(
                int index)
                => index == 0
                    ? new FoxgloveLogTopicInfo(
                        _contract.Topic,
                        0f,
                        _policy,
                        0f,
                        TerunFlow.Publish,
                        publishTransportIds: null,
                        subscribeTransportId: null,
                        declaredEncoding:
                            (TerunEncoding)0,
                        hasExplicitEncoding: false,
                        deliveryPolicy:
                            TerunDeliveryPolicy
                                .ProviderDefault,
                        hasExplicitDeliveryPolicy:
                            false,
                        hasExplicitHz: false)
                    : throw new ArgumentOutOfRangeException(
                        nameof(index));

            public TerunTopicContract FoxgloveLog_GetContract(
                int index)
                => index == 0
                    ? _contract
                    : throw new ArgumentOutOfRangeException(
                        nameof(index));

            public void FoxgloveLog_Publish(
                int topicIndex,
                FoxgloveManager manager,
                ulong nowNs)
                => WebSocketPublishes++;

            public bool FoxgloveLog_BeginCapture(
                int topicIndex)
            {
                EncodingAtCapture = _requestedEncoding;
                return true;
            }

            public void FoxgloveLog_EndCapture(
                int topicIndex)
                => CaptureEnds++;

            public bool FoxgloveLog_IsRecordingReady(
                int topicIndex,
                FoxgloveManager manager,
                out string reason)
            {
                RecordingReadinessChecks++;
                reason = string.Empty;
                return true;
            }

            public bool FoxgloveLog_RecordCaptured(
                int topicIndex,
                FoxgloveManager manager,
                ulong nowNs,
                out string reason)
            {
                RecordingPublishes++;
                reason = string.Empty;
                return true;
            }

            public bool FoxgloveLog_ShouldRecord(int topicIndex)
                => _policy != TerunPolicy.Change || Revision != _recordedRevision;

            public void FoxgloveLog_MarkRecorded(int topicIndex)
            {
                _recordedRevision = Revision;
                RecordingPolicyMarks++;
            }

            public void FoxgloveLog_SetWebSocketEncoding(
                int topicIndex,
                TerunEncoding encoding)
            {
                _requestedEncoding = (topicIndex, encoding);
                WebSocketEncodingSets++;
            }

            public void FoxgloveLog_PublishToSinks(
                int topicIndex,
                TerunTopicSinkRouter router,
                ulong nowNs)
                => router.PublishCompatible(
                    _contract,
                    TerunEncoding.MessagePack,
                    nowNs,
                    new byte[] { 0x7b, 0x7d },
                    FoxgloveLog_Origin);
        }

        private sealed class RecordingSink : ITerunTopicSink
        {
            public string Name => "phase186-recording-sink";

            public TerunTopicSinkCapabilities Capabilities =>
                TerunTopicSinkCapabilities.Test;

            public List<TerunTopicContract> Registered { get; } =
                new List<TerunTopicContract>();

            public List<TerunTopicContract> Published { get; } =
                new List<TerunTopicContract>();

            public void Register(TerunTopicContract contract)
                => Registered.Add(contract);

            public void Publish(
                TerunTopicContract contract,
                ulong timestampNs,
                byte[] payload,
                string origin)
                => Published.Add(contract);

            public void Flush()
            {
            }

            public void Dispose()
            {
            }
        }
    }
}
#endif
