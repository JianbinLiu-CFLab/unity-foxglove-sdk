// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2ForUnity
// Purpose: Lock custom native publisher replacement to Manager publish-session identity.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2ForUnity.Native;
using Xunit;

namespace Unity2Foxglove.Tests.Ros2ForUnity
{
    public sealed class TerunRos2CustomPublisherSessionTrackerTests
    {
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void FailedPublisherBindingRetentionFollowsCleanupOwnership(bool cleanupPending)
        {
            Assert.Equal(
                cleanupPending,
                TerunRos2CustomPublisherHub.ShouldTrackFailedBinding(cleanupPending));
        }

        [Fact]
        public void FailedPublisherBindingIsRetainedWhenCleanupIsPending()
        {
            var bindings = new List<ITerunRos2CustomPublisherHostedBinding>();
            var existing = new HashSet<string>(StringComparer.Ordinal);
            var binding = new FakeHostedBinding("pending", new List<string>(), throws: false, cleanupPending: true);

            Assert.True(TerunRos2CustomPublisherHub.TrackFailedBinding(
                bindings,
                existing,
                binding.Identity,
                binding));
            Assert.Same(binding, Assert.Single(bindings));
            Assert.Contains(binding.Identity, existing);
        }

        [Fact]
        public void CompletedFailedPublisherBindingIsNotRetained()
        {
            var bindings = new List<ITerunRos2CustomPublisherHostedBinding>();
            var existing = new HashSet<string>(StringComparer.Ordinal);
            var binding = new FakeHostedBinding("completed", new List<string>(), throws: false);

            Assert.False(TerunRos2CustomPublisherHub.TrackFailedBinding(
                bindings,
                existing,
                binding.Identity,
                binding));
            Assert.Empty(bindings);
            Assert.Empty(existing);
        }

        [Fact]
        public void NativeSurfaceFailureSuppressesRepeatedRegistrationUntilSessionReset()
        {
            var terminalFailures = new HashSet<string>(StringComparer.Ordinal);

            Assert.False(
                TerunRos2CustomPublisherHub.ShouldSuppressTerminalRegistrationFailure(
                    terminalFailures,
                    "source|contract"));
            Assert.True(
                TerunRos2CustomPublisherHub.RecordTerminalRegistrationFailure(
                    terminalFailures,
                    "source|contract",
                    TerunRos2RegistrationError.NativeRuntimeSurfaceUnavailable));
            Assert.True(
                TerunRos2CustomPublisherHub.ShouldSuppressTerminalRegistrationFailure(
                    terminalFailures,
                    "source|contract"));
            Assert.False(
                TerunRos2CustomPublisherHub.RecordTerminalRegistrationFailure(
                    terminalFailures,
                    "source|contract",
                    TerunRos2RegistrationError.NativeRuntimeSurfaceUnavailable));

            terminalFailures.Clear();

            Assert.False(
                TerunRos2CustomPublisherHub.ShouldSuppressTerminalRegistrationFailure(
                    terminalFailures,
                    "source|contract"));
        }

        [Fact]
        public void OrdinaryPublisherFailureDoesNotSuppressTheNextRegistration()
        {
            var terminalFailures = new HashSet<string>(StringComparer.Ordinal);

            Assert.False(
                TerunRos2CustomPublisherHub.RecordTerminalRegistrationFailure(
                    terminalFailures,
                    "source|contract",
                    TerunRos2RegistrationError.PublisherBackendFailure));
            Assert.False(
                TerunRos2CustomPublisherHub.ShouldSuppressTerminalRegistrationFailure(
                    terminalFailures,
                    "source|contract"));
        }

        [Fact]
        public void SameSnapshotReferenceRequestsOneRebuildOnly()
        {
            var tracker = new TerunRos2CustomPublisherSessionTracker();
            var snapshot = TerunPublishSessionPolicy.Disabled(7);

            Assert.True(tracker.Observe(snapshot));
            Assert.False(tracker.Observe(snapshot));
            Assert.False(tracker.AllowsPublishing);
        }

