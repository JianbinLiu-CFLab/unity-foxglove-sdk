// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Reflection;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2ForUnity.Native;
using Xunit;
using TestEnvelope = unity2foxglove_foxrun_interfaces_v1.msg.Phase181State48D288ED82F1Envelope;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    public sealed class FoxRunRos2InboundDiagnosticTests
    {
        [Fact]
        public void InboundTypedLoadFailureReportsIdentityAndRollsBackSubscription()
        {
            ROS2.UnsatisfiedLinkException failure = new ROS2.NativeLibraryLoadError(
                @"C:\private\custom.dll", ROS2.NativeLibraryLoadStage.Identity, 0);
            Assert.Equal("ros2cs_common", failure.GetType().Assembly.GetName().Name);
            var driver = new FailingSubscriptionDriver(new TargetInvocationException(failure));
            var contract = new FoxRunRos2GeneratedContract(
                "typed-load-failure", "/native/typed_failure", "Demo.Receiver", "_incoming",
                "unity2foxglove_foxrun_interfaces_v1/msg/Phase181State48D288ED82F1Envelope",
                FoxRunFlow.Subscribe, FoxRunRos2RouteEndpoint.R2fu, FoxRunQosProfile.Default,
                hasExplicitQosProfile: true,
                qosReliability: default, hasExplicitQosReliability: false,
                qosDurability: default, hasExplicitQosDurability: false,
                qosHistory: default, hasExplicitQosHistory: false,
                qosDepth: 0, hasExplicitQosDepth: false,
                supportsRos2Native: true);
            var owner = new Ros2ForUnityFoxRunNodeOwner(driver);
            var backend = owner.AcquireBackend();
            try
            {
                using var qos = new DiagnosticQosProfile();
                var registration = backend.Register<TestEnvelope>(contract, qos, _ => { });
                var result = FoxRunRos2RegistrationResult.Failure(registration.Error, registration.Diagnostic);

                Assert.False(registration.Succeeded);
                Assert.Equal(FoxRunRos2RegistrationError.NativeRuntimeSurfaceUnavailable, registration.Error);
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

        private sealed class DiagnosticQosProfile : IFoxRunRos2NativeQosProfile
        {
            public ROS2.QualityOfServiceProfile NativeProfile => null;

            public void SetHistory(ROS2.HistoryPolicy history, int depth) { }

            public void SetPolicies(
                ROS2.HistoryPolicy history, int depth,
                ROS2.ReliabilityPolicy reliability, ROS2.DurabilityPolicy durability) { }

            public void Dispose() { }
        }

        private sealed class FailingSubscriptionDriver : IFoxRunRos2R2fuNodeDriver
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
