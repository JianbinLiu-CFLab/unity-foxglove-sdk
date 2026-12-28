// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2ForUnity
// Purpose: Locks main-thread typed-bus custom publisher ownership and sequencing.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Linq;
using System.Collections.Generic;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2ForUnity.Native;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{


public sealed partial class TerunRos2CustomPublisherBindingTests
    {
        [Fact]
        public void GeneratedProviderSeamPublishesTheCapturedDtoThroughItsTypedBinding()
        {
            var backend = new FakePublisherBackend();
            var binding = CreateBinding(new TerunTopicBus(), backend, initialSequence: 3UL);
            Assert.True(binding.TryStart().Succeeded);
            var bindings = Hosted(17, binding);
            var source = new GeneratedSource(new TestDto { Value = 42 });
            var request = new TerunGeneratedTransportPublishRequest(
                source,
                topicIndex: 0,
                "/phase181/custom",
                logTimeNs: 123UL);

            var result = TerunRos2CustomPublisherHub.PublishGenerated(
                bindings,
                17,
                in request);

            Assert.Equal(TerunTransportRouteResultState.Accepted, result.State);
            var published = Assert.Single(backend.Published);
            Assert.Equal("local-origin", published.Origin);
            Assert.Equal(3UL, published.Sequence);
            Assert.Equal(123UL, published.TimestampNs);
            Assert.Equal(42, published.Value);
            Assert.Equal(1, published.DisposeCount);
            Assert.Equal(1, binding.PublishedCount);

            source.State = new TestDto { Value = 43 };
            var next = new TerunGeneratedTransportPublishRequest(
                source,
                topicIndex: 0,
                "/phase181/custom",
                logTimeNs: 124UL);
            Assert.Equal(
                TerunTransportRouteResultState.Accepted,
                TerunRos2CustomPublisherHub.PublishGenerated(bindings, 17, in next).State);

            Assert.Equal(2, backend.Published.Count);
            Assert.Equal(4UL, backend.Published[1].Sequence);
            Assert.Equal(43, backend.Published[1].Value);
            Assert.Equal(2, binding.PublishedCount);
            binding.Stop();
        }

        [Fact]
        public void GeneratedProviderSeamOwnsOnlyStartedBindingsForTheSameSourceAndTopic()
        {
            var backend = new FakePublisherBackend();
            var binding = CreateBinding(new TerunTopicBus(), backend, initialSequence: 0UL);
            Assert.True(binding.TryStart().Succeeded);
            var bindings = Hosted(17, binding);
            var request = new TerunGeneratedTransportPublishRequest(
                new GeneratedSource(new TestDto { Value = 1 }),
                topicIndex: 0,
                "/phase181/custom",
                logTimeNs: 1UL);

            Assert.NotNull(TerunRos2CustomPublisherHub.FindGeneratedBinding(bindings, 17, "/phase181/custom"));
            Assert.Null(TerunRos2CustomPublisherHub.FindGeneratedBinding(bindings, 18, "/phase181/custom"));
            Assert.Null(TerunRos2CustomPublisherHub.FindGeneratedBinding(bindings, 17, "/phase181/other"));
            Assert.Equal(
                TerunTransportRouteResultState.Unavailable,
                TerunRos2CustomPublisherHub.PublishGenerated(bindings, 18, in request).State);

            binding.Stop();

            Assert.Null(TerunRos2CustomPublisherHub.FindGeneratedBinding(bindings, 17, "/phase181/custom"));
            Assert.Equal(
                TerunTransportRouteResultState.Unavailable,
                TerunRos2CustomPublisherHub.PublishGenerated(bindings, 17, in request).State);
            Assert.Empty(backend.Published);
        }

        [Fact]
        public void GeneratedProviderSeamReportsMismatchedMembersAndFailedPublishes()
        {
            var backend = new FakePublisherBackend { PublishSucceeds = false };
            var binding = CreateBinding(new TerunTopicBus(), backend, initialSequence: 0UL);
            Assert.True(binding.TryStart().Succeeded);
            var bindings = Hosted(17, binding);
            var failed = new TerunGeneratedTransportPublishRequest(
                new GeneratedSource(new TestDto { Value = 5 }),
                topicIndex: 0,
                "/phase181/custom",
                logTimeNs: 1UL);
            var mismatched = new TerunGeneratedTransportPublishRequest(
                new GeneratedSource(
                    new TerunGeneratedMemberAccess<string>(
                        "mismatched",
                        "/phase181/custom",
                        "Phase181.State",
                        TerunFlow.Publish,
                        new[] { "unity2foxglove.r2fu" },
                        null,
                        default,
                        TerunDeliveryPolicy.ProviderDefault,
                        () => "not a DTO")),
                topicIndex: 0,
                "/phase181/custom",
                logTimeNs: 2UL);
            var unreadable = new TerunGeneratedTransportPublishRequest(
                new GeneratedSource(),
                topicIndex: 0,
                "/phase181/custom",
                logTimeNs: 3UL);

            Assert.Equal(
                TerunTransportRouteResultState.Failed,
                TerunRos2CustomPublisherHub.PublishGenerated(bindings, 17, in failed).State);
            Assert.Equal(1, binding.PublishFailureCount);
            Assert.Equal(
                TerunTransportRouteResultState.Rejected,
                TerunRos2CustomPublisherHub.PublishGenerated(bindings, 17, in mismatched).State);
            Assert.Equal(
                TerunTransportRouteResultState.Rejected,
                TerunRos2CustomPublisherHub.PublishGenerated(bindings, 17, in unreadable).State);
            Assert.Equal(0, binding.PublishedCount);
            binding.Stop();
        }

        private static List<ITerunRos2CustomPublisherHostedBinding> Hosted(
            int sourceInstanceId,
            TerunRos2CustomPublisherBinding<TestDto, TestEnvelope> binding)
            => new List<ITerunRos2CustomPublisherHostedBinding>
            {
                new TerunRos2CustomPublisherHub.HostedBinding<TestDto, TestEnvelope>(
                    sourceInstanceId + "|publisher-contract",
                    sourceInstanceId,
                    binding)
            };

        private sealed class GeneratedSource : ITerunGeneratedTransportSource
        {
            private readonly ITerunGeneratedMemberAccess[] _members;

            internal GeneratedSource()
            {
                _members = Array.Empty<ITerunGeneratedMemberAccess>();
            }

            internal GeneratedSource(TestDto state)
            {
                State = state;
                _members = new ITerunGeneratedMemberAccess[]
                {
                    new TerunGeneratedMemberAccess<TestDto>(
                        "Phase181.Source\nfield\nState\n/phase181/custom\n1\nstate",
                        "/phase181/custom",
                        "Phase181.State",
                        TerunFlow.Publish,
                        new[] { "unity2foxglove.r2fu" },
                        null,
                        default,
                        TerunDeliveryPolicy.ProviderDefault,
                        () => State)
                };
            }

            internal GeneratedSource(ITerunGeneratedMemberAccess member)
            {
                _members = new[] { member };
            }

            internal TestDto State { get; set; }

            public int TerunTransport_MemberCount => _members.Length;

            public ITerunGeneratedMemberAccess TerunTransport_GetMember(int index)
                => _members[index];

            public ulong TerunTransport_GetCaptureSequence(int topicIndex) => 0UL;
        }

        private static TerunRos2CustomPublisherBinding<TestDto, TestEnvelope> CreateBinding(
            TerunTopicBus bus,
            FakePublisherBackend backend,
            ulong initialSequence,
            Func<TestDto, string, ulong, ulong, TerunRos2CustomOutboundMappingContext, TestEnvelope> map = null,
            Func<TerunRos2CustomTypesupportReadiness> readiness = null,
            Action<TestEnvelope> dispose = null,
            Action onStopped = null)
        {
            return new TerunRos2CustomPublisherBinding<TestDto, TestEnvelope>(
                Contract(),
                bus,
                backend,
                TerunResolvedQos.Default,
                map ?? ((dto, origin, sequence, timestamp, budget) => new TestEnvelope
                {
                    Origin = origin,
                    Sequence = sequence,
                    TimestampNs = timestamp,
                    Value = dto.Value
                }),
                dispose ?? (value => value.Dispose()),
                "local-origin",
                new TerunRos2CustomSequenceSource(initialSequence),
                readiness ?? (() => TerunRos2CustomTypesupportReadiness.From(
                    TerunRos2CustomTypesupportReadinessCode.Ready)),
                onStopped);
        }

        private static TerunRos2CustomPublisherContract Contract()
            => new TerunRos2CustomPublisherContract(
                "publisher-contract",
                "/phase181/custom",
                "Phase181.Source",
                "State",
                "terun_interfaces_v1/msg/SampleCustomStateE57FAE86F8FE",
                "terun_interfaces_v1/msg/SampleCustomStateE57FAE86F8FEEnvelope",
                "dev.terun.ros2.interfaces",
                "terun_interfaces_v1",
                1,
                "f55758298bc45bd60d9ebb1cd92fac86d647c1574e04e16ddf72d3d7fb2531be",
                "dev.unity2foxglove.ros2forunity.runtime.jazzy.win64",
                TerunFlow.Publish,
                TerunQosProfile.Default,
                hasExplicitQosProfile: true,
                qosReliability: default,
                hasExplicitQosReliability: false,
                qosDurability: default,
                hasExplicitQosDurability: false,
                qosHistory: default,
                hasExplicitQosHistory: false,
                qosDepth: 0,
                hasExplicitQosDepth: false);

        private static TerunTopicContract TopicContract()
            => new TerunTopicContract(
                "/phase181/custom",
                "phase181.State",
                "json",
                "Phase181.State",
                "phase181-state",
                TerunTopicVisibility.Exported,
                TerunTopicWriterPolicy.SingleWriter);

        private sealed class TestDto
        {
            public int Value { get; set; }
        }

        private sealed class TestEnvelope : ROS2.Message, IDisposable
        {
            public string Origin { get; set; }
            public ulong Sequence { get; set; }
            public ulong TimestampNs { get; set; }
            public int Value { get; set; }
            public int DisposeCount { get; private set; }
            public bool IsDisposed => DisposeCount != 0;
            public void Dispose() => DisposeCount++;
        }

        private sealed class FakePublisherBackend : ITerunRos2NativePublisherBackend
        {
            private readonly Token _token = new Token();

            public List<TestEnvelope> Published { get; } = new List<TestEnvelope>();
            public List<string> StopOrder { get; } = new List<string>();
            public bool PublishSucceeds { get; set; } = true;
            public Exception PublishFailure { get; set; }
            public Exception RemoveFailure { get; set; }
            public Exception ReleaseFailure { get; set; }
            public Exception TokenUsabilityFailure
            {
                get => _token.UsabilityFailure;
                set => _token.UsabilityFailure = value;
            }
            public int RegisterCount { get; private set; }
            public int ReleaseCount { get; private set; }
            public TerunResolvedQos RegisteredQos { get; private set; }

            public TerunRos2NativePublisherRegistration Register<T>(
                TerunRos2CustomPublisherContract contract,
                TerunResolvedQos qos)
                where T : ROS2.Message, new()
            {
                RegisterCount++;
                RegisteredQos = qos;
                return TerunRos2NativePublisherRegistration.Success(_token);
            }

            public bool TryPublish<T>(ITerunRos2NativePublisherToken token, T message)
                where T : ROS2.Message, new()
            {
                if (token != _token || message is not TestEnvelope envelope)
                    return false;
                if (PublishFailure != null)
                    throw PublishFailure;
                Published.Add(envelope);
                return PublishSucceeds;
            }

            public void RemovePublisher(ITerunRos2NativePublisherToken token)
            {
                Assert.Same(_token, token);
                StopOrder.Add("remove");
                if (RemoveFailure != null)
                    throw RemoveFailure;
            }

            public bool ReleaseNodeOwnership()
            {
                ReleaseCount++;
                StopOrder.Add("release");
                if (ReleaseFailure != null)
                    throw ReleaseFailure;
                return true;
            }

            private sealed class Token : ITerunRos2NativePublisherToken
            {
                public Exception UsabilityFailure { get; set; }

                public bool IsUsable
                {
                    get
                    {
                        if (UsabilityFailure != null)
                            throw UsabilityFailure;
                        return true;
                    }
                }
            }
        }
    }
}
#endif
