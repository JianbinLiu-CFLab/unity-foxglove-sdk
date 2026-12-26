// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Guards Phase175C Manager wire-policy migration and Inspector contracts.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Terun;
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
            VerifyInspectorContract();
            VerifyValidationRegistryEntry();

            Console.WriteLine("Phase 175C: " + _passed + " checks passed.\n");
        }

        private static void VerifyPolicyResolverAndFrozenSessionState()
        {
            foreach (var (passed, detail) in DirectionalEncodingResolutionChecks())
                Check(passed, "175C-1: " + detail);
        }

        internal static IEnumerable<(bool Passed, string Detail)> DirectionalEncodingResolutionChecks()
        {
            const TerunEncoding inherit = (TerunEncoding)0;
            const TerunEncoding publish = TerunEncoding.Protobuf;
            const TerunEncoding subscribe = TerunEncoding.JSON;
            yield return (TerunEncodingResolver.Resolve(inherit, TerunFlow.Publish, publish, subscribe) == publish,
                "inherited publish encoding uses the publish default");
            yield return (TerunEncodingResolver.Resolve(inherit, TerunFlow.Subscribe, publish, subscribe) == subscribe,
                "inherited subscription encoding uses the subscription default");
            yield return (ThrowsEncodingException<ArgumentException>(() =>
                    TerunEncodingResolver.Resolve(inherit, TerunFlow.PublishAndSubscribe, publish, subscribe)),
                "inherited bidirectional encoding requires separate directions");
            yield return (ThrowsEncodingException<ArgumentOutOfRangeException>(() =>
                    TerunEncodingResolver.ValidateProfileDefault(inherit)),
                "a profile default rejects omitted encoding");
            yield return (ThrowsEncodingException<ArgumentOutOfRangeException>(() =>
                    TerunEncodingResolver.ValidateProfileDefault((TerunEncoding)99)),
                "a profile default rejects unknown encoding");
        }

        internal static IEnumerable<(bool Passed, string Detail)> LegacyDirectionalDefaultsChecks()
        {
            var version = 0;
            var publish = TerunEncoding.Protobuf;
            var subscribe = TerunEncoding.Protobuf;
            TerunEncodingPolicyMigration.Migrate(ref version, TerunEncoding.JSON, ref publish, ref subscribe);
            yield return (version == 1, "migrated settings record the directional serialization version");
            yield return (publish == TerunEncoding.JSON, "legacy encoding seeds the publish default");
            yield return (subscribe == TerunEncoding.JSON, "legacy encoding seeds the subscription default");

            TerunEncodingPolicyMigration.Migrate(ref version, TerunEncoding.Protobuf, ref publish, ref subscribe);
            yield return (version == 1 && publish == TerunEncoding.JSON && subscribe == TerunEncoding.JSON,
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
            var state = new TerunSubscriptionSessionState();
            var provider = new TerunTransportId("unity2foxglove.phase175c");
            var delivery = new TerunDeliveryPolicy(
                TerunDeliveryReliability.Reliable,
                TerunDeliveryDurability.Volatile,
                TerunDeliveryHistory.KeepLast,
                7);
            var snapshot = state.BeginIfNeeded(provider, TerunEncoding.MessagePack, delivery, 120, 37, 8 * 1024 * 1024);

            Check(snapshot.SubscriptionsEnabled, "175C subscription snapshot SubscriptionsEnabled");
            Check(snapshot.DefaultProvider.Equals(provider), "175C subscription snapshot DefaultProvider");
            Check(snapshot.WebSocketEncoding == TerunEncoding.MessagePack, "175C subscription snapshot WebSocketEncoding");
            Check(snapshot.DefaultDeliveryPolicy.Equals(delivery), "175C subscription snapshot DefaultDeliveryPolicy");
            Check(snapshot.TransportAdmissionRateLimitHz == 120, "175C subscription snapshot TransportAdmissionRateLimitHz");
            Check(snapshot.DefaultSubscribeRateHz == 37, "175C subscription snapshot DefaultSubscribeRateHz");
            Check(snapshot.MaxPayloadBytes == 8 * 1024 * 1024, "175C subscription snapshot MaxPayloadBytes");

            var publicProperties = new (string Name, Type ValueType)[]
            {
                (nameof(snapshot.SubscriptionsEnabled), typeof(bool)),
                (nameof(snapshot.DefaultProvider), typeof(TerunTransportId)),
                (nameof(snapshot.WebSocketEncoding), typeof(TerunEncoding)),
                (nameof(snapshot.DefaultDeliveryPolicy), typeof(TerunDeliveryPolicy)),
                (nameof(snapshot.TransportAdmissionRateLimitHz), typeof(int)),
                (nameof(snapshot.DefaultSubscribeRateHz), typeof(int)),
                (nameof(snapshot.MaxPayloadBytes), typeof(int)),
            };
            foreach (var (name, valueType) in publicProperties)
            {
                var property = typeof(TerunSubscriptionSessionPolicy).GetProperty(name);
                Check(property is { CanWrite: false } && property.PropertyType == valueType,
                    $"175C subscription snapshot {name} is read-only and uses {valueType.Name}");
            }
        }

        private static void VerifyIndependentSubscriptionSessionLifecycleAndMigration()
        {
            var policy = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Terun/TerunSubscriptionSessionPolicy.cs");
            var session = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.TerunSubscriptionSession.cs");
            var manager = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs");
            var server = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var inbound = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Inbound.cs");
            var migration = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.TerunPolicyMigration.cs");
            var providers = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.TerunTransportProviders.cs");

            Check(!policy.Contains("ulong.MaxValue ? 1UL", StringComparison.Ordinal),
                "175C-3A: subscription snapshots fail closed before generation reuse");

            Check(!session.Contains("TerunSubscriptionSessionChanged?.Invoke", StringComparison.Ordinal),
                "175C-3B: subscription lifecycle isolates transition observers");

            var stopServer = PhaseValidationSourceHelpers.SourceMethod(server, "private void StopServer(bool restoreLivePublishers)");
            Check(!stopServer.Contains("EndTerunPublishSession", StringComparison.Ordinal)
                  && !stopServer.Contains("EndTerunSubscriptionSession", StringComparison.Ordinal),
                "175C-3C: server restart preserves Manager-lifetime directional session snapshots");

            var onValidate = PhaseValidationSourceHelpers.SourceMethod(manager, "private void OnValidate()");
            Check(!inbound.Contains("public TerunEncoding DefaultTerunEncoding", StringComparison.Ordinal)
                  && !inbound.Contains("public TerunEncoding ActiveTerunDefaultWireEncoding", StringComparison.Ordinal)
                  && !inbound.Contains("public TerunEncoding ResolveTerunEncoding(TerunEncoding declaredEncoding)", StringComparison.Ordinal)
                  && !inbound.Contains("Ros2", StringComparison.Ordinal)
                  && !providers.Contains("Ros2", StringComparison.Ordinal)
                  && !onValidate.Contains("TerunEncodingPolicyMigration.Migrate", StringComparison.Ordinal)
                  && !migration.Contains("BeginTerunSubscriptionSession", StringComparison.Ordinal)
                  && !session.Contains("SerializeField", StringComparison.Ordinal),
                "175C-3D: deserialization keeps legacy directional APIs retired while Provider selection and input limits remain ROS-free");
            foreach (var (passed, detail) in LegacyDirectionalDefaultsChecks())
                Check(passed, "175C-3D: " + detail);
        }

        private static void VerifyInspectorContract()
        {
            var labels = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Shared/TerunEncodingEditorLabels.cs");
            var main = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");

            Check(!main.Contains("DrawSection(\"Publish Data\"", StringComparison.Ordinal)
                  && !main.Contains("DrawSection(\"Subscribe Data\"", StringComparison.Ordinal),
                "175C-7: retired Publish Data and Subscribe Data sections stay removed");
            Check(!labels.Contains("property.enumValueIndex", StringComparison.Ordinal)
                  && !labels.Contains("ROS2", StringComparison.Ordinal),
                "175C-8: Manager dropdown avoids enumValueIndex and ROS2 labels");
        }

        private static void VerifyValidationRegistryEntry()
        {
            Check(PhaseValidationRegistry.All.Any(item => item.Flag == "--phase175c"
                                                           && item.Name == "Phase 175C: Terun Manager wire policy and migration"),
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
