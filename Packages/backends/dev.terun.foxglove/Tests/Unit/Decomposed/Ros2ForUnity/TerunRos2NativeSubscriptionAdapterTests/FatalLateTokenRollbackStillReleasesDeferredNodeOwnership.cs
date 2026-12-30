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


public sealed partial class TerunRos2NativeSubscriptionAdapterTests
    {
        [Fact]
        public void FatalLateTokenRollbackStillReleasesDeferredNodeOwnership()
        {
            var events = new List<string>();
            var backend = new FakeBackend(events)
            {
                RemoveException = new OutOfMemoryException("rollback-primary")
            };
            TerunRos2SubscriptionBinding<FakeMessage> binding = null;
            backend.DuringRegister = () => binding.Stop();
            binding = CreateBinding(backend, 2, () => 2, _ => { }, _ => false);

            var thrown = Assert.Throws<OutOfMemoryException>(() => binding.TryRegister());

            Assert.Equal("rollback-primary", thrown.Message);
            Assert.Equal(
                new[] { "remove-subscription" },
                events);
            Assert.Equal(1, backend.RemoveCount);
            Assert.Equal(0, backend.ReleaseCount);

            backend.RemoveException = null;
            binding.Stop();

            Assert.Equal(
                new[] { "remove-subscription", "remove-subscription", "release-node" },
                events);
            Assert.Equal(2, backend.RemoveCount);
            Assert.Equal(1, backend.ReleaseCount);
        }

        [Fact]
        public void RecoverableNodeReleaseFailureRetainsOwnershipForRetry()
        {
            var events = new List<string>();
            var backend = new FakeBackend(events)
            {
                ReleaseException = new InvalidOperationException("release is temporarily unavailable")
            };
            var binding = CreateBinding(backend, 2, () => 2, _ => { }, _ => false);

            Assert.True(binding.TryRegister().Succeeded);
            binding.Stop();

            Assert.Equal(1, backend.ReleaseCount);
            Assert.False(((ITerunRos2DeferredCleanupStatus)binding).CleanupComplete);

            backend.ReleaseException = null;
            binding.Stop();

            Assert.Equal(2, backend.ReleaseCount);
            Assert.True(((ITerunRos2DeferredCleanupStatus)binding).CleanupComplete);
        }

        [Fact]
        public void SubscriptionHubTeardownContinuesAfterFatalHostedBinding()
        {
            var stopOrder = new List<string>();
            var bindings = new ITerunRos2SubscriptionHostedCleanup[]
            {
                new FakeHostedCleanup(
                    "first",
                    stopOrder,
                    new OutOfMemoryException("first-primary")),
                new FakeHostedCleanup("second", stopOrder, null)
            };

            var thrown = Assert.Throws<OutOfMemoryException>(() =>
                TerunRos2SubscriptionHub.StopHostedBindings(
                    bindings,
                    _ => { }));

            Assert.Equal("first-primary", thrown.Message);
            Assert.Equal(new[] { "first", "second" }, stopOrder);
        }

        [Fact]
        public void SubscriptionHubDrainsDeferredCleanupBeforeReleasingHostedBindings()
        {
            var cleanupOrder = new List<string>();
            var queue = new TerunRos2HostCleanupQueue(
                Thread.CurrentThread.ManagedThreadId);
            var binding = new FakeDeferredHostedCleanup(
                queue,
                cleanupOrder,
                dispatchCleanup: true);

            TerunRos2SubscriptionHub.StopHostedBindingsAndDrainDeferredCleanup(
                new ITerunRos2SubscriptionHostedCleanup[] { binding },
                queue,
                TimeSpan.FromSeconds(1),
                _ => { },
                out var cleanupComplete);

            Assert.True(cleanupComplete);
            Assert.Equal(new[] { "stop", "cleanup" }, cleanupOrder);
        }

        [Fact]
        public void SubscriptionHubDeferredCleanupTimeoutRemainsExplicit()
        {
            var cleanupOrder = new List<string>();
            var queue = new TerunRos2HostCleanupQueue(
                Thread.CurrentThread.ManagedThreadId);
            var binding = new FakeDeferredHostedCleanup(
                queue,
                cleanupOrder,
                dispatchCleanup: false);

            TerunRos2SubscriptionHub.StopHostedBindingsAndDrainDeferredCleanup(
                new ITerunRos2SubscriptionHostedCleanup[] { binding },
                queue,
                TimeSpan.Zero,
                _ => { },
                out var cleanupComplete);

            Assert.False(cleanupComplete);
            Assert.Equal(new[] { "stop" }, cleanupOrder);
        }

        [Fact]
        public void SubscriptionHubReleasesHostOwnershipWhenDeferredCleanupTimesOut()
        {
            var cleanupOrder = new List<string>();
            var queue = new TerunRos2HostCleanupQueue(
                Thread.CurrentThread.ManagedThreadId);
            var binding = new FakeDeferredHostedCleanup(
                queue,
                cleanupOrder,
                dispatchCleanup: false);
            var hostReleaseCount = 0;

            TerunRos2SubscriptionHub.StopHostedBindingsAndDrainDeferredCleanupThenReleaseHost(
                new ITerunRos2SubscriptionHostedCleanup[] { binding },
                queue,
                TimeSpan.Zero,
                _ => { },
                () =>
                {
                    hostReleaseCount++;
                    return true;
                },
                out var cleanupComplete);

            Assert.False(cleanupComplete);
            Assert.Equal(1, hostReleaseCount);
            Assert.Equal(new[] { "stop" }, cleanupOrder);
        }

        [Fact]
        [Trait("Phase", "184-G")]
        public void SubscriptionHubRehydratesHostCleanupQueueBeforeLifecyclePause()
        {
            var hub = new TerunRos2SubscriptionHub();
            var queueField = typeof(TerunRos2SubscriptionHub).GetField(
                "_hostCleanupQueue",
                BindingFlags.Instance | BindingFlags.NonPublic);
            var pause = typeof(TerunRos2SubscriptionHub).GetMethod(
                "PauseForLifecycleWindow",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(queueField);
            Assert.NotNull(pause);
            Assert.Null(queueField.GetValue(hub));

            var failure = Record.Exception(() => pause.Invoke(hub, null));

            Assert.Null(failure);
            var queue = Assert.IsType<TerunRos2HostCleanupQueue>(
                queueField.GetValue(hub));
            var cleanupCount = 0;
            queue.Dispatch(() => cleanupCount++);
            Assert.Equal(1, cleanupCount);
        }

        [Fact]
        public void HostCleanupQueuePostsAHostDrainIndependentOfHubUpdate()
        {
            var hostContext = new CapturingSynchronizationContext();
            var queue = new TerunRos2HostCleanupQueue(
                Thread.CurrentThread.ManagedThreadId,
                hostContext,
                _ => { });
            var cleanupCount = 0;
            var dispatchThread = new Thread(
                () => queue.Dispatch(() => cleanupCount++))
            {
                IsBackground = true
            };

            dispatchThread.Start();
            Assert.True(dispatchThread.Join(TimeSpan.FromSeconds(5)));
            Assert.Equal(0, cleanupCount);
            Assert.True(hostContext.RunOne());
            Assert.Equal(1, cleanupCount);
        }

        [Fact]
        public void StopDoesNotWaitForBlockedRegisterAndDeferredReleaseIsUnique()
        {
            using var registerEntered = new ManualResetEventSlim();
            using var releaseRegister = new ManualResetEventSlim();
            var backend = new FakeBackend
            {
                RegisterEntered = registerEntered,
                ReleaseRegister = releaseRegister
            };
            var binding = CreateBinding(backend, 2, () => 2, _ => { }, _ => false);
            TerunRos2RegistrationResult registration = default;
            var registerThread = new Thread(() => registration = binding.TryRegister()) { IsBackground = true };
            registerThread.Start();
            Assert.True(registerEntered.Wait(TimeSpan.FromSeconds(5)));

            var stopThread = new Thread(binding.Stop) { IsBackground = true };
            stopThread.Start();

            Assert.True(stopThread.Join(TimeSpan.FromSeconds(2)));
            Assert.Equal(TerunRos2SubscriptionBindingState.Stopped, binding.State);
            Assert.Equal(0, backend.ReleaseCount);
            releaseRegister.Set();
            Assert.True(registerThread.Join(TimeSpan.FromSeconds(5)));
            Assert.False(registration.Succeeded);
            Assert.Equal(TerunRos2RegistrationError.Stopped, registration.Error);
            Assert.Equal(1, backend.RemoveCount);
            Assert.Equal(1, backend.ReleaseCount);
            binding.Stop();
            Assert.Equal(1, backend.ReleaseCount);
        }

        [Fact]
        public void GenerationChangeWhileBackendRegistersRollsBackReturnedToken()
        {
            var generation = 21L;
            var backend = new FakeBackend { AfterRegister = () => generation = 22 };
            var binding = CreateBinding(backend, 21, () => generation, _ => { }, _ => false);

            var result = binding.TryRegister();

            Assert.False(result.Succeeded);
            Assert.Equal(TerunRos2RegistrationError.StaleGeneration, result.Error);
            Assert.Equal(1, backend.RemoveCount);
            Assert.NotEqual(TerunRos2SubscriptionBindingState.Ready, binding.State);
        }

        [Fact]
        public void SnapshotGenerationProviderCanReenterStopWithoutLockInversion()
        {
            var reenter = false;
            TerunRos2SubscriptionBinding<FakeMessage> binding = null;
            binding = CreateBinding(
                new FakeBackend(),
                31,
                () =>
                {
                    if (reenter)
                        binding.Stop();
                    return 31;
                },
                _ => { },
                _ => false);
            Assert.True(binding.TryRegister().Succeeded);
            reenter = true;
            var snapshotResult = true;
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try { snapshotResult = binding.TryGetSnapshot(31, out _); }
                catch (Exception exception) { failure = exception; }
            }) { IsBackground = true };
            thread.Start();

            Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
            Assert.Null(failure);
            Assert.False(snapshotResult);
            Assert.Equal(TerunRos2SubscriptionBindingState.Stopped, binding.State);
        }

        [Fact]
        public void CopyContextRentReusesWarmInstanceAndResetsInlineBudget()
        {
            var first = TerunRos2CopyContext.Rent(32);
            first.RequireBytes(12);
            first.Return();

            var second = TerunRos2CopyContext.Rent(48);

            Assert.Same(first, second);
            Assert.Equal(48, second.RemainingBytes);
            second.Return();
            var slotField = typeof(TerunRos2SubscriptionBinding<FakeMessage>)
                .GetField("_slot", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(slotField);
            Assert.Equal(typeof(object), slotField.FieldType.GetGenericArguments()[0]);
            Assert.DoesNotContain(
                typeof(TerunRos2SubscriptionBinding<FakeMessage>).GetNestedTypes(
                    System.Reflection.BindingFlags.NonPublic),
                type => type.Name.Contains("OwnedMessage", StringComparison.Ordinal));
            Assert.DoesNotContain(
                typeof(TerunRos2CopyContext).GetFields(
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic),
                field => field.FieldType == typeof(TerunRos2CopyBudget));
            Assert.Equal(
                typeof(Func<FakeMessage, object>),
                typeof(TerunRos2SubscriptionBinding<FakeMessage>)
                    .GetField("_copyBorrowed", System.Reflection.BindingFlags.Instance |
                                                   System.Reflection.BindingFlags.NonPublic)
                    ?.FieldType);
            Assert.Equal(
                typeof(Action<object>),
                typeof(TerunRos2SubscriptionBinding<FakeMessage>)
                    .GetField("_applyOwned", System.Reflection.BindingFlags.Instance |
                                                System.Reflection.BindingFlags.NonPublic)
                    ?.FieldType);
        }

        [Fact]
        public void WarmCallbackAddsNoAllocationBeyondTheRequiredOwnedGraph()
        {
            var backend = new FakeBackend();
            var owned = Message("warm");
            FakeMessage applied = null;
            var binding = CreateBinding(
                backend,
                34,
                () => 34,
                value => applied = value,
                value =>
                {
                    if (!ReferenceEquals(applied, value))
                        return false;
                    applied = null;
                    return true;
                },
                _ => owned);
            Assert.True(binding.TryRegister().Succeeded);
            using var borrowed = Message("borrowed");
            backend.Invoke(borrowed);
            Assert.True(binding.TryApplyLatest(34));
            owned = Message("measured");

            var before = GC.GetAllocatedBytesForCurrentThread();
            backend.Invoke(borrowed);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal(0, allocated);
            binding.Stop();
        }
    }

}
#endif
