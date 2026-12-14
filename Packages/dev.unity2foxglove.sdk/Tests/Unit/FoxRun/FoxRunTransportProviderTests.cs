// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/FoxRun
// Purpose: Locks the neutral, Manager-local FoxRun transport provider contract.

using System;
using System.Linq;
using System.Reflection;
using System.Text;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;

namespace Unity.FoxgloveSDK.Tests
{
    public sealed partial class FoxRunTransportProviderTests
    {
        [Fact]
        public void RegistryIsManagerLocalIdempotentAndConflictOrderIndependent()
        {
            var registryA = new FoxRunTransportProviderRegistry();
            var registryB = new FoxRunTransportProviderRegistry();
            var registryC = new FoxRunTransportProviderRegistry();
            var first = new FakeProvider(
                "unity2foxglove.shared",
                FoxRunTransportCapabilities.Publish | FoxRunTransportCapabilities.Subscribe);
            var second = new FakeProvider(
                "unity2foxglove.shared",
                FoxRunTransportCapabilities.Publish | FoxRunTransportCapabilities.Subscribe);

            Assert.Equal(FoxRunTransportRegistrationResult.Added, registryA.Register(first));
            Assert.Equal(FoxRunTransportRegistrationResult.AlreadyRegistered, registryA.Register(first));
            Assert.Equal(FoxRunTransportRegistrationResult.Conflict, registryA.Register(second));
            Assert.Equal(FoxRunTransportProviderResolutionState.Conflicted,
                registryA.Resolve(first.Id, FoxRunTransportCapabilities.Publish).State);
            Assert.Equal(FoxRunTransportRegistrationResult.Added, registryB.Register(second));
            Assert.Equal(FoxRunTransportRegistrationResult.Conflict, registryB.Register(first));
            Assert.Equal(FoxRunTransportProviderResolutionState.Conflicted,
                registryB.Resolve(first.Id, FoxRunTransportCapabilities.Publish).State);
            Assert.Equal(FoxRunTransportProviderResolutionState.Absent,
                registryC.Resolve(first.Id, FoxRunTransportCapabilities.Publish).State);

            var conflictedSelection = new FoxRunTransportSelection(
                new[] { first.Id.Value },
                subscriptionsEnabled: false,
                subscribeTransportId: null);
            Assert.False(registryA.TryCaptureSession(
                conflictedSelection,
                generation: 1,
                out _,
                out var conflictFailure));
            Assert.Equal(FoxRunTransportSessionCaptureFailure.Conflict, conflictFailure.Code);

            Assert.True(registryA.Unregister(second));
            Assert.Equal(FoxRunTransportProviderResolutionState.Sole,
                registryA.Resolve(first.Id, FoxRunTransportCapabilities.Publish).State);
            Assert.True(registryA.TryCaptureSession(
                conflictedSelection,
                generation: 2,
                out var frozen,
                out _));
            Assert.Same(first.LastCapturedSession, frozen.PublishTransports.Single());
            Assert.True(frozen.TryGetPublishTransport(first.Id, out var selected));
            Assert.Same(first.LastCapturedSession, selected);
            Assert.False(frozen.TryGetPublishTransport(
                new FoxRunTransportId("unity2foxglove.missing"),
                out _));

            Assert.True(registryA.Unregister(first));
            Assert.Equal(FoxRunTransportProviderResolutionState.Absent,
                registryA.Resolve(first.Id, FoxRunTransportCapabilities.Publish).State);
            Assert.Same(first.LastCapturedSession, frozen.PublishTransports.Single());
            frozen.Dispose();
            Assert.True(first.LastCapturedSession.Disposed);

            Assert.True(registryB.Unregister(first));
            Assert.Equal(FoxRunTransportProviderResolutionState.Sole,
                registryB.Resolve(second.Id, FoxRunTransportCapabilities.Publish).State);
        }

        [Fact]
        public void ResolveRevalidatesProviderAfterReentrantMetadataMutation()
        {
            var registry = new FoxRunTransportProviderRegistry();
            ReentrantMutationProvider provider = null;
            provider = new ReentrantMutationProvider(
                new FoxRunTransportId("phase187.h01.009"),
                () => registry.Unregister(provider));
            Assert.Equal(
                FoxRunTransportRegistrationResult.Added,
                registry.Register(provider));

            var resolution = registry.Resolve(
                provider.Id,
                FoxRunTransportCapabilities.Publish);

            Assert.Equal(
                FoxRunTransportProviderResolutionState.Conflicted,
                resolution.State);
        }

        [Fact]
        public void ManagerRejectsSuccessfulSchemaResolutionWithInvalidContribution()
        {
            var source = Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunTransportProviders.cs");
            Assert.Contains("try", source, StringComparison.Ordinal);
            Assert.Contains("string.IsNullOrWhiteSpace(contribution.StableSchemaId)", source, StringComparison.Ordinal);
            Assert.Contains("catch (Exception", source, StringComparison.Ordinal);
        }

        [Fact]
        public void ZeroPublishRoutesAndIndependentSubscriptionAreSupported()
        {
            var registry = new FoxRunTransportProviderRegistry();
            var provider = new FakeProvider(
                "unity2foxglove.subscribe",
                FoxRunTransportCapabilities.Subscribe);
            registry.Register(provider);

            var selection = new FoxRunTransportSelection(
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
            var registry = new FoxRunTransportProviderRegistry();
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
            var selection = new FoxRunTransportSelection(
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
            var request = new FoxRunOrdinaryPayloadRequest(
                "ordinary-fixture",
                "/phase186/fanout",
                "Demo.Value",
                value: 42,
                logTimeNs: 186,
                sequence: 1,
                FoxRunDeliveryPolicy.ProviderDefault);

            var result = FoxRunOrdinaryTransportFanout.Publish(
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