        [Fact]
        public void NewSnapshotReferenceRequestsRebuildEvenWhenValuesMatch()
        {
            var tracker = new TerunRos2CustomPublisherSessionTracker();
            var first = TerunPublishSessionPolicy.Disabled(7);
            var replacementManagerSnapshot = TerunPublishSessionPolicy.Disabled(7);

            Assert.True(tracker.Observe(first));
            Assert.True(tracker.Observe(replacementManagerSnapshot));
            Assert.False(tracker.Observe(replacementManagerSnapshot));
            Assert.False(tracker.AllowsPublishing);
        }

        [Fact]
        public void ManagerAppearanceAndRemovalEachRequestOneRebuild()
        {
            var tracker = new TerunRos2CustomPublisherSessionTracker();
            var snapshot = TerunPublishSessionPolicy.Disabled(1);

            Assert.True(tracker.AllowsPublishing);
            Assert.False(tracker.Observe(null));
            Assert.True(tracker.Observe(snapshot));
            Assert.False(tracker.AllowsPublishing);
            Assert.False(tracker.Observe(snapshot));
            Assert.True(tracker.Observe(null));
            Assert.True(tracker.AllowsPublishing);
            Assert.False(tracker.Observe(null));
        }

        [Fact]
        public void ActiveManagerSnapshotAllowsPublishing()
        {
            var state = new TerunPublishSessionState();
            var snapshot = state.BeginIfNeeded(
                new[]
                {
                    new TerunTransportId(
                        TerunRos2TransportProvider.IdValue)
                },
                TerunEncoding.JSON,
                10f,
                TerunDeliveryPolicy.ProviderDefault);
            var tracker = new TerunRos2CustomPublisherSessionTracker();

            Assert.True(tracker.Observe(snapshot));
            Assert.True(tracker.AllowsPublishing);
        }

        [Fact]
        public void LegacyComponentNativeSwitchCannotStopTerunPublishDemand()
        {
            Assert.False(TerunRos2CustomPublisherHub.ShouldStopTerunPublishing(
                publishSessionAllows: true,
                legacyComponentNativeOutputEnabled: false,
                bridgeLifecycleIsShuttingDown: false));
            Assert.True(TerunRos2CustomPublisherHub.ShouldStopTerunPublishing(
                publishSessionAllows: false,
                legacyComponentNativeOutputEnabled: true,
                bridgeLifecycleIsShuttingDown: false));
            Assert.True(TerunRos2CustomPublisherHub.ShouldStopTerunPublishing(
                publishSessionAllows: true,
                legacyComponentNativeOutputEnabled: true,
                bridgeLifecycleIsShuttingDown: true));
        }

        [Fact]
        public void PublisherStatusCannotReportReadyBeforeObservedDemandIsBound()
        {
            var beforeScan = TerunRos2CustomPublisherHub.BuildTransportStatus(
                sessionActive: true,
                stopping: false,
                scanCompleted: false,
                observedContracts: 0,
                readyContracts: 0,
                failedContracts: 0);
            Assert.Equal(TerunTransportObservedState.Starting, beforeScan.State);
            Assert.Equal("R2FU001", beforeScan.Diagnostic?.Code);

            var missingBinding = TerunRos2CustomPublisherHub.BuildTransportStatus(
                sessionActive: true,
                stopping: false,
                scanCompleted: true,
                observedContracts: 1,
                readyContracts: 0,
                failedContracts: 0);
            Assert.Equal(TerunTransportObservedState.Starting, missingBinding.State);
            Assert.Equal(1, missingBinding.ObservedContractCount);
            Assert.Equal(0, missingBinding.ReadyContractCount);
            Assert.Equal("R2FU001", missingBinding.Diagnostic?.Code);

            var noDemand = TerunRos2CustomPublisherHub.BuildTransportStatus(
                sessionActive: true,
                stopping: false,
                scanCompleted: true,
                observedContracts: 0,
                readyContracts: 0,
                failedContracts: 0);
            Assert.Equal(TerunTransportObservedState.Ready, noDemand.State);
            Assert.Null(noDemand.Diagnostic);
        }

