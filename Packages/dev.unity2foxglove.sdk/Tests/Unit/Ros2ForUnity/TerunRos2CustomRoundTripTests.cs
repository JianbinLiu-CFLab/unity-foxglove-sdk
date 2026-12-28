// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2ForUnity
// Purpose: Locks custom-envelope main-thread reconstruction and origin filtering.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2ForUnity.Native;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    [Trait("Phase", "181-D")]
    [Trait("Domain", "CustomNativeTransport")]
    public sealed class TerunRos2CustomRoundTripTests
    {
        private const string Digest = "ee19613c3b34365c29ff6c7ac712768d999bd77c8d266033edf1cfac09a88e52";

        [Fact]
        public void SameOriginIsDeepCopiedThenDroppedBeforeDtoConstructionAndDisposedExactlyOnce()
        {
            TerunRos2CustomOriginRegistry.ResetForTests();
            const string identity = "17|custom-contract";
            var localOrigin = TerunRos2CustomOriginRegistry.BeginPublisher(identity);
            var backend = new FakeBackend();
            var dtoConstructionCount = 0;
            var owned = default(TestEnvelope);
            var binding = CreateBinding(
                backend,
                identity,
                envelope =>
                {
                    dtoConstructionCount++;
                    return new TestDto { Value = envelope.Value };
                },
                _ => { },
                value => owned = value);

            Assert.True(binding.TryRegister().Succeeded);
            var borrowed = new TestEnvelope { Origin = localOrigin, Value = 42 };
            backend.Invoke(borrowed);

            Assert.False(binding.TryApplyLatest(1));
            Assert.Equal(1, backend.CopyCount);
            Assert.Equal(0, dtoConstructionCount);
            Assert.Equal(1, binding.SameOriginDropCount);
            Assert.NotNull(owned);
            Assert.Equal(1, owned.DisposeCount);

            binding.Stop();
            Assert.Equal(1, backend.RemoveCount);
            Assert.Equal(1, backend.ReleaseCount);
            TerunRos2CustomOriginRegistry.EndPublisher(identity, localOrigin);
        }

        [Theory]
        [InlineData("remote-origin")]
        [InlineData("")]
        public void RemoteOrEmptyOriginConstructsDtoOnTheMainThreadAndKeepsNoRosHandle(string origin)
        {
            TerunRos2CustomOriginRegistry.ResetForTests();
            const string identity = "18|custom-contract";
            var localOrigin = TerunRos2CustomOriginRegistry.BeginPublisher(identity);
            var backend = new FakeBackend();
            TestDto applied = null;
            TestEnvelope owned = null;
            var binding = CreateBinding(
                backend,
                identity,
                envelope => new TestDto { Value = envelope.Value },
                value => applied = value,
                value => owned = value);

            Assert.True(binding.TryRegister().Succeeded);
            backend.Invoke(new TestEnvelope { Origin = origin, Value = 73 });

            Assert.True(binding.TryApplyLatest(1));
            Assert.NotNull(applied);
            Assert.Equal(73, applied.Value);
            Assert.Equal(0, binding.SameOriginDropCount);
            Assert.NotNull(owned);
            Assert.Equal(0, owned.DisposeCount);

            binding.Stop();
            Assert.Equal(1, owned.DisposeCount);
            Assert.Equal(1, backend.RemoveCount);
            Assert.Equal(1, backend.ReleaseCount);
            TerunRos2CustomOriginRegistry.EndPublisher(identity, localOrigin);
        }

        private static TerunRos2SubscriptionBinding<TestEnvelope> CreateBinding(
            FakeBackend backend,
            string identity,
            Func<TestEnvelope, TestDto> mapToDto,
            Action<TestDto> onAppliedDto,
            Action<TestEnvelope> onOwned = null)
        {
            var contract = new TerunRos2GeneratedContract(
                "custom-contract",
                "/phase181/custom",
                "Phase181.Source",
                "State",
                "terun_interfaces_v1/msg/SampleCustomStateEnvelope",
                TerunFlow.PublishAndSubscribe,
                TerunRos2RouteEndpoint.R2fu,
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
                supportsRos2Native: true,
                declaredSubscriptionEncoding: TerunEncoding.JSON,
                contractKind: TerunRos2GeneratedContractKind.CustomInterface,
                staticInterfacePackageId: "dev.terun.ros2.interfaces",
                rosPackageName: "terun_interfaces_v1",
                interfaceRevision: 1,
                interfaceDigest: Digest,
                baseRuntimePackageId: "dev.unity2foxglove.ros2forunity.runtime.jazzy.win64",
                canonicalPayloadType: "terun_interfaces_v1/msg/SampleCustomState",
                customEnvelopeOriginAccessor:
                    value => value is TestEnvelope envelope ? envelope.Origin : string.Empty);

            return new TerunRos2SubscriptionBinding<TestEnvelope>(
                contract,
                1,
                () => 1,
                4L * 1024L * 1024L,
                (borrowed, _) =>
                {
                    backend.CopyCount++;
                    var copy = new TestEnvelope { Origin = borrowed.Origin, Value = borrowed.Value };
                    onOwned?.Invoke(copy);
                    return copy;
                },
                value => value.Dispose(),
                value =>
                {
                    var dto = mapToDto(value);
                    Assert.IsType<TestDto>(dto);
                    onAppliedDto?.Invoke(dto);
                },
                _ => false,
                backend,
                TerunResolvedQos.Default,
                new ManagedQosFactory(),
                value => contract.TryGetCustomEnvelopeOrigin(value, out var origin)
                         && TerunRos2CustomOriginRegistry.IsCurrentOrigin(identity, origin));
        }

        private sealed class TestDto
        {
            public int Value { get; set; }
        }

        private sealed class TestEnvelope : ROS2.Message, IDisposable
        {
            public string Origin { get; set; }
            public int Value { get; set; }
            public int DisposeCount { get; private set; }
            public bool IsDisposed => DisposeCount != 0;
            public void Dispose() => DisposeCount++;
        }

        private sealed class FakeBackend : ITerunRos2NativeBackend
        {
            private Action<TestEnvelope> _callback;

            public int CopyCount { get; set; }
            public int RemoveCount { get; private set; }
            public int ReleaseCount { get; private set; }

            public TerunRos2NativeBackendRegistration Register<T>(
                TerunRos2GeneratedContract contract,
                ITerunRos2NativeQosProfile qosProfile,
                Action<T> callback)
                where T : ROS2.Message, new()
            {
                _callback = value => callback((T)(ROS2.Message)value);
                return TerunRos2NativeBackendRegistration.Success(new Token());
            }

            public void RemoveSubscription(ITerunRos2NativeSubscriptionToken token) => RemoveCount++;
            public bool ReleaseNodeOwnership()
            {
                ReleaseCount++;
                return true;
            }
            public void Invoke(TestEnvelope envelope) => _callback(envelope);

            private sealed class Token : ITerunRos2NativeSubscriptionToken
            {
                public bool IsUsable => true;
            }
        }

        private sealed class ManagedQosFactory : ITerunRos2NativeQosProfileFactory
        {
            public ITerunRos2NativeQosProfile Create(ROS2.QosPresetProfile preset) => new ManagedQosProfile();
        }

        private sealed class ManagedQosProfile : ITerunRos2NativeQosProfile
        {
            public ROS2.QualityOfServiceProfile NativeProfile => null;
            public void SetHistory(ROS2.HistoryPolicy history, int depth) { }
            public void SetPolicies(
                ROS2.HistoryPolicy history,
                int depth,
                ROS2.ReliabilityPolicy reliability,
                ROS2.DurabilityPolicy durability) { }
            public void Dispose() { }
        }
    }
}
#endif
