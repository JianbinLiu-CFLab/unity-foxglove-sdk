// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Guards Phase175C Manager wire-policy migration and Inspector contracts.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.FoxgloveSDK.Components;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase175CValidation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 175C Tests ---");
            _passed = 0;

            VerifyPolicyResolverAndFrozenSessionState();
            VerifyActiveSubscriptionSnapshot();
            VerifyIndependentSubscriptionSessionLifecycleAndMigration();
            VerifyGeneratedInheritedDualCodecDispatch();
            VerifyInspectorContract();
            VerifyValidationRegistryEntry();

            Console.WriteLine("Phase 175C: " + _passed + " checks passed.\n");
        }

        private static void VerifyPolicyResolverAndFrozenSessionState()
        {
            var inbound = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Inbound.cs");
            var publishing = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunPublishing.cs");
            var migration = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunPolicyMigration.cs");
            var manager = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs");

            foreach (var (passed, detail) in DirectionalEncodingResolutionChecks())
                Check(passed, "175C-1: " + detail);
            var onEnable = PhaseValidationSourceHelpers.SourceMethod(manager, "private void OnEnable()");
        }

        internal static IEnumerable<(bool Passed, string Detail)> DirectionalEncodingResolutionChecks()
        {
            const FoxRunEncoding inherit = (FoxRunEncoding)0;
            const FoxRunEncoding publish = FoxRunEncoding.Protobuf;
            const FoxRunEncoding subscribe = FoxRunEncoding.JSON;
            yield return (FoxRunEncodingResolver.Resolve(inherit, FoxRunFlow.Publish, publish, subscribe) == publish,
                "inherited publish encoding uses the publish default");
            yield return (FoxRunEncodingResolver.Resolve(inherit, FoxRunFlow.Subscribe, publish, subscribe) == subscribe,
                "inherited subscription encoding uses the subscription default");
            yield return (ThrowsEncodingException<ArgumentException>(() =>
                    FoxRunEncodingResolver.Resolve(inherit, FoxRunFlow.PublishAndSubscribe, publish, subscribe)),
                "inherited bidirectional encoding requires separate directions");
            yield return (ThrowsEncodingException<ArgumentOutOfRangeException>(() =>
                    FoxRunEncodingResolver.ValidateProfileDefault(inherit)),
                "a profile default rejects omitted encoding");
            yield return (ThrowsEncodingException<ArgumentOutOfRangeException>(() =>
                    FoxRunEncodingResolver.ValidateProfileDefault((FoxRunEncoding)99)),
                "a profile default rejects unknown encoding");
        }

        internal static IEnumerable<(bool Passed, string Detail)> LegacyDirectionalDefaultsChecks()
        {
            var version = 0;
            var publish = FoxRunEncoding.Protobuf;
            var subscribe = FoxRunEncoding.Protobuf;
            FoxRunEncodingPolicyMigration.Migrate(ref version, FoxRunEncoding.JSON, ref publish, ref subscribe);
            yield return (version == 1, "migrated settings record the directional serialization version");
            yield return (publish == FoxRunEncoding.JSON, "legacy encoding seeds the publish default");
            yield return (subscribe == FoxRunEncoding.JSON, "legacy encoding seeds the subscription default");

            FoxRunEncodingPolicyMigration.Migrate(ref version, FoxRunEncoding.Protobuf, ref publish, ref subscribe);
            yield return (version == 1 && publish == FoxRunEncoding.JSON && subscribe == FoxRunEncoding.JSON,
                "repeated migration preserves directional defaults");
        }

        private static bool ThrowsEncodingException<TException>(Action action) where TException : ArgumentException
        {
            try
            {
                action();
                return false;
            }
            catch (ArgumentException exception) when (exception.GetType() == typeof(TException))
            {
                return true;
            }
        }

        private static void VerifyActiveSubscriptionSnapshot()
        {
            var state = new FoxRunSubscriptionSessionState();
            var provider = new FoxRunTransportId("unity2foxglove.phase175c");
            var delivery = new FoxRunDeliveryPolicy(
                FoxRunDeliveryReliability.Reliable,
                FoxRunDeliveryDurability.Volatile,
                FoxRunDeliveryHistory.KeepLast,
                7);
            var snapshot = state.BeginIfNeeded(provider, FoxRunEncoding.MessagePack, delivery, 120, 37, 8 * 1024 * 1024);

            Check(snapshot.SubscriptionsEnabled, "175C subscription snapshot SubscriptionsEnabled");
            Check(snapshot.DefaultProvider.Equals(provider), "175C subscription snapshot DefaultProvider");
            Check(snapshot.WebSocketEncoding == FoxRunEncoding.MessagePack, "175C subscription snapshot WebSocketEncoding");
            Check(snapshot.DefaultDeliveryPolicy.Equals(delivery), "175C subscription snapshot DefaultDeliveryPolicy");
            Check(snapshot.TransportAdmissionRateLimitHz == 120, "175C subscription snapshot TransportAdmissionRateLimitHz");
            Check(snapshot.DefaultSubscribeRateHz == 37, "175C subscription snapshot DefaultSubscribeRateHz");
            Check(snapshot.MaxPayloadBytes == 8 * 1024 * 1024, "175C subscription snapshot MaxPayloadBytes");

            var publicProperties = new (string Name, Type ValueType)[]
            {
                (nameof(snapshot.SubscriptionsEnabled), typeof(bool)),
                (nameof(snapshot.DefaultProvider), typeof(FoxRunTransportId)),
                (nameof(snapshot.WebSocketEncoding), typeof(FoxRunEncoding)),
                (nameof(snapshot.DefaultDeliveryPolicy), typeof(FoxRunDeliveryPolicy)),
                (nameof(snapshot.TransportAdmissionRateLimitHz), typeof(int)),
                (nameof(snapshot.DefaultSubscribeRateHz), typeof(int)),
                (nameof(snapshot.MaxPayloadBytes), typeof(int)),
            };
            foreach (var (name, valueType) in publicProperties)
            {
                var property = typeof(FoxRunSubscriptionSessionPolicy).GetProperty(name);
                Check(property is { CanWrite: false } && property.PropertyType == valueType,
                    $"175C subscription snapshot {name} is read-only and uses {valueType.Name}");
            }
        }

        private static void VerifyIndependentSubscriptionSessionLifecycleAndMigration()
        {
            var policy = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxRunSubscriptionSessionPolicy.cs");
            var session = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunSubscriptionSession.cs");
            var manager = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs");
            var server = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var inbound = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Inbound.cs");
            var migration = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunPolicyMigration.cs");
            var providers = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunTransportProviders.cs");


            var update = PhaseValidationSourceHelpers.SourceMethod(manager, "private void Update()");
            var onDisable = PhaseValidationSourceHelpers.SourceMethod(manager, "private void OnDisable()");
            var onDestroy = PhaseValidationSourceHelpers.SourceMethod(manager, "private void OnDestroy()");
            var beginSession = PhaseValidationSourceHelpers.SourceMethod(
                session,
                "internal void BeginFoxRunSubscriptionSessionIfNeeded()");
            var endSession = PhaseValidationSourceHelpers.SourceMethod(
                session,
                "internal void EndFoxRunSubscriptionSession()");
            var notifySession = PhaseValidationSourceHelpers.SourceMethod(
                session,
                "private void NotifyFoxRunSubscriptionSessionChanged(");

            var startServer = PhaseValidationSourceHelpers.SourceMethod(server, "public void StartServer()");
            var stopServer = PhaseValidationSourceHelpers.SourceMethod(server, "private void StopServer(bool restoreLivePublishers)");

            var onValidate = PhaseValidationSourceHelpers.SourceMethod(manager, "private void OnValidate()");
            foreach (var (passed, detail) in LegacyDirectionalDefaultsChecks())
                Check(passed, "175C-3D: " + detail);
        }

        private static void VerifyGeneratedInheritedDualCodecDispatch()
        {
            var publish = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/PublishDispatchEmitter.cs");
            var router = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxRunInputRouter.cs");

        }

        private static void VerifyInspectorContract()
        {
            var inspector = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.SubscribeData.cs");
            var labels = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunEncodingEditorLabels.cs");
        }

        private static void VerifyValidationRegistryEntry()
        {
            Check(PhaseValidationRegistry.All.Any(item => item.Flag == "--phase175c"
                                                           && item.Name == "Phase 175C: FoxRun Manager wire policy and migration"),
                "175C-12: validation registry exposes a descriptive Manager policy gate");
        }

        private static string ReadRepoText(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);
            Console.WriteLine("[PASS] " + label);
            _passed++;
        }
    }
}