        [Fact]
        public void TerminalRegistrationFailuresRemainFailedAfterBindingRemoval()
        {
            Assert.Equal(
                1,
                TerunRos2CustomPublisherHub.CountObservedContracts(
                    observedContracts: 0,
                    bindingCount: 0,
                    terminalFailureCount: 1));
            Assert.Equal(
                1,
                TerunRos2CustomPublisherHub.CountFailedContracts(
                    bindingCount: 0,
                    readyContracts: 0,
                    terminalFailureCount: 1));
            Assert.Equal(
                3,
                TerunRos2CustomPublisherHub.CountFailedContracts(
                    bindingCount: 1,
                    readyContracts: 0,
                    terminalFailureCount: 2));
            Assert.Equal(
                2,
                TerunRos2CustomPublisherHub.CountFailedContracts(
                    bindingCount: 1,
                    readyContracts: 0,
                    terminalFailureCount: 1));
            var terminalFailures = new HashSet<string>(StringComparer.Ordinal)
            {
                "terminal-1",
                "terminal-2"
            };
            var bindings = new ITerunRos2CustomPublisherHostedBinding[]
            {
                new FakeHostedBinding("terminal-1", new List<string>(), throws: false),
                new FakeHostedBinding("live", new List<string>(), throws: false)
            };
            var nativeDemand = new HashSet<string>(StringComparer.Ordinal)
            {
                "live"
            };
            Assert.Equal(
                1,
                TerunRos2CustomPublisherHub.CountUnboundTerminalFailures(
                    terminalFailures,
                    bindings));
            Assert.Equal(
                1,
                TerunRos2CustomPublisherHub.CountUnobservedTerminalFailures(
                    terminalFailures,
                    bindings,
                    nativeDemand));
            var status = TerunRos2CustomPublisherHub.BuildTransportStatus(
                sessionActive: true,
                stopping: false,
                scanCompleted: true,
                observedContracts: 1,
                readyContracts: 0,
                failedContracts: 1);
            Assert.Equal(TerunTransportObservedState.Failed, status.State);
            Assert.Equal(1, status.ObservedContractCount);
            Assert.Equal(1, status.FailedContractCount);
        }

        [Fact]
        public void ScanAndCaptureStatusUsesIdentityUnionForRetainedCleanupAndSuppressedDemand()
        {
            var hub = new TerunRos2CustomPublisherHub();
            var retainedBinding = new FakeHostedBinding(
                "retained-binding",
                new List<string>(),
                throws: false,
                cleanupPending: true);
            retainedBinding.Stop();
            GetPrivateField<List<ITerunRos2CustomPublisherHostedBinding>>(hub, "_bindings")
                .Add(retainedBinding);

            var topic = new TerunTopicContract(
                "/phase181/status-union",
                "phase181.Status",
                "json",
                "phase181.Status",
                "status-union",
                TerunTopicVisibility.Exported,
                TerunTopicWriterPolicy.SingleWriter);
            var bus = new TerunTopicBus();
            const string origin = "phase181-status-union";
            Assert.True(bus.Register(topic, origin).Accepted);
            var source = new LifecyclePublisherSource(CreateStatusUnionContract(), topic, origin)
            {
                isActiveAndEnabled = true
            };
            UnityEngine.Object.RegisterForTests(source);
            var identity = source.GetInstanceID() + "|" + source.Contract.Id;
            GetPrivateField<HashSet<string>>(hub, "_terminalRegistrationFailures")
                .Add(identity);

            var previousRmw = Environment.GetEnvironmentVariable("RMW_IMPLEMENTATION");
            try
            {
                Environment.SetEnvironmentVariable(
                    "RMW_IMPLEMENTATION",
                    "rmw_fastrtps_cpp");
                TerunRos2CustomTypesupportCatalogRegistry.ResetForTests();
                TerunRos2CustomTypesupportCatalogRegistry.Register(
                    new LifecycleTypesupportCatalog());
                hub.SetProviderSessionActive(true);
                InvokeScanAndReconcile(hub, bus);

                var status = hub.CaptureTransportStatus();

                Assert.Equal(2, status.ObservedContractCount);
                Assert.Equal(0, status.ReadyContractCount);
                Assert.Equal(2, status.FailedContractCount);
                Assert.Equal(TerunTransportObservedState.Failed, status.State);
            }
            finally
            {
                TerunRos2CustomTypesupportCatalogRegistry.ResetForTests();
                UnityEngine.Object.ResetForTests();
                Environment.SetEnvironmentVariable("RMW_IMPLEMENTATION", previousRmw);
            }
        }

