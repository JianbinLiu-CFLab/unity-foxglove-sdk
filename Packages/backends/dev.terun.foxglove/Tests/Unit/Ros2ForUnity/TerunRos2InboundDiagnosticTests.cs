// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Reflection;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2ForUnity.Native;
using Xunit;
using TestEnvelope = terun_interfaces_v1.msg.SampleCustomStateE57FAE86F8FEEnvelope;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    public sealed class TerunRos2InboundDiagnosticTests
    {
        [Fact]
        public void MissingTypesupportIsReportedForValueAndOwnedStreamSubscriptions()
        {
            var hub = new TerunRos2SubscriptionHub();
            var policy = new TerunSubscriptionSessionPolicy(1, true, new TerunTransportId("unity2foxglove.r2fu"),
                default, default, 60, 10, 1024);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(TerunRos2SubscriptionHub).GetField("_policy", flags).SetValue(hub, policy);
            var source = new MissingCatalogSource { isActiveAndEnabled = true };
            UnityEngine.Object.RegisterForTests(source);
            try
            {
                typeof(TerunRos2SubscriptionHub).GetMethod("EnsureHostCleanupQueue", flags).Invoke(hub, null);
                typeof(TerunRos2SubscriptionHub).GetMethod("ScanAndReconcile", flags).Invoke(hub, null);
                var diagnostics = (TerunRos2SubscriptionDiagnostics)typeof(TerunRos2SubscriptionHub)
                    .GetField("_diagnostics", flags).GetValue(hub);
                var snapshots = diagnostics.GetSnapshots();
                Assert.Equal(2, snapshots.Length);
                Assert.Contains(snapshots, item => item.Topic == "/native/value");
                Assert.Contains(snapshots, item => item.Topic == "/native/stream");
                Assert.All(snapshots, item =>
                {
                    Assert.Equal(TerunRos2SubscriptionBindingState.Unsupported, item.State);
                    Assert.Equal("TypesupportUnavailable", item.LastErrorCode);
                    Assert.DoesNotContain("test-fixture", item.LastErrorMessage);
                });
            }
            finally
            {
                UnityEngine.Object.ResetForTests();
            }
        }

        private sealed class MissingCatalogSource : UnityEngine.MonoBehaviour, ITerunRos2CustomSubscriptionSource
        {
            public int TerunRos2CustomSubscriptionCount => 2;

            public void TerunRos2RegisterCustomSubscriptions(ITerunRos2SubscriptionRegistrar registrar)
            {
                registrar.Register<TestEnvelope>(MissingCatalogContract("value"), (value, _) => value,
                    _ => { }, _ => { }, _ => true, null, null, null);
                registrar.RegisterStream<TestEnvelope, int>(MissingCatalogContract("stream"), () => true,
                    (_, __) => 1, _ => { }, () => { });
            }

            private static TerunRos2GeneratedContract MissingCatalogContract(string member)
                => new TerunRos2GeneratedContract(member, "/native/" + member, "Receiver", member,
                    "test_msgs/msg/Envelope", TerunFlow.Subscribe, TerunRos2RouteEndpoint.R2fu,
                    TerunQosProfile.Default, true, default, false, default, false, default, false, 0, false,
                    true, default, TerunRos2GeneratedContractKind.CustomInterface,
                    "test-fixture.interfaces", "test_msgs", 1, new string('a', 64), "test-fixture.runtime",
                    "test_msgs/msg/Payload");
        }

        [Fact]
        public void KnownRegistrationErrorsHaveStablePublicCodes()
        {
            foreach (TerunRos2RegistrationError error in Enum.GetValues(typeof(TerunRos2RegistrationError)))
            {
                var binding = new TerunRos2SubscriptionBindingSnapshot(
                    "subscription", 1, default, error, "private backend detail", 0, 0, 0, 0, 0, 0, 0);
                var snapshot = new TerunRos2SubscriptionDiagnosticSnapshot(binding, default);
                Assert.Equal(error == TerunRos2RegistrationError.None ? string.Empty : error.ToString(),
                    snapshot.LastErrorCode);
                Assert.DoesNotContain("private", snapshot.LastErrorMessage);
            }
        }

        [Fact]
        public void InboundTypedLoadFailureReportsIdentityAndRollsBackSubscription()
        {
            ROS2.UnsatisfiedLinkException failure = new ROS2.NativeLibraryLoadError(
                @"C:\private\custom.dll", ROS2.NativeLibraryLoadStage.Identity, 0);
            Assert.Equal("ros2cs_common", failure.GetType().Assembly.GetName().Name);
            var driver = new FailingSubscriptionDriver(new TargetInvocationException(failure));
            var contract = new TerunRos2GeneratedContract(
                "typed-load-failure", "/native/typed_failure", "Demo.Receiver", "_incoming",
                "terun_interfaces_v1/msg/SampleCustomStateE57FAE86F8FEEnvelope",
                TerunFlow.Subscribe, TerunRos2RouteEndpoint.R2fu, TerunQosProfile.Default,
                hasExplicitQosProfile: true,
                qosReliability: default, hasExplicitQosReliability: false,
                qosDurability: default, hasExplicitQosDurability: false,
                qosHistory: default, hasExplicitQosHistory: false,
                qosDepth: 0, hasExplicitQosDepth: false,
                supportsRos2Native: true);
            var owner = new Ros2ForUnityTerunNodeOwner(driver);
            var backend = owner.AcquireBackend();
            try
            {
                using var qos = new DiagnosticQosProfile();
                var registration = backend.Register<TestEnvelope>(contract, qos, _ => { });
                var result = TerunRos2RegistrationResult.Failure(registration.Error, registration.Diagnostic);

                Assert.False(registration.Succeeded);
                Assert.Equal(TerunRos2RegistrationError.NativeRuntimeSurfaceUnavailable, registration.Error);
                Assert.Equal("NativeLibraryLoadError.Identity.Win32_0", result.FailureKind);
                Assert.Contains("restart the Editor", result.Diagnostic, StringComparison.Ordinal);
                Assert.DoesNotContain("private", registration.Diagnostic, StringComparison.Ordinal);
                Assert.Null(registration.Token);
                Assert.Equal(1, driver.CreateSubscriptionCount);
                Assert.Equal(1, driver.RemoveSubscriptionCount);
            }
            finally
            {
                backend.ReleaseNodeOwnership();
                owner.ReleaseHostOwnership();
            }

            Assert.Equal(1, driver.ReleaseNodeCount);
        }

        private sealed class DiagnosticQosProfile : ITerunRos2NativeQosProfile
        {
            public ROS2.QualityOfServiceProfile NativeProfile => null;

            public void SetHistory(ROS2.HistoryPolicy history, int depth) { }

            public void SetPolicies(
                ROS2.HistoryPolicy history, int depth,
                ROS2.ReliabilityPolicy reliability, ROS2.DurabilityPolicy durability) { }

            public void Dispose() { }
        }

        private sealed class FailingSubscriptionDriver : ITerunRos2R2fuNodeDriver
        {
            private readonly object _subscription = new object();
            private readonly Exception _failure;

            public FailingSubscriptionDriver(Exception failure) => _failure = failure;

            public int CreateSubscriptionCount { get; private set; }
            public int RemoveSubscriptionCount { get; private set; }
            public int ReleaseNodeCount { get; private set; }

            public object CreateSubscription<T>(string topic, Action<T> callback, ROS2.QualityOfServiceProfile qos)
                where T : ROS2.Message, new()
            {
                CreateSubscriptionCount++;
                return _subscription;
            }

            public bool IsSubscriptionUsable(object subscription) => throw _failure;

            public bool RemoveSubscription(object subscription)
            {
                Assert.Same(_subscription, subscription);
                RemoveSubscriptionCount++;
                return true;
            }

            public bool ReleaseNode()
            {
                ReleaseNodeCount++;
                return true;
            }

            public object CreatePublisher<T>(string topic, ROS2.QualityOfServiceProfile qos)
                where T : ROS2.Message, new() => throw new NotSupportedException();

            public bool IsPublisherUsable<T>(object publisher) where T : ROS2.Message, new() => false;
            public bool Publish<T>(object publisher, T message) where T : ROS2.Message, new() => false;
            public bool RemovePublisher<T>(object publisher) where T : ROS2.Message, new() => false;
        }
    }
}
#endif
