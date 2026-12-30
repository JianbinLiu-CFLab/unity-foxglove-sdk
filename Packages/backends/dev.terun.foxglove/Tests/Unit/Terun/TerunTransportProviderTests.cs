// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Locks the neutral, Manager-local Terun transport provider contract.

using System;
using System.Linq;
using System.Reflection;
using System.Text;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed partial class TerunTransportProviderTests
    {
        [Fact]
        public void RegistryIsManagerLocalIdempotentAndConflictOrderIndependent()
        {
            var registryA = new TerunTransportProviderRegistry();
            var registryB = new TerunTransportProviderRegistry();
            var registryC = new TerunTransportProviderRegistry();
            var first = new FakeProvider(
                "unity2foxglove.shared",
                TerunTransportCapabilities.Publish | TerunTransportCapabilities.Subscribe);
            var second = new FakeProvider(
                "unity2foxglove.shared",
                TerunTransportCapabilities.Publish | TerunTransportCapabilities.Subscribe);

            Assert.Equal(TerunTransportRegistrationResult.Added, registryA.Register(first));
            Assert.Equal(TerunTransportRegistrationResult.AlreadyRegistered, registryA.Register(first));
            Assert.Equal(TerunTransportRegistrationResult.Conflict, registryA.Register(second));
            Assert.Equal(TerunTransportProviderResolutionState.Conflicted,
                registryA.Resolve(first.Id, TerunTransportCapabilities.Publish).State);
            Assert.Equal(TerunTransportRegistrationResult.Added, registryB.Register(second));
            Assert.Equal(TerunTransportRegistrationResult.Conflict, registryB.Register(first));
            Assert.Equal(TerunTransportProviderResolutionState.Conflicted,
                registryB.Resolve(first.Id, TerunTransportCapabilities.Publish).State);
            Assert.Equal(TerunTransportProviderResolutionState.Absent,
                registryC.Resolve(first.Id, TerunTransportCapabilities.Publish).State);

            var conflictedSelection = new TerunTransportSelection(
                new[] { first.Id.Value },
                subscriptionsEnabled: false,
                subscribeTransportId: null);
            Assert.False(registryA.TryCaptureSession(
                conflictedSelection,
                generation: 1,
                out _,
                out var conflictFailure));
            Assert.Equal(TerunTransportSessionCaptureFailure.Conflict, conflictFailure.Code);

            Assert.True(registryA.Unregister(second));
            Assert.Equal(TerunTransportProviderResolutionState.Sole,
                registryA.Resolve(first.Id, TerunTransportCapabilities.Publish).State);
            Assert.True(registryA.TryCaptureSession(
                conflictedSelection,
                generation: 2,
                out var frozen,
                out _));
            Assert.Same(first.LastCapturedSession, frozen.PublishTransports.Single());
            Assert.True(frozen.TryGetPublishTransport(first.Id, out var selected));
            Assert.Same(first.LastCapturedSession, selected);
            Assert.False(frozen.TryGetPublishTransport(
                new TerunTransportId("unity2foxglove.missing"),
                out _));

            Assert.True(registryA.Unregister(first));
            Assert.Equal(TerunTransportProviderResolutionState.Absent,
                registryA.Resolve(first.Id, TerunTransportCapabilities.Publish).State);
            Assert.Same(first.LastCapturedSession, frozen.PublishTransports.Single());
            frozen.Dispose();
            Assert.True(first.LastCapturedSession.Disposed);

            Assert.True(registryB.Unregister(first));
            Assert.Equal(TerunTransportProviderResolutionState.Sole,
                registryB.Resolve(second.Id, TerunTransportCapabilities.Publish).State);
        }

        [Fact]
        public void ResolveRevalidatesProviderAfterReentrantMetadataMutation()
        {
            var registry = new TerunTransportProviderRegistry();
            ReentrantMutationProvider provider = null;
            provider = new ReentrantMutationProvider(
                new TerunTransportId("phase187.h01.009"),
                () => registry.Unregister(provider));
            Assert.Equal(
                TerunTransportRegistrationResult.Added,
                registry.Register(provider));

            var resolution = registry.Resolve(
                provider.Id,
                TerunTransportCapabilities.Publish);

            Assert.Equal(
                TerunTransportProviderResolutionState.Conflicted,
                resolution.State);
        }

        [Fact]
        public void ZeroPublishRoutesAndIndependentSubscriptionAreSupported()
        {
            var registry = new TerunTransportProviderRegistry();
            var provider = new FakeProvider(
                "unity2foxglove.subscribe",
                TerunTransportCapabilities.Subscribe);
            registry.Register(provider);

            var selection = new TerunTransportSelection(
                Array.Empty<string>(),
                subscriptionsEnabled: true,
                subscribeTransportId: provider.Id.Value);
            Assert.True(registry.TryCaptureSession(selection, 7, out var snapshot, out _));
            Assert.Empty(snapshot.PublishTransports);
            Assert.NotNull(snapshot.SubscribeTransport);
            Assert.Equal(7UL, snapshot.Generation);
            snapshot.Dispose();
        }

        [Fact]
        public void OrdinaryFanoutContinuesAcrossThreeProvidersWhenMiddleProviderFails()
        {
            var calls = new System.Collections.Generic.List<string>();
            var registry = new TerunTransportProviderRegistry();
            var alpha = new OrdinaryProvider(
                "unity2foxglove.alpha",
                calls,
                failPublish: false);
            var bravo = new OrdinaryProvider(
                "unity2foxglove.bravo",
                calls,
                failPublish: true);
            var charlie = new OrdinaryProvider(
                "unity2foxglove.charlie",
                calls,
                failPublish: false);
            registry.Register(charlie);
            registry.Register(bravo);
            registry.Register(alpha);
            var selection = new TerunTransportSelection(
                new[]
                {
                    charlie.Id.Value,
                    alpha.Id.Value,
                    bravo.Id.Value
                },
                subscriptionsEnabled: false,
                subscribeTransportId: null);

            Assert.True(registry.TryCaptureSession(
                selection,
                generation: 186,
                out var snapshot,
                out _));
            var request = new TerunOrdinaryPayloadRequest(
                "ordinary-fixture",
                "/phase186/fanout",
                "Demo.Value",
                value: 42,
                logTimeNs: 186,
                sequence: 1,
                TerunDeliveryPolicy.ProviderDefault);

            var result = TerunOrdinaryTransportFanout.Publish(
                snapshot.PublishTransports,
                in request);

            Assert.Equal(
                new[]
                {
                    "unity2foxglove.alpha",
                    "unity2foxglove.bravo",
                    "unity2foxglove.charlie"
                },
                calls);
            Assert.Equal(3, result.Matched);
            Assert.Equal(2, result.Accepted);
            Assert.Equal(0, result.Rejected);
            Assert.Equal(0, result.Unavailable);
            Assert.Equal(1, result.Failed);
            Assert.True(result.AnyAccepted);
            Assert.False(result.AllAccepted);
            snapshot.Dispose();
        }
    }
}