        [Fact]
        public void CapacityRejectedBindingDemandRemainsObservable()
        {
            var demand = new HashSet<string>(StringComparer.Ordinal);
            Assert.True(TerunRos2CustomPublisherHub.ObserveBindingDemand(
                "admitted",
                4095,
                4096,
                demand));
            Assert.False(TerunRos2CustomPublisherHub.ObserveBindingDemand(
                "capacity-rejected",
                4096,
                4096,
                demand));
            Assert.Equal(
                new[] { "admitted", "capacity-rejected" },
                demand.OrderBy(value => value, StringComparer.Ordinal));
        }

        [Fact]
        public void ScanObservesEverySourceWhenTheBindingCapacityIsExhausted()
        {
            var hub = new TerunRos2CustomPublisherHub();
            var capacity = (int)typeof(TerunRos2CustomPublisherHub)
                .GetField("MaximumBindings", BindingFlags.Static | BindingFlags.NonPublic)
                .GetRawConstantValue();
            var bindings = GetPrivateField<List<ITerunRos2CustomPublisherHostedBinding>>(hub, "_bindings");
            for (var index = 0; index < capacity; index++)
                bindings.Add(new FakeHostedBinding("bound-" + index, new List<string>(), throws: false));
            var topic = new TerunTopicContract(
                "/phase181/status-union",
                "phase181.Status",
                "json",
                "phase181.Status",
                "capacity",
                TerunTopicVisibility.Exported,
                TerunTopicWriterPolicy.SingleWriter);
            var sources = new[] { "capacity-first", "capacity-second" }
                .Select(origin => new LifecyclePublisherSource(CreateStatusUnionContract(), topic, origin)
                {
                    isActiveAndEnabled = true
                })
                .ToArray();

            try
            {
                foreach (var source in sources)
                    UnityEngine.Object.RegisterForTests(source);

                InvokeScanAndReconcile(hub, new TerunTopicBus());

                Assert.Equal(
                    sources.Select(source => source.GetInstanceID() + "|" + source.Contract.Id)
                        .OrderBy(value => value, StringComparer.Ordinal),
                    GetPrivateField<HashSet<string>>(hub, "_nativeDemand")
                        .OrderBy(value => value, StringComparer.Ordinal));
            }
            finally
            {
                UnityEngine.Object.ResetForTests();
            }
        }

        [Fact]
        public void StopAllBindingsContinuesAfterOneBindingThrows()
        {
            var stopOrder = new List<string>();
            var failures = new List<Exception>();
            var bindings = new ITerunRos2CustomPublisherHostedBinding[]
            {
                new FakeHostedBinding("first", stopOrder, throws: true),
                new FakeHostedBinding("second", stopOrder, throws: false)
            };

            TerunRos2CustomPublisherHub.StopAllBindings(bindings, failures.Add);

            Assert.Equal(new[] { "first", "second" }, stopOrder);
            Assert.Single(failures);
            Assert.Equal("first failed", failures[0].Message);
        }

