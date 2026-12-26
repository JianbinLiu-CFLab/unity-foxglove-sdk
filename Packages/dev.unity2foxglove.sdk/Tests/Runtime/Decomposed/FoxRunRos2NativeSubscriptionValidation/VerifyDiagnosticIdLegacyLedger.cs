// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Guards the FoxRun native subscription policy and dependency boundary.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2ForUnity.Native;

namespace Unity.FoxgloveSDK.Tests
{
    internal static partial class FoxRunRos2NativeSubscriptionValidation
    {
        private static void VerifyDiagnosticIdLegacyLedger()
        {
            // Migrated to Ros2ForUnityLifecycleAndBridgeCatalogContractsTests.
        }

        private static void VerifyOptionalCompilationLanes()
        {
        }

        private static void VerifyNativeHostLifecycleBoundary()
        {
            const string nativeRoot =
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/";
            var hub = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                nativeRoot + "FoxRun/FoxRunRos2SubscriptionHub.cs");
            var binding = PhaseValidationSourceHelpers.ReadFoxRunRos2SubscriptionBindingSources();
            var backend = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                nativeRoot + "FoxRun/Ros2ForUnityFoxRunInboundBackend.cs");
            var lifecycleGate = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                nativeRoot + "Ros2ForUnityNativeBridgeLifecycleGate.cs");
            var provider = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                nativeRoot + "FoxRun/FoxRunRos2TransportProvider.cs");

            var update = RequiredRos2ForUnityMethod(hub, "private void Update()", "FoxRunRos2SubscriptionHub.cs");
            var applySessionPolicy = RequiredRos2ForUnityMethod(
                hub,
                "private void ApplySessionPolicy(FoxRunSubscriptionSessionPolicy policy)",
                "FoxRunRos2SubscriptionHub.cs");
            var ensureNode = RequiredRos2ForUnityMethod(
                hub,
                "private bool TryEnsureNodeOwner",
                "FoxRunRos2SubscriptionHub.cs");
            var scan = RequiredRos2ForUnityMethod(
                hub,
                "private void ScanAndReconcile()",
                "FoxRunRos2SubscriptionHub.cs");
            var addBinding = RequiredRos2ForUnityMethod(
                hub,
                "private void AddBinding<T>",
                "FoxRunRos2SubscriptionHub.cs");
            var nativeAdmission = RequiredRos2ForUnityMethod(
                hub,
                "internal bool CanUseNativeRuntimeNow()",
                "FoxRunRos2SubscriptionHub.cs");
            var beginShutdown = RequiredRos2ForUnityMethod(
                hub,
                "private void BeginShutdown()",
                "FoxRunRos2SubscriptionHub.cs");
            var onDisable = RequiredRos2ForUnityMethod(
                hub,
                "private void OnDisable()",
                "FoxRunRos2SubscriptionHub.cs");
            var callback = RequiredRos2ForUnityMethod(
                binding,
                "private void OnBorrowedMessage",
                "FoxRunRos2SubscriptionBinding.cs");
            var stop = RequiredRos2ForUnityMethod(
                binding,
                "private void StopCore",
                "FoxRunRos2SubscriptionBinding.cs");
            var backendRegister = RequiredRos2ForUnityMethod(
                backend,
                "public FoxRunRos2NativeBackendRegistration Register<T>",
                "Ros2ForUnityFoxRunInboundBackend.cs");
            Check(!hub.Contains(
                      "RuntimeInitializeOnLoadMethod",
                      StringComparison.Ordinal)
                  && !hub.Contains("HideAndDontSave", StringComparison.Ordinal),
                "native subscription host is Manager-local Provider-owned without a global bootstrap object");

            Check(OccursBefore(update, "_stopping", "BeginShutdown();"),
                "a transient dirty-scene lifecycle gate refreshes before permanent shutdown and pauses native bindings without orphaning the Hub");

            Check(OccursBefore(
                      scan,
                      "CanInitializeNativeRuntimeForBridge",
                      "Binding.TryRegister()")
                  && OccursBefore(
                      addBinding,
                      "CanInitializeNativeRuntimeForBridge",
                      "binding.TryRegister()")
                  && OccursBefore(
                      backendRegister,
                      "_canUseNativeRuntime()",
                      "_driver.CreateSubscription("),
                "every component lookup, R2FU readiness check, node creation, and subscription registration is lifecycle-gated");

            Check(OccursBefore(beginShutdown, "_stopping = true", "SetManager(null);")
                  && OccursBefore(beginShutdown, "SetManager(null);", "StopBindingsAndNode();")
                  && OccursBefore(onDisable, "_stopping = true", "BeginShutdown();")
                  && OccursBefore(stop, "Volatile.Write(ref _stopping, 1)", "_slot.BeginStop")
                  && OccursBefore(stop, "_slot.BeginStop", "_backend.RemoveSubscription")
                  && OccursBefore(stop, "_backend.RemoveSubscription", "_slot.Stop")
                  && OccursBefore(stop, "_slot.Stop", "ReleaseNodeIfClaimed"),
                "shutdown closes callback admission, detaches subscriptions, drains owned copies, releases the node, and unsubscribes events in order");

            Check(!addBinding.Contains("ActiveGeneration,", StringComparison.Ordinal)
                  && !nativeAdmission.Contains(
                      "FoxRunRos2SubscriptionHub",
                      StringComparison.Ordinal),
                "executor callbacks retain only binding-owned managed state and never reacquire Unity or R2FU runtime services");

            Check(!applySessionPolicy.Contains("TryEnsureNodeOwner", StringComparison.Ordinal),
                "default-native session demand is admitted for preflight while zero discovered native sources create no subscription binding");
        }

        private static void VerifyRuntimeDiagnosticsSurface()
        {
            var diagnostics = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/FoxRunRos2SubscriptionDiagnostics.cs");
            var backendBoundary = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/IFoxRunRos2NativeBackend.cs");
            var hub = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/FoxRunRos2SubscriptionHub.cs");
            var optionalInspector = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Native/FoxRunRos2SubscriptionDiagnosticsInspector.cs");
            var optionalInspectorAsmdef = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Native/Unity2Foxglove.Ros2ForUnity.Native.Editor.asmdef");
            var providerDrawer = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Native/FoxRunR2fuProviderDrawer.cs");
            var providerDrawerRegistry = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                CorePackageRoot + "/Editor/Manager/FoxRunTransportProviderDrawerRegistry.cs");
            var publishInspector = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                CorePackageRoot + "/Editor/Manager/FoxgloveManagerEditor.PublishData.cs");
            var subscribeInspector = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                CorePackageRoot + "/Editor/Manager/FoxgloveManagerEditor.SubscribeData.cs");
            var runtimeTopicsInspector = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                CorePackageRoot + "/Editor/Manager/FoxgloveManagerEditor.FoxServices.cs");
            var catalog = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                CorePackageRoot + "/Runtime/Components/FoxRun/FoxRunSubscriptionCatalog.cs");
            var runtimeTopicSummary = PhaseValidationSourceHelpers.SourceMethod(
                runtimeTopicsInspector,
                "private static void DrawFoxRunTopicSummary(FoxgloveManager manager)");

            Check(!hub.Contains("exception.Message", StringComparison.Ordinal),
                "native diagnostics publish stable non-secret error descriptions and debounce warnings by contract plus error code");

            Check(!subscribeInspector.Contains(
                      "R2fu",
                      StringComparison.OrdinalIgnoreCase),
                "the R2FU Provider drawer directly owns native diagnostics while the core Inspector remains Provider-neutral");

            Check(!runtimeTopicsInspector.Contains("ROS2", StringComparison.OrdinalIgnoreCase)
                  && !runtimeTopicsInspector.Contains("FoxRunEndpointResolver", StringComparison.Ordinal)
                  && Phase176Validation.CatalogProjectsUnambiguousWebSocketProvider()
                  && !catalog.Contains("cdr", StringComparison.OrdinalIgnoreCase),
                "core Runtime Topics and subscription catalog remain Provider-neutral while R2FU status stays in its drawer");
        }
    }
}
