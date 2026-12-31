// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun/Transport
// Purpose: Locks provider registration and fail-closed session capture.

using System;
using System.Linq;
using Unity.FoxgloveSDK.Components;
using Xunit;
using static Unity.FoxgloveSDK.UnitTests.Terun.TerunTransportProviderTests;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed class TerunTransportCaptureTests
    {
        [Fact]
        public void RegistryReRegistersTheSameProviderAfterUnregister()
        {
            var registry = new TerunTransportProviderRegistry();
            var provider = new ProbeTransportProvider("probe.alpha", TerunTransportCapabilities.Publish);

            Assert.Equal(TerunTransportRegistrationResult.Added, registry.Register(provider));
            Assert.True(registry.Unregister(provider));
            Assert.Equal(TerunTransportRegistrationResult.Added, registry.Register(provider));
            Assert.Equal(
                TerunTransportProviderResolutionState.Sole,
                registry.Resolve(provider.Id, TerunTransportCapabilities.Publish).State);
        }

        [Fact]
        public void CaptureRejectsAProviderSwappedDuringMetadataRevalidation()
        {
            var registry = new TerunTransportProviderRegistry();
            var replacement = new ProbeTransportProvider("probe.swap", TerunTransportCapabilities.Publish);
            ProbeTransportProvider original = null;
            original = new ProbeTransportProvider("probe.swap", TerunTransportCapabilities.Publish)
            {
                OnLifecycle = () =>
                {
                    registry.Unregister(original);
                    registry.Register(replacement);
                },
            };
            registry.Register(original);

            Assert.False(registry.TryCaptureSession(
                PublishSelection("probe.swap"),
                3,
                out var snapshot,
                out var failure));
            Assert.Null(snapshot);
            Assert.Equal(TerunTransportSessionCaptureFailure.Conflict, failure.Code);
            Assert.Equal(0, original.Captures);
            Assert.Equal(0, replacement.Captures);
        }

        [Fact]
        public void CaptureRejectsASessionWithForeignIdentityOrGeneration()
        {
            var registry = new TerunTransportProviderRegistry();
            var provider = new ProbeTransportProvider("probe.stale", TerunTransportCapabilities.Publish)
            {
                SessionGenerationOverride = 1,
                SessionIdOverride = "probe.other",
            };
            registry.Register(provider);

            Assert.False(registry.TryCaptureSession(
                PublishSelection("probe.stale"),
                9,
                out var snapshot,
                out var failure));
            Assert.Null(snapshot);
            Assert.Equal(TerunTransportSessionCaptureFailure.ProviderFailed, failure.Code);
            Assert.True(provider.Last.Disposed);
        }

        [Fact]
        public void CaptureDisposesEarlierSessionsWhenALaterProviderRejects()
        {
            var registry = new TerunTransportProviderRegistry();
            var first = new ProbeTransportProvider("probe.first", TerunTransportCapabilities.Publish);
            var second = new ProbeTransportProvider("probe.second", TerunTransportCapabilities.Publish) { Reject = true };
            registry.Register(first);
            registry.Register(second);

            Assert.False(registry.TryCaptureSession(
                PublishSelection("probe.first", "probe.second"),
                4,
                out var snapshot,
                out var failure));
            Assert.Null(snapshot);
            Assert.Equal(TerunTransportSessionCaptureFailure.ProviderRejected, failure.Code);
            Assert.True(first.Last.Disposed);
        }

        [Fact]
        public void CaptureContainsAThrowingProviderMetadataGetter()
        {
            var registry = new TerunTransportProviderRegistry();
            var provider = new ProbeTransportProvider("probe.hostile", TerunTransportCapabilities.Publish)
            {
                ThrowLifecycle = true,
            };
            registry.Register(provider);

            var captured = true;
            var failure = default(TerunTransportSessionCaptureError);
            var thrown = Record.Exception(() => captured = registry.TryCaptureSession(
                PublishSelection("probe.hostile"),
                5,
                out _,
                out failure));

            Assert.Null(thrown);
            Assert.False(captured);
            Assert.Equal(TerunTransportSessionCaptureFailure.ProviderFailed, failure.Code);
        }

        [Fact]
        public void ObservedStatusRejectsAForeignProviderIdentity()
        {
            var registry = new TerunTransportProviderRegistry();
            var provider = new ProbeTransportProvider("probe.status", TerunTransportCapabilities.Publish)
            {
                StatusIdOverride = "probe.impostor",
            };
            registry.Register(provider);
            Assert.True(registry.TryCaptureSession(
                PublishSelection("probe.status"),
                6,
                out var snapshot,
                out _));

            var status = snapshot.CaptureStatuses().Single();

            Assert.Equal("probe.status", status.ProviderId.Value);
            Assert.Equal(TerunTransportObservedState.Failed, status.State);
            Assert.Contains(status.Diagnostics, diagnostic => diagnostic.Code == "FOXTRANSPORT002");
        }

        [Fact]
        public void RegisteredCapabilitiesAreFrozenAtRegistration()
        {
            var registry = new TerunTransportProviderRegistry();
            var provider = new ProbeTransportProvider("probe.mutable", TerunTransportCapabilities.Publish);
            registry.Register(provider);

            provider.CapabilitiesValue = TerunTransportCapabilities.Subscribe;

            Assert.Equal(
                TerunTransportProviderResolutionState.Sole,
                registry.Resolve(provider.Id, TerunTransportCapabilities.Publish).State);
            Assert.Equal(
                TerunTransportProviderResolutionState.CapabilityMismatch,
                registry.Resolve(provider.Id, TerunTransportCapabilities.Subscribe).State);
        }

        [Fact]
        public void CapturedPublishTransportIdsRemainFrozenWithSession()
        {
            var registry = new TerunTransportProviderRegistry();
            var alpha = new FakeProvider(
                "unity2foxglove.alpha",
                TerunTransportCapabilities.Publish);
            var bravo = new FakeProvider(
                "unity2foxglove.bravo",
                TerunTransportCapabilities.Publish);
            registry.Register(alpha);
            registry.Register(bravo);
            var configuredIds = new[] { alpha.Id.Value };
            var selection = new TerunTransportSelection(
                configuredIds,
                subscriptionsEnabled: false,
                subscribeTransportId: null);

            Assert.True(registry.TryCaptureSession(
                selection,
                generation: 186,
                out var snapshot,
                out _));

            configuredIds[0] = bravo.Id.Value;
            registry.Unregister(alpha);
            Assert.Equal(
                new[] { alpha.Id.Value },
                snapshot.PublishTransportIds.Select(id => id.Value));
            Assert.Same(
                alpha.LastCapturedSession,
                snapshot.PublishTransports.Single());
            snapshot.Dispose();

            registry.Register(alpha);
            var recapturedSelection = new TerunTransportSelection(
                new[] { bravo.Id.Value },
                subscriptionsEnabled: false,
                subscribeTransportId: null);
            Assert.True(registry.TryCaptureSession(
                recapturedSelection,
                generation: 187,
                out var recaptured,
                out _));
            Assert.Equal(
                new[] { bravo.Id.Value },
                recaptured.PublishTransportIds.Select(id => id.Value));
            Assert.Same(bravo.LastCapturedSession, recaptured.PublishTransports.Single());
            Assert.NotSame(alpha.LastCapturedSession, recaptured.PublishTransports.Single());
            recaptured.Dispose();
        }

        [Fact]
        public void CaptureFailsClosedForMissingUnavailableOrCapabilityMismatch()
        {
            var registry = new TerunTransportProviderRegistry();
            var publishOnly = new FakeProvider(
                "unity2foxglove.publish-only",
                TerunTransportCapabilities.Publish);
            var unavailable = new FakeProvider(
                "unity2foxglove.unavailable",
                TerunTransportCapabilities.Publish,
                TerunTransportLifecycleState.Unavailable);
            registry.Register(publishOnly);
            registry.Register(unavailable);

            AssertCaptureFailure(
                registry,
                new TerunTransportSelection(
                    new[] { "unity2foxglove.missing" },
                    false,
                    null),
                TerunTransportSessionCaptureFailure.Missing);
            AssertCaptureFailure(
                registry,
                new TerunTransportSelection(
                    new[] { unavailable.Id.Value },
                    false,
                    null),
                TerunTransportSessionCaptureFailure.Unavailable);
            AssertCaptureFailure(
                registry,
                new TerunTransportSelection(
                    Array.Empty<string>(),
                    true,
                    publishOnly.Id.Value),
                TerunTransportSessionCaptureFailure.CapabilityMismatch);

            Assert.Equal(0, publishOnly.CaptureCount);
            Assert.Equal(0, unavailable.CaptureCount);
        }

        private static void AssertCaptureFailure(
            TerunTransportProviderRegistry registry,
            TerunTransportSelection selection,
            TerunTransportSessionCaptureFailure expected)
        {
            Assert.False(registry.TryCaptureSession(
                selection,
                generation: 1,
                out _,
                out var failure));
            Assert.Equal(expected, failure.Code);
        }

        private static TerunTransportSelection PublishSelection(params string[] ids)
            => new TerunTransportSelection(ids, false, null);
    }
}