        [Fact]
        public void StaleRemovalContinuesAfterFatalStopAndClearsBookkeeping()
        {
            var stopOrder = new List<string>();
            var first = new FatalHostedBinding("first", stopOrder);
            var second = new FakeHostedBinding("second", stopOrder, throws: false);
            var bindings = new List<ITerunRos2CustomPublisherHostedBinding>
            {
                first,
                second
            };
            var stale = bindings.ToArray();
            var existing = new HashSet<string>(StringComparer.Ordinal)
            {
                first.Identity,
                second.Identity
            };

            var thrown = Assert.Throws<OutOfMemoryException>(() =>
                TerunRos2CustomPublisherHub.StopStaleBindings(
                    bindings,
                    stale,
                    existing,
                    _ => { }));

            Assert.Equal("first fatal", thrown.Message);
            Assert.Equal(new[] { "first", "second" }, stopOrder);
            Assert.Empty(bindings);
            Assert.Empty(existing);
        }

        [Fact]
        public void StartupPrimarySurvivesFatalCleanupAndAllUnboundStagesRun()
        {
            var boundCleanupCalls = 0;
            var boundPrimary = new OutOfMemoryException("startup-bound-primary");
            var boundThrown = Assert.Throws<OutOfMemoryException>(() =>
                TerunRos2CustomPublisherHub.CleanupFailedStartupAndRethrow(
                    boundPrimary,
                    () =>
                    {
                        boundCleanupCalls++;
                        throw new InsufficientMemoryException("stop-secondary");
                    },
                    null,
                    null));
            Assert.Same(boundPrimary, boundThrown);
            Assert.Equal(1, boundCleanupCalls);

            var unboundEvents = new List<string>();
            var unboundPrimary = new OutOfMemoryException("startup-unbound-primary");
            var unboundThrown = Assert.Throws<OutOfMemoryException>(() =>
                TerunRos2CustomPublisherHub.CleanupFailedStartupAndRethrow(
                    unboundPrimary,
                    null,
                    () =>
                    {
                        unboundEvents.Add("end-origin");
                        throw new InsufficientMemoryException("origin-secondary");
                    },
                    () =>
                    {
                        unboundEvents.Add("release-node");
                        throw new InsufficientMemoryException("release-secondary");
                    }));

            Assert.Same(unboundPrimary, unboundThrown);
            Assert.Equal(
                new[] { "end-origin", "release-node" },
                unboundEvents);
        }

        private sealed class FakeHostedBinding : ITerunRos2CustomPublisherHostedBinding
        {
            private readonly List<string> _stopOrder;
            private readonly bool _throws;
            private readonly bool _cleanupPending;

            public FakeHostedBinding(string identity, List<string> stopOrder, bool throws, bool cleanupPending = false)
            {
                Identity = identity;
                _stopOrder = stopOrder;
                _throws = throws;
                _cleanupPending = cleanupPending;
            }

            public string Identity { get; }
            public int SourceInstanceId => 0;
            public string Topic => string.Empty;
            public bool IsStopped { get; private set; }
            public bool CleanupPending => _cleanupPending;
            public bool CleanupRetryExhausted => false;
            public bool CleanupRetryFatal => false;

            public void Stop()
            {
                _stopOrder.Add(Identity);
                IsStopped = true;
                if (_throws)
                    throw new InvalidOperationException(Identity + " failed");
            }

            public bool TryRetryCleanup() => true;
            public bool TryForceRetryCleanup() => true;
            public TerunTransportPublishResult PublishGenerated(
                ITerunGeneratedMemberAccess member,
                ulong logTimeNs)
                => TerunTransportPublishResult.Rejected("not used");
        }

