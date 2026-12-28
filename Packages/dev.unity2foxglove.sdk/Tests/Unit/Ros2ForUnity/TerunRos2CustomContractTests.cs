// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2ForUnity
// Purpose: Locks immutable Phase181 custom native transport contract semantics.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.IO;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2ForUnity.Native;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    [Trait("Phase", "181-D")]
    [Trait("Domain", "CustomNativeTransport")]
    public sealed class TerunRos2CustomContractTests
    {
        private const string Digest = "f55758298bc45bd60d9ebb1cd92fac86d647c1574e04e16ddf72d3d7fb2531be";

        [Fact]
        public void LegacyCameraTimestampClampsFirstUnrepresentableSecond()
        {
            var unixNs = ((ulong)int.MaxValue + 1UL) * 1_000_000_000UL;
            var time = Ros2ForUnityRosTime.SplitUnixNanoseconds(unixNs);

            Assert.Equal(int.MaxValue, time.Seconds);
            Assert.Equal(999_999_999U, time.Nanoseconds);
            var builder = File.ReadAllText(Path.Combine(
                FindRepositoryRoot(),
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityCameraMessageBuilder.cs"));
            Assert.Contains("Ros2ForUnityRosTime.ToBuiltinTime", builder, StringComparison.Ordinal);
        }

        [Fact]
        public void ClampedRosTimestampsNeverMoveBackwards()
        {
            var lastRepresentable = Ros2ForUnityRosTime.SplitUnixNanoseconds(
                (ulong)int.MaxValue * 1_000_000_000UL + 900_000_000UL);
            var laterClamped = Ros2ForUnityRosTime.SplitUnixNanoseconds(
                ((ulong)int.MaxValue + 1UL) * 1_000_000_000UL + 100_000_000UL);

            Assert.Equal(int.MaxValue, lastRepresentable.Seconds);
            Assert.Equal(900_000_000U, lastRepresentable.Nanoseconds);
            Assert.Equal(int.MaxValue, laterClamped.Seconds);
            Assert.True(
                laterClamped.Nanoseconds >= lastRepresentable.Nanoseconds,
                "A later clamped timestamp must not precede the last representable timestamp.");
        }

        [Fact]
        public void TransformBridgeClampsNanosecondsWithAnUnrepresentableSecond()
        {
            Assert.Equal(
                999_999_999U,
                Ros2ForUnityRosTime.ClampNanoseconds((ulong)int.MaxValue + 1UL, 100_000_000U));
            Assert.Equal(
                100_000_000U,
                Ros2ForUnityRosTime.ClampNanoseconds((ulong)int.MaxValue, 100_000_000U));
        }

        [Fact]
        public void CustomPublisherContractCarriesTheLockedIdentityAndDirectionalMode()
        {
            var contract = new TerunRos2CustomPublisherContract(
                "phase181.contract",
                "/phase181/state",
                "Phase181.Source",
                "State",
                "terun_interfaces_v1/msg/SampleCustomStateE57FAE86F8FE",
                "terun_interfaces_v1/msg/SampleCustomStateE57FAE86F8FEEnvelope",
                "dev.terun.ros2.interfaces",
                "terun_interfaces_v1",
                1,
                Digest,
                "dev.unity2foxglove.ros2forunity.runtime.jazzy.win64",
                TerunFlow.PublishAndSubscribe,
                TerunQosProfile.Default,
                hasExplicitQosProfile: true,
                qosReliability: default,
                hasExplicitQosReliability: false,
                qosDurability: default,
                hasExplicitQosDurability: false,
                qosHistory: default,
                hasExplicitQosHistory: false,
                qosDepth: 0,
                hasExplicitQosDepth: false,
                declaredSource: 0,
                hasExplicitSource: false,
                declaredTargets: 0,
                hasExplicitTargets: false);

            Assert.True(contract.HasCompleteMetadata);
            Assert.True(contract.SupportsNativeOutput);
            Assert.True(contract.IsPublishAndSubscribe);
            Assert.Equal("/phase181/state", contract.Topic);
            Assert.Equal("dev.unity2foxglove.ros2forunity.runtime.jazzy.win64", contract.BaseRuntimePackageId);
            Assert.Equal((TerunRos2RouteEndpoint)0, contract.DeclaredSource);
            Assert.False(contract.HasExplicitSource);
            Assert.Equal((TerunRos2RouteEndpoint)0, contract.DeclaredTargets);
            Assert.False(contract.HasExplicitTargets);
            Assert.True(contract.HasExplicitQos);
            var qos = contract.ResolveQos(TerunResolvedQos.SensorData);
            Assert.True(qos.Success);
            Assert.Equal(TerunResolvedQos.Default, qos.Qos);
        }

        [Fact]
        public void PublisherRuntimeConstraintFailsClosedForAllFoxgloveInheritedTopology()
        {
            var contract = CreateContract(
                mode: TerunFlow.Publish,
                qosProfile: TerunQosProfile.SensorData,
                hasExplicitQosProfile: true);

            var shouldRegister = TerunRos2CustomPublisherHub.ShouldRegisterNativePublisher(
                contract,
                defaultSource: TerunRos2RouteEndpoint.WebSocket,
                defaultTargets: TerunRos2RouteEndpoint.WebSocket,
                out var resolution);

            Assert.False(shouldRegister);
            Assert.False(resolution.Success);
            Assert.Equal(TerunRos2RouteDiagnosticCode.QosRequiresR2fu, resolution.DiagnosticCode);
            Assert.Equal(
                "R2FU QoS requires an R2FU direction.",
                resolution.DiagnosticMessage);
        }

        [Fact]
        public void PublisherRuntimeConstraintRegistersOnlyWhenResolvedPublishTargetsIncludeNative()
        {
            var inherited = CreateContract(
                mode: TerunFlow.Publish,
                qosProfile: TerunQosProfile.SensorData,
                hasExplicitQosProfile: true);
            var bridgeOnly = CreateContract(
                mode: TerunFlow.Publish,
                qosProfile: TerunQosProfile.SensorData,
                hasExplicitQosProfile: true,
                declaredTargets: TerunRos2RouteEndpoint.WebSocket,
                hasExplicitTargets: true);

            Assert.True(TerunRos2CustomPublisherHub.ShouldRegisterNativePublisher(
                inherited,
                defaultSource: TerunRos2RouteEndpoint.WebSocket,
                defaultTargets: TerunRos2RouteEndpoint.R2fu,
                out var nativeResolution));
            Assert.True(nativeResolution.Success);
            Assert.False(TerunRos2CustomPublisherHub.ShouldRegisterNativePublisher(
                bridgeOnly,
                defaultSource: TerunRos2RouteEndpoint.WebSocket,
                defaultTargets: TerunRos2RouteEndpoint.R2fu,
                out var bridgeResolution));
            Assert.False(bridgeResolution.Success);
            Assert.Equal(
                TerunRos2RouteDiagnosticCode.QosRequiresR2fu,
                bridgeResolution.DiagnosticCode);
        }

        [Fact]
        public void CustomPublisherAdmissionRequiresTheExactAcceptedSourceOrigin()
        {
            var bus = new TerunTopicBus();
            var contract = TopicContract(
                "/phase184/custom-owner",
                TerunTopicWriterPolicy.SingleWriter);
            var accepted = new ContractSource("source-a", contract);
            var rejected = new ContractSource("source-b", contract);
            Assert.True(bus.Register(contract, "source-a").Accepted);
            Assert.False(bus.Register(contract, "source-b").Accepted);

            Assert.True(TerunRos2CustomPublisherHub.TryGetAcceptedSourceOrigin(
                accepted,
                bus,
                contract.Topic,
                out var acceptedOrigin));
            Assert.Equal("source-a", acceptedOrigin);
            Assert.False(TerunRos2CustomPublisherHub.TryGetAcceptedSourceOrigin(
                rejected,
                bus,
                contract.Topic,
                out _));
        }

        [Fact]
        public void MatchingMultiWritersEachOwnTheirCustomPublisherOrigin()
        {
            var bus = new TerunTopicBus();
            var contract = TopicContract(
                "/phase184/custom-multi",
                TerunTopicWriterPolicy.MultiWriter);
            var first = new ContractSource("source-a", contract);
            var second = new ContractSource("source-b", contract);
            Assert.True(bus.Register(contract, "source-a").Accepted);
            Assert.True(bus.Register(contract, "source-b").Accepted);

            Assert.True(TerunRos2CustomPublisherHub.TryGetAcceptedSourceOrigin(
                first,
                bus,
                contract.Topic,
                out var firstOrigin));
            Assert.True(TerunRos2CustomPublisherHub.TryGetAcceptedSourceOrigin(
                second,
                bus,
                contract.Topic,
                out var secondOrigin));
            Assert.Equal("source-a", firstOrigin);
            Assert.Equal("source-b", secondOrigin);
        }

        [Fact]
        public void FixedOutboundBudgetDoesNotExposeTheInboundCopyBudget()
        {
            var context = TerunRos2CustomOutboundMappingPolicy.CreateContext();

            Assert.Equal(4L * 1024L * 1024L, TerunRos2CustomOutboundMappingPolicy.MaximumBytes);
            context.RequireBytes(TerunRos2CustomOutboundMappingPolicy.MaximumBytes);
            Assert.Equal(0, context.RemainingBytes);
            Assert.Throws<TerunRos2CustomOutboundBudgetExceededException>(() => context.RequireBytes(1));
        }

        [Fact]
        public void UnixNanosecondTimestampRejectsOnlyTheFirstUnrepresentableSecond()
        {
            const ulong billion = 1_000_000_000UL;
            var latest = ((ulong)int.MaxValue * billion) + (billion - 1UL);

            Assert.True(TerunRos2CustomEnvelopeTimestamp.TryFromUnixNanoseconds(0, out var epoch));
            Assert.Equal(0, epoch.Seconds);
            Assert.Equal(0u, epoch.Nanoseconds);
            Assert.True(TerunRos2CustomEnvelopeTimestamp.TryFromUnixNanoseconds(1UL, out var oneNanosecond));
            Assert.Equal(0, oneNanosecond.Seconds);
            Assert.Equal(1u, oneNanosecond.Nanoseconds);
            Assert.True(TerunRos2CustomEnvelopeTimestamp.TryFromUnixNanoseconds(billion, out var exactSecond));
            Assert.Equal(1, exactSecond.Seconds);
            Assert.Equal(0u, exactSecond.Nanoseconds);
            Assert.True(TerunRos2CustomEnvelopeTimestamp.TryFromUnixNanoseconds(latest, out var last));
            Assert.Equal(int.MaxValue, last.Seconds);
            Assert.Equal(999_999_999u, last.Nanoseconds);
            Assert.False(TerunRos2CustomEnvelopeTimestamp.TryFromUnixNanoseconds(latest + 1UL, out _));
        }

        [Fact]
        public void SequenceSourceDoesNotWrapAnOriginSequencePair()
        {
            var sequence = new TerunRos2CustomSequenceSource(ulong.MaxValue - 1UL);

            Assert.True(sequence.TryAllocate(out var penultimate));
            Assert.True(sequence.TryAllocate(out var terminal));
            Assert.False(sequence.TryAllocate(out _));
            Assert.Equal(ulong.MaxValue - 1UL, penultimate);
            Assert.Equal(ulong.MaxValue, terminal);
        }

        private static TerunRos2CustomPublisherContract CreateContract(
            TerunFlow mode,
            TerunQosProfile qosProfile,
            bool hasExplicitQosProfile,
            TerunRos2RouteEndpoint declaredTargets = 0,
            bool hasExplicitTargets = false)
            => new(
                "phase184.runtime-constraint",
                "/phase184/runtime-constraint",
                "Phase184.Source",
                "State",
                "terun_interfaces_v1/msg/Phase184State",
                "terun_interfaces_v1/msg/Phase184StateEnvelope",
                "dev.terun.ros2.interfaces",
                "terun_interfaces_v1",
                1,
                Digest,
                "dev.unity2foxglove.ros2forunity.runtime.jazzy.win64",
                mode,
                qosProfile,
                hasExplicitQosProfile,
                qosReliability: default,
                hasExplicitQosReliability: false,
                qosDurability: default,
                hasExplicitQosDurability: false,
                qosHistory: default,
                hasExplicitQosHistory: false,
                qosDepth: 0,
                hasExplicitQosDepth: false,
                declaredSource: 0,
                hasExplicitSource: false,
                declaredTargets,
                hasExplicitTargets);

        [Fact]
        public void PublisherOriginRegistryDropsOnlyTheCurrentLocalOrigin()
        {
            TerunRos2CustomOriginRegistry.ResetForTests();
            const string endpoint = "17|custom-contract";

            var first = TerunRos2CustomOriginRegistry.BeginPublisher(endpoint);
            Assert.True(TerunRos2CustomOriginRegistry.IsCurrentOrigin(endpoint, first));

            TerunRos2CustomOriginRegistry.EndPublisher(endpoint, first);
            Assert.False(TerunRos2CustomOriginRegistry.IsCurrentOrigin(endpoint, first));

            var second = TerunRos2CustomOriginRegistry.BeginPublisher(endpoint);
            Assert.NotEqual(first, second);
            Assert.False(TerunRos2CustomOriginRegistry.IsCurrentOrigin(endpoint, first));
            Assert.True(TerunRos2CustomOriginRegistry.IsCurrentOrigin(endpoint, second));
        }

        [Fact]
        public void SelfOriginDetectionUsesGeneratedSourceOriginWithoutNativePublisherRegistration()
        {
            TerunRos2CustomOriginRegistry.ResetForTests();
            const string endpoint = "18|bridge-only-contract";
            const string generatedSourceOrigin = "unity2foxglove-instance-18";

            Assert.True(TerunRos2SubscriptionHub.IsSelfOrigin(
                endpoint,
                generatedSourceOrigin,
                generatedSourceOrigin));
            Assert.False(TerunRos2SubscriptionHub.IsSelfOrigin(
                endpoint,
                "remote-peer",
                generatedSourceOrigin));
        }

        private static string FindRepositoryRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null)
            {
                if (File.Exists(Path.Combine(
                        directory.FullName,
                        "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityCameraMessageBuilder.cs")))
                    return directory.FullName;
                directory = directory.Parent;
            }
            throw new DirectoryNotFoundException("Repository root was not found.");
        }

        private static TerunTopicContract TopicContract(
            string topic,
            TerunTopicWriterPolicy writerPolicy)
            => new(
                topic,
                "phase184.CustomState",
                "json",
                "phase184.CustomState",
                "phase184-custom-state",
                TerunTopicVisibility.Exported,
                writerPolicy);

        private sealed class ContractSource :
            IFoxgloveLogSource,
            IFoxgloveTopicContractSource
        {
            private readonly TerunTopicContract _contract;

            public ContractSource(string origin, TerunTopicContract contract)
            {
                FoxgloveLog_Origin = origin;
                _contract = contract;
            }

            public int FoxgloveLog_TopicCount => 1;
            public string FoxgloveLog_Origin { get; }

            public FoxgloveLogTopicInfo FoxgloveLog_GetTopic(int index)
                => new(
                    _contract.Topic,
                    10f,
                    TerunPolicy.Trigger,
                    0f,
                    TerunFlow.Publish,
                    new[]
                    {
                        TerunRos2TransportProvider.IdValue
                    },
                    subscribeTransportId: null,
                    declaredEncoding: 0,
                    hasExplicitEncoding: false,
                    deliveryPolicy:
                        TerunDeliveryPolicy.ProviderDefault,
                    hasExplicitDeliveryPolicy: false);

            public TerunTopicContract FoxgloveLog_GetContract(int index)
                => _contract;

            public void FoxgloveLog_Publish(
                int topicIndex,
                FoxgloveManager manager,
                ulong nowNs)
            {
            }
        }
    }
}
#endif
