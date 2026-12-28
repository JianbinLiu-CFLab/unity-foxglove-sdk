// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2ForUnity
// Purpose: Verify typed native subscription binding lifecycle and ownership.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using Unity2Foxglove.Ros2ForUnity.Native;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{



public sealed partial class TerunRos2SubscriptionHostTests
    {
        [Fact]
        public void RuntimeDiagnosticOrderingUsesEndpointAsTheFinalDeterministicTieBreaker()
        {
            var diagnostics = new TerunRos2SubscriptionDiagnostics();
            var snapshot = Snapshot(
                "same-contract",
                TerunRos2SubscriptionBindingState.Receiving,
                TerunRos2RegistrationError.None,
                string.Empty,
                received: 9);
            diagnostics.Update("source:9|same-contract", snapshot);
            diagnostics.Update(
                "source:1|same-contract",
                Snapshot(
                    "same-contract",
                    TerunRos2SubscriptionBindingState.Receiving,
                    TerunRos2RegistrationError.None,
                    string.Empty,
                    received: 1));

            var snapshots = diagnostics.GetSnapshots();

            Assert.Equal(2, snapshots.Length);
            Assert.Equal(1, snapshots[0].Received);
            Assert.Equal(9, snapshots[1].Received);
        }

        [Fact]
        public void OneRegistrationFailureDoesNotPreventTheNextContract()
        {
            var failures = 0;
            var laterRegistrations = 0;

            Assert.False(TerunRos2RegistrationIsolation.TryRun(
                () => throw new InvalidOperationException("first failed"),
                _ => failures++));
            Assert.True(TerunRos2RegistrationIsolation.TryRun(
                () => laterRegistrations++,
                _ => failures++));

            Assert.Equal(1, failures);
            Assert.Equal(1, laterRegistrations);
        }

        [Fact]
        [Trait("Phase", "184-F")]
        public void NullStreamRegistrationStillMarksTheEndpointSeenForStableDiagnostics()
        {
            var hub = new TerunRos2SubscriptionHub();
            var source = new NativeOnlySource();
            var sourceCandidateType = typeof(TerunRos2SubscriptionHub).GetNestedType(
                "SourceCandidate",
                BindingFlags.NonPublic);
            Assert.NotNull(sourceCandidateType);
            var sourceCandidate = Activator.CreateInstance(
                sourceCandidateType,
                BindingFlags.Instance | BindingFlags.NonPublic,
                binder: null,
                args: new object[] { source, source, null },
                culture: null);
            var registrarType = typeof(TerunRos2SubscriptionHub).GetNestedType(
                "CollectingRegistrar",
                BindingFlags.NonPublic);
            Assert.NotNull(registrarType);
            var registrar = Assert.IsAssignableFrom<ITerunRos2SubscriptionRegistrar>(
                Activator.CreateInstance(
                    registrarType,
                    BindingFlags.Instance | BindingFlags.NonPublic,
                    binder: null,
                    args: new[] { (object)hub, sourceCandidate },
                    culture: null));

            var contract = Contract("ros2-native", "default");
            registrar.RegisterStream<FakeHostMessage, FakeHostMessage>(
                contract,
                tryAdmitInput: null,
                materializeOwned: (message, _) => message,
                transferOwned: _ => { },
                clearOwned: () => { });

            var seenField = typeof(TerunRos2SubscriptionHub).GetField(
                "_seenEndpoints",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(seenField);
            var seen = Assert.IsType<HashSet<string>>(seenField.GetValue(hub));
            var identity = source.GetInstanceID() + "|" + contract.Id;
            Assert.Contains(identity, seen);

            var diagnosticsField = typeof(TerunRos2SubscriptionHub).GetField(
                "_diagnostics",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(diagnosticsField);
            var diagnostics = Assert.IsType<TerunRos2SubscriptionDiagnostics>(
                diagnosticsField.GetValue(hub));
            Assert.True(diagnostics.TryGet(identity, out var beforeReconcile));
            Assert.Equal(TerunRos2SubscriptionBindingState.Failed, beforeReconcile.State);
            Assert.Equal(TerunRos2RegistrationError.BackendFailure, beforeReconcile.Error);

            diagnostics.RemoveExcept(seen);

            Assert.True(diagnostics.TryGet(identity, out var afterReconcile));
            Assert.Equal(beforeReconcile, afterReconcile);
        }

        [Fact]
        public void FatalRegistrationFailurePassesThroughTheIsolationBoundary()
        {
            var failures = 0;

            Assert.Throws<OutOfMemoryException>(() =>
                TerunRos2RegistrationIsolation.TryRun(
                    () => throw new OutOfMemoryException("fatal registration"),
                    _ => failures++));

            Assert.Equal(0, failures);
        }

        [Fact]
        public void OneApplyFailureIsTerminalAndDoesNotPreventTheNextContract()
        {
            var first = new FakeHostBinding(
                "first",
                () => throw new InvalidOperationException("first setter failed"));
            var secondApplies = 0;
            var second = new FakeHostBinding("second", () =>
            {
                secondApplies++;
                return true;
            });

            Assert.False(TerunRos2ApplyIsolation.TryRun(first, 1, out var firstFailure));
            Assert.IsType<InvalidOperationException>(firstFailure);
            Assert.True(TerunRos2ApplyIsolation.TryRun(second, 1, out var secondFailure));
            Assert.Null(secondFailure);
            Assert.Equal(1, secondApplies);
            Assert.Equal(TerunRos2SubscriptionBindingState.Failed, first.State);
            Assert.True(first.TryGetSnapshot(1, out var snapshot));
            Assert.Equal(TerunRos2RegistrationError.ApplyFailure, snapshot.Error);
            Assert.Equal("The native ROS2 subscription could not apply the copied message.", snapshot.Diagnostic);
        }

        [Fact]
        public void FatalApplyFailurePassesThroughWithoutBeingRecordedAsAContractFailure()
        {
            var binding = new FakeHostBinding(
                "fatal-apply",
                () => throw new OutOfMemoryException("fatal apply"));

            Assert.Throws<OutOfMemoryException>(() =>
                TerunRos2ApplyIsolation.TryRun(binding, 1, out _));

            Assert.Equal(TerunRos2SubscriptionBindingState.Ready, binding.State);
        }

        private static TerunRos2GeneratedContract Contract(
            string provider,
            string qos,
            global::Terun.TerunFlow mode =
                global::Terun.TerunFlow.Subscribe,
            bool supportsNative = true)
        {
            var hasExplicitQosProfile = TryParseQosProfile(qos, out var qosProfile);
            return new TerunRos2GeneratedContract(
                "host-contract-" + provider + "-" + qos,
                "/native/string",
                "Demo.HostReceiver",
                "_incoming",
                "std_msgs/msg/String",
                mode,
                ParseProvider(provider),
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
                supportsRos2Native: supportsNative);
        }

        private static TerunRos2GeneratedContract CustomContract(
            TerunRos2RouteEndpoint provider,
            global::Terun.TerunEncoding encoding)
            => new TerunRos2GeneratedContract(
                "custom-contract",
                "/native/custom",
                "Demo.CustomReceiver",
                "_incoming",
                "terun_interfaces_v1/msg/CustomEnvelope",
                global::Terun.TerunFlow.PublishAndSubscribe,
                provider,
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
                declaredSubscriptionEncoding: encoding,
                contractKind: TerunRos2GeneratedContractKind.CustomInterface,
                staticInterfacePackageId: "dev.terun.ros2.interfaces",
                rosPackageName: "terun_interfaces_v1",
                interfaceRevision: 1,
                interfaceDigest: "f55758298bc45bd60d9ebb1cd92fac86d647c1574e04e16ddf72d3d7fb2531be",
                baseRuntimePackageId: "dev.unity2foxglove.ros2forunity.runtime.jazzy.win64",
                canonicalPayloadType: "terun_interfaces_v1/msg/Custom");

        private static TerunRos2RouteEndpoint ParseProvider(string provider)
            => provider == "ros2-native"
                ? TerunRos2RouteEndpoint.R2fu
                : provider == "foxglove" || provider == "foxglove-stream"
                    ? TerunRos2RouteEndpoint.WebSocket
                    : provider == "invalid"
                        ? (TerunRos2RouteEndpoint)99
                        : (TerunRos2RouteEndpoint)0;

        private static bool TryParseQosProfile(
            string qos,
            out TerunQosProfile profile)
        {
            switch (qos)
            {
                case "reliable":
                    profile = TerunQosProfile.Default;
                    return true;
                case "sensor-data":
                    profile = TerunQosProfile.SensorData;
                    return true;
                case "default":
                    profile = TerunQosProfile.Default;
                    return true;
                case "inherit":
                    profile = default;
                    return false;
                default:
                    throw new ArgumentOutOfRangeException(nameof(qos), qos, "Unknown test QoS.");
            }
        }

        private static void AssertResolvedQos(
            TerunResolvedQos expected,
            TerunResolvedQos actual)
        {
            Assert.Equal(expected, actual);
            Assert.Equal(expected.Profile, actual.Profile);
            Assert.Equal(expected.Reliability, actual.Reliability);
            Assert.Equal(expected.Durability, actual.Durability);
            Assert.Equal(expected.History, actual.History);
            Assert.Equal(expected.Depth, actual.Depth);
        }

        private static TerunRos2SubscriptionBindingSnapshot Snapshot(
            string id,
            TerunRos2SubscriptionBindingState state,
            TerunRos2RegistrationError error,
            string diagnostic,
            long received = 0)
            => new TerunRos2SubscriptionBindingSnapshot(
                id,
                1,
                state,
                error,
                diagnostic,
                received,
                0,
                0,
                0,
                0,
                0,
                0);

        private sealed class FakeHostMessage : ROS2.Message, IDisposable
        {
            public bool IsDisposed { get; private set; }

            public void Dispose() => IsDisposed = true;
        }

        private sealed class FakeHostBinding : ITerunRos2HostBinding
        {
            private readonly Func<bool> _apply;
            private TerunRos2RegistrationResult _result = TerunRos2RegistrationResult.Success();

            internal FakeHostBinding(string id, Func<bool> apply)
            {
                Contract = new TerunRos2GeneratedContract(
                    id, "/" + id, "Demo.Host", "_message", "std_msgs/msg/String",
                    global::Terun.TerunFlow.Subscribe,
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
                    supportsRos2Native: true);
                _apply = apply;
                State = TerunRos2SubscriptionBindingState.Ready;
            }

            public TerunRos2GeneratedContract Contract { get; }
            public string ContractId => Contract.Id;
            public long SessionGeneration => 1;
            public TerunRos2SubscriptionBindingState State { get; private set; }
            public bool CanRetryRegistration => false;
            public TerunRos2RegistrationResult TryRegister() => _result;
            public bool TryApplyLatest(long activeSessionGeneration) => _apply();
            public void RecordApplyFailure(Exception exception)
            {
                State = TerunRos2SubscriptionBindingState.Failed;
                _result = TerunRos2RegistrationResult.Failure(
                    TerunRos2RegistrationError.ApplyFailure,
                    exception.GetType().Name + ": " + exception.Message);
            }
            public bool TryGetSnapshot(long activeSessionGeneration, out TerunRos2SubscriptionBindingSnapshot snapshot)
            {
                snapshot = Snapshot(ContractId, State, _result.Error, _result.Diagnostic);
                return activeSessionGeneration == SessionGeneration;
            }
            public TerunRos2AcceptanceArmStatus ArmAcceptanceAttempt(
                out TerunRos2AcceptanceAttemptSnapshot snapshot)
            {
                snapshot = default;
                return TerunRos2AcceptanceArmStatus.EndpointUnavailable;
            }
            public bool TryGetAcceptanceAttempt(out TerunRos2AcceptanceAttemptSnapshot snapshot)
            {
                snapshot = default;
                return false;
            }
            public bool EndAcceptanceAttempt(long epoch) => false;
            public bool TryCompleteAcceptanceAttempt(
                long epoch,
                out TerunRos2AcceptanceAttemptSnapshot snapshot)
            {
                snapshot = default;
                return false;
            }
            public void Stop() => State = TerunRos2SubscriptionBindingState.Stopped;
        }

        private sealed class NativeOnlySource : UnityEngine.MonoBehaviour, ITerunRos2SubscriptionSource
        {
            public int TerunRos2SubscriptionCount => 1;

            public void TerunRos2RegisterSubscriptions(ITerunRos2SubscriptionRegistrar registrar)
            {
            }
        }

        private sealed class CustomNativeOnlySource : UnityEngine.MonoBehaviour, ITerunRos2CustomSubscriptionSource
        {
            public int TerunRos2CustomSubscriptionCount => 1;

            public void TerunRos2RegisterCustomSubscriptions(ITerunRos2SubscriptionRegistrar registrar)
            {
            }
        }

        private sealed class HostManagedQosProfile : ITerunRos2NativeQosProfile
        {
            public ROS2.QualityOfServiceProfile NativeProfile { get; } = null;
            public void SetHistory(ROS2.HistoryPolicy history, int depth) { }
            public void SetPolicies(ROS2.HistoryPolicy history, int depth, ROS2.ReliabilityPolicy reliability, ROS2.DurabilityPolicy durability) { }
            public void Dispose() { }
        }

        private sealed class FakeR2fuNodeDriver : ITerunRos2R2fuNodeDriver
        {
            public int CreateCount { get; private set; }
            public int RemoveCount { get; private set; }
            public int ReleaseNodeCount { get; private set; }
            public int ReleaseFailuresRemaining { get; set; }
            public List<ROS2.QualityOfServiceProfile> SeenQos { get; } = new List<ROS2.QualityOfServiceProfile>();
            public bool RemoveReturns { get; set; } = true;

            public object CreateSubscription<T>(string topic, Action<T> callback, ROS2.QualityOfServiceProfile qos)
                where T : ROS2.Message, new()
            {
                CreateCount++;
                SeenQos.Add(qos);
                return new object();
            }

            public bool IsSubscriptionUsable(object subscription) => subscription != null;

            public bool RemoveSubscription(object subscription)
            {
                Assert.NotNull(subscription);
                RemoveCount++;
                return RemoveReturns;
            }

            public object CreatePublisher<T>(string topic, ROS2.QualityOfServiceProfile qos)
                where T : ROS2.Message, new()
                => new object();

            public bool IsPublisherUsable<T>(object publisher)
                where T : ROS2.Message, new()
                => publisher != null;

            public bool Publish<T>(object publisher, T message)
                where T : ROS2.Message, new()
                => publisher != null && message != null;

            public bool RemovePublisher<T>(object publisher)
                where T : ROS2.Message, new()
                => publisher != null;

            public bool ReleaseNode()
            {
                ReleaseNodeCount++;
                if (ReleaseFailuresRemaining > 0)
                {
                    ReleaseFailuresRemaining--;
                    return false;
                }
                return true;
            }
        }
    }
}
#endif