        private static TerunRos2CustomPublisherContract CreateStatusUnionContract()
            => new TerunRos2CustomPublisherContract(
                "status-union-contract",
                "/phase181/status-union",
                "Phase181.StatusSource",
                "Status",
                "terun_interfaces_v1/msg/Status",
                "terun_interfaces_v1/msg/StatusEnvelope",
                "dev.terun.ros2.interfaces",
                "terun_interfaces_v1",
                1,
                "ee19613c3b34365c29ff6c7ac712768d999bd77c8d266033edf1cfac09a88e52",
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

        private static void InvokeScanAndReconcile(
            TerunRos2CustomPublisherHub hub,
            TerunTopicBus bus)
        {
            var method = typeof(TerunRos2CustomPublisherHub).GetMethod(
                "ScanAndReconcile",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(method);
            method.Invoke(
                hub,
                new object[]
                {
                    bus,
                    TerunResolvedQos.Default,
                    TerunRos2RouteEndpoint.WebSocket,
                    TerunRos2RouteEndpoint.R2fu
                });
        }

        private static T GetPrivateField<T>(object target, string name)
        {
            var field = target.GetType().GetField(
                name,
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(field);
            return (T)field.GetValue(target);
        }

        private sealed class LifecyclePublisherSource :
            UnityEngine.MonoBehaviour,
            ITerunRos2CustomPublisherSource,
            IFoxgloveLogSource,
            IFoxgloveTopicContractSource
        {
            private readonly TerunTopicContract _topic;
            private readonly string _origin;

            public LifecyclePublisherSource(
                TerunRos2CustomPublisherContract contract,
                TerunTopicContract topic,
                string origin)
            {
                Contract = contract;
                _topic = topic;
                _origin = origin;
            }

            public TerunRos2CustomPublisherContract Contract { get; }
            public int TerunRos2CustomPublisherCount => 1;
            public int FoxgloveLog_TopicCount => 1;
            public string FoxgloveLog_Origin => _origin;

            public FoxgloveLogTopicInfo FoxgloveLog_GetTopic(int index)
                => default;

            public TerunTopicContract FoxgloveLog_GetContract(int index)
                => index == 0 ? _topic : null;

            public void FoxgloveLog_Publish(
                int topicIndex,
                FoxgloveManager manager,
                ulong nowNs) { }

            public void TerunRos2RegisterCustomPublishers(
                ITerunRos2CustomPublisherRegistrar registrar)
                => registrar.Register<TestDto, TestEnvelope>(Contract, null, null);
        }

        private sealed class TestDto { }

        private sealed class TestEnvelope : ROS2.Message, IDisposable
        {
            public bool IsDisposed { get; private set; }

            public void Dispose() => IsDisposed = true;
        }

        private sealed class LifecycleTypesupportCatalog :
            ITerunRos2CustomTypesupportCatalog
        {
            public string SourcePackageId => "dev.terun.ros2.interfaces";
            public string RosPackageName => "terun_interfaces_v1";
            public int InterfaceRevision => 1;
            public string InterfaceDigest =>
                "ee19613c3b34365c29ff6c7ac712768d999bd77c8d266033edf1cfac09a88e52";
            public string BaseRuntimePackageId =>
                "dev.unity2foxglove.ros2forunity.runtime.jazzy.win64";
            public string Platform => "win64";
            public IReadOnlyList<string> SupportedRmwImplementations =>
                new[] { "rmw_fastrtps_cpp" };
            public IReadOnlyList<TerunRos2CustomTypesupportTypeMapEntry> TypeMap =>
                new[]
                {
                    new TerunRos2CustomTypesupportTypeMapEntry(
                        "terun_interfaces_v1/msg/Status",
                        "terun_interfaces_v1.msg.Status")
                };
        }

        private sealed class FatalHostedBinding : ITerunRos2CustomPublisherHostedBinding
        {
            private readonly List<string> _stopOrder;

            public FatalHostedBinding(string identity, List<string> stopOrder)
            {
                Identity = identity;
                _stopOrder = stopOrder;
            }

            public string Identity { get; }
            public int SourceInstanceId => 0;
            public string Topic => string.Empty;
            public bool IsStopped { get; private set; }
            public bool CleanupPending => false;
            public bool CleanupRetryExhausted => false;
            public bool CleanupRetryFatal => false;

            public void Stop()
            {
                _stopOrder.Add(Identity);
                IsStopped = true;
                throw new OutOfMemoryException(Identity + " fatal");
            }

            public bool TryRetryCleanup() => true;
            public bool TryForceRetryCleanup() => true;
            public TerunTransportPublishResult PublishGenerated(
                ITerunGeneratedMemberAccess member,
                ulong logTimeNs)
                => TerunTransportPublishResult.Rejected("not used");
        }
    }
}
#endif
