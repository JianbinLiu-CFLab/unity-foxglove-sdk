// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2ForUnity
// Purpose: Lock the portable Terun QoS mapping and temporary-profile lifetime.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2ForUnity.Native;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    public sealed partial class TerunRos2NativeQosMapperTests
    {
        [Fact]
        public void NativeTransportAdmissionSharesTheTopicQuotaAcrossBindings()
        {
            TerunTopicAdmissionRegistry.Reset();
            try
            {
                var first = new TerunRos2TransportAdmissionGate(1, "/phase297/shared");
                var second = new TerunRos2TransportAdmissionGate(1, "/phase297/shared");
                Assert.True(first.TryAccept(100L));
                Assert.False(second.TryAccept(100L));
                TerunTopicAdmissionRegistry.Reset();
                Assert.True(TerunTopicAdmissionRegistry.TryAccept("/phase297/shared", 1d, 1));
                Assert.False(new TerunRos2TransportAdmissionGate(1, "/phase297/shared").TryAccept(System.Diagnostics.Stopwatch.GetTimestamp()));
            }
            finally
            {
                TerunTopicAdmissionRegistry.Reset();
            }
        }

        [Fact]
        public void BindingConstructionFailureDoesNotRetainAdmissionReference()
        {
            const long scope = 297002L;
            const string topic = "/phase297/construction-failure";
            TerunTopicAdmissionRegistry.Reset(scope);

            Assert.Throws<ArgumentNullException>(() => CreateBinding(
                null,
                TerunResolvedQos.Default,
                new RecordingFactory(),
                topic,
                scope));

            var gate = new TerunRos2TransportAdmissionGate(1, topic, scope: scope);
            Assert.True(gate.TryAccept(100L));
            gate.Release();
            var retryGate = new TerunRos2TransportAdmissionGate(1, topic, scope: scope);
            Assert.True(retryGate.TryAccept(100L));
            retryGate.Release();
            TerunTopicAdmissionRegistry.Remove(scope, topic);
        }

        [Theory]
        [InlineData("humble", "rmw_fastrtps_cpp")]
        [InlineData("jazzy", "rmw_cyclonedds_cpp")]
        [InlineData("jazzy", "rmw_zenoh_cpp")]
        [InlineData("lyrical", "rmw_zenoh_cpp")]
        public void MappingIsTheSameForEveryDistroAndMiddleware(string distro, string rmw)
        {
            var previousDistro = Environment.GetEnvironmentVariable("ROS_DISTRO");
            var previousRmw = Environment.GetEnvironmentVariable("RMW_IMPLEMENTATION");
            Environment.SetEnvironmentVariable("ROS_DISTRO", distro);
            Environment.SetEnvironmentVariable("RMW_IMPLEMENTATION", rmw);
            try
            {
                AssertMaps(
                    new TerunResolvedQos(
                        TerunQosProfile.Default,
                        TerunQosReliability.BestEffort,
                        TerunQosDurability.TransientLocal,
                        TerunQosHistory.KeepLast,
                        37),
                    ROS2.HistoryPolicy.QOS_POLICY_HISTORY_KEEP_LAST,
                    37,
                    ROS2.ReliabilityPolicy.QOS_POLICY_RELIABILITY_BEST_EFFORT,
                    ROS2.DurabilityPolicy.QOS_POLICY_DURABILITY_TRANSIENT_LOCAL);
            }
            finally
            {
                Environment.SetEnvironmentVariable("ROS_DISTRO", previousDistro);
                Environment.SetEnvironmentVariable("RMW_IMPLEMENTATION", previousRmw);
            }
        }

        private static TerunResolvedQos ResolvedProfile(TerunQosProfile profile)
        {
            switch (profile)
            {
                case TerunQosProfile.Default:
                    return TerunResolvedQos.Default;
                case TerunQosProfile.SensorData:
                    return TerunResolvedQos.SensorData;
                case TerunQosProfile.SystemDefault:
                    return TerunResolvedQos.SystemDefault;
                default:
                    throw new ArgumentOutOfRangeException(nameof(profile));
            }
        }

        private static void AssertMaps(
            TerunResolvedQos qos,
            ROS2.HistoryPolicy expectedHistory,
            int expectedDepth,
            ROS2.ReliabilityPolicy expectedReliability,
            ROS2.DurabilityPolicy expectedDurability,
            ROS2.QosPresetProfile expectedPreset = ROS2.QosPresetProfile.DEFAULT)
        {
            var factory = new RecordingFactory();

            var result = Ros2ForUnityNativeQosMapper.TryCreate(qos, factory, out var profile);

            Assert.True(result.Succeeded);
            Assert.NotNull(profile);
            Assert.Equal(1, factory.CreateCount);
            Assert.Equal(expectedPreset, factory.Profile.Preset);
            Assert.Same(factory.Profile, profile);
            AssertPolicies(
                factory.Profile,
                expectedHistory,
                expectedDepth,
                expectedReliability,
                expectedDurability);
            Assert.Equal(0, factory.Profile.DisposeCount);

            profile.Dispose();

            Assert.Equal(1, factory.Profile.DisposeCount);
        }

        private static void AssertPolicies(
            RecordingProfile profile,
            ROS2.HistoryPolicy expectedHistory,
            int expectedDepth,
            ROS2.ReliabilityPolicy expectedReliability,
            ROS2.DurabilityPolicy expectedDurability)
        {
            Assert.Equal(0, profile.SetHistoryCount);
            Assert.Equal(1, profile.SetPoliciesCount);
            Assert.Equal(expectedHistory, profile.History);
            Assert.Equal(expectedDepth, profile.Depth);
            Assert.Equal(expectedReliability, profile.Reliability);
            Assert.Equal(expectedDurability, profile.Durability);
        }

        private static string FindRepositoryRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null)
            {
                if (Directory.Exists(Path.Combine(directory.FullName, "Packages")))
                    return directory.FullName;
                directory = directory.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate the repository root.");
        }

        private static TerunRos2SubscriptionBinding<QosMessage> CreateBinding(
            ITerunRos2NativeBackend backend,
            TerunResolvedQos qos,
            RecordingFactory factory,
            string topic = null,
            long scope = 0L)
            => new TerunRos2SubscriptionBinding<QosMessage>(
                new TerunRos2GeneratedContract(
                    "qos-contract",
                    "/qos",
                    "Demo.QosReceiver",
                    "_message",
                    "std_msgs/msg/String",
                    TerunFlow.Subscribe,
                    TerunRos2RouteEndpoint.R2fu,
                    qos.Profile,
                    true,
                    qos.Reliability,
                    true,
                    qos.Durability,
                    true,
                    qos.History,
                    true,
                    qos.Depth,
                    true,
                    true),
                1,
                () => 1,
                1024,
                (source, _) => new QosMessage(),
                message => message.Dispose(),
                _ => { },
                _ => false,
                backend,
                qos,
                factory,
                transportAdmissionRateLimitHz: 1,
                transportAdmissionTopic: topic,
                transportAdmissionScope: scope);

        private sealed class RecordingFactory : ITerunRos2NativeQosProfileFactory
        {
            public int CreateCount { get; private set; }
            public RecordingProfile Profile { get; private set; }
            public Exception ConfigureException { get; set; }
            public Exception DisposeException { get; set; }

            public ITerunRos2NativeQosProfile Create(ROS2.QosPresetProfile preset)
            {
                CreateCount++;
                Profile = new RecordingProfile(
                    preset,
                    () => ConfigureException,
                    () => DisposeException);
                return Profile;
            }
        }

        private sealed class RecordingProfile : ITerunRos2NativeQosProfile
        {
            private readonly Func<Exception> _configureException;
            private readonly Func<Exception> _disposeException;

            public RecordingProfile(
                ROS2.QosPresetProfile preset,
                Func<Exception> configureException,
                Func<Exception> disposeException)
            {
                Preset = preset;
                _configureException = configureException;
                _disposeException = disposeException;
            }

            public ROS2.QosPresetProfile Preset { get; }
            public ROS2.HistoryPolicy? History { get; private set; }
            public int Depth { get; private set; }
            public ROS2.ReliabilityPolicy? Reliability { get; private set; }
            public ROS2.DurabilityPolicy? Durability { get; private set; }
            public int SetHistoryCount { get; private set; }
            public int SetPoliciesCount { get; private set; }
            public int DisposeCount { get; private set; }
            public ROS2.QualityOfServiceProfile NativeProfile => null;

            public void SetHistory(ROS2.HistoryPolicy history, int depth)
            {
                SetHistoryCount++;
                History = history;
                Depth = depth;
                ThrowIfConfigured();
            }

            public void SetPolicies(
                ROS2.HistoryPolicy history,
                int depth,
                ROS2.ReliabilityPolicy reliability,
                ROS2.DurabilityPolicy durability)
            {
                SetPoliciesCount++;
                History = history;
                Depth = depth;
                Reliability = reliability;
                Durability = durability;
                ThrowIfConfigured();
            }

            public void Dispose()
            {
                DisposeCount++;
                var exception = _disposeException();
                if (exception != null)
                    throw exception;
            }

            private void ThrowIfConfigured()
            {
                var exception = _configureException();
                if (exception != null)
                    throw exception;
            }
        }

        private sealed class RecordingBackend : ITerunRos2NativeBackend
        {
            public int RegisterCount { get; private set; }
            public int NodeOwnershipAcquireCount { get; private set; }
            public int RemoveCount { get; private set; }
            public int NodeOwnershipReleaseCount { get; private set; }
            public int DisposeCountAtRegistration { get; private set; }
            public ITerunRos2NativeQosProfile Profile { get; private set; }

            public TerunRos2NativeBackendRegistration Register<T>(
                TerunRos2GeneratedContract contract,
                ITerunRos2NativeQosProfile qosProfile,
                Action<T> callback)
                where T : ROS2.Message, new()
            {
                RegisterCount++;
                NodeOwnershipAcquireCount++;
                Profile = qosProfile;
                DisposeCountAtRegistration = ((RecordingProfile)qosProfile).DisposeCount;
                return TerunRos2NativeBackendRegistration.Success(new RecordingToken());
            }

            public void RemoveSubscription(ITerunRos2NativeSubscriptionToken token)
                => RemoveCount++;

            public bool ReleaseNodeOwnership()
            {
                NodeOwnershipReleaseCount++;
                return true;
            }
        }

        private sealed class RecordingToken : ITerunRos2NativeSubscriptionToken
        {
            public bool IsUsable => true;
        }

        private sealed class QosMessage : ROS2.Message, IDisposable
        {
            public bool IsDisposed { get; private set; }

            public void Dispose() => IsDisposed = true;
        }
    }
}
#endif
