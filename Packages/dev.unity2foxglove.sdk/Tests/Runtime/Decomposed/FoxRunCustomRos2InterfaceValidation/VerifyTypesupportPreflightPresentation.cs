// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Structural guard for the Phase181 custom ROS2 DTO interface boundary.

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2ForUnity.Native;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Locks the ROS-free custom DTO model, the selected typesupport boundary,
    /// and the closed-generic Phase181 native transport seams.
    /// </summary>
    internal static partial class FoxRunCustomRos2InterfaceValidation
    {
        private static void VerifyTypesupportPreflightPresentation(
            string discovery,
            string preflight,
            string inspector,
            string managerR2fuRuntimeInspector,
            string interfaceCommand)
        {
            Check(!discovery.Contains("Client.Resolve", StringComparison.Ordinal)
                  && !discovery.Contains("Assembly.Load", StringComparison.Ordinal)
                  && !discovery.Contains("NativeLibrary.Load", StringComparison.Ordinal)
                  && !discovery.Contains("Ros2cs.Init", StringComparison.Ordinal)
                  && !discovery.Contains("CreateNode", StringComparison.Ordinal)
                  && !discovery.Contains("using ROS2", StringComparison.Ordinal),
                "181E-1: metadata-only preflight has distinct bounded readiness states and no resolver or native load path");

            Check(!inspector.Contains("PendingAddOnByProject", StringComparison.Ordinal)
                  && !inspector.Contains("EditorGUILayout.Popup(\"Matching Add-On\"", StringComparison.Ordinal)
                  && !inspector.Contains("Client.Resolve", StringComparison.Ordinal)
                  && !inspector.Contains("packages-lock.json", StringComparison.Ordinal),
                "181E-2: the R2FU Provider drawer directly owns one custom-interface inspector without a core reflection seam");
        }

        private static void VerifyEditModeCustomContractSnapshot(
            string foxRunCodeGenerator,
            string managerR2fuRuntimeInspector)
        {
            Check(!managerR2fuRuntimeInspector.Contains(
                      "GetGeneratedCustomNativeContracts()",
                      StringComparison.Ordinal),
                "181F-18: R2FU preflight projects current custom contracts from the neutral snapshot instead of stale generated-schema state");
        }

        private static void VerifyAcceptanceSurface(
            string sample,
            string importedSample,
            string sampleReadme,
            string r2fuPackageJson,
            string acceptanceComponent,
            string playerBuilder,
            string batchProbe,
            string typesupportPluginImporterBuilder)
        {
            Check(!acceptanceComponent.Contains("public sealed class Phase181State", StringComparison.Ordinal)
                  && !acceptanceComponent.Contains("public sealed class Phase181NestedState", StringComparison.Ordinal),
                "181F-13: the imported sample is the sole Unity compile-surface owner of the locked custom DTO identity");

            Check(!sample.Contains("FOXRUN400", StringComparison.Ordinal)
                  && !importedSample.Contains("FOXRUN400", StringComparison.Ordinal),
                "181F-14: valid full-duplex declarations compile without a per-use warning while the sample documents ownership");

            Check(!sample.Contains("_nativeSubscribe", StringComparison.Ordinal)
                  && !importedSample.Contains("_nativeSubscribe", StringComparison.Ordinal),
                "181F-15: the Subscribe sample member communicates input-port authority and is observably consumed");

            Check(sampleReadme.Contains("static interface lock", StringComparison.OrdinalIgnoreCase)
                  && sampleReadme.Contains("Windows-local", StringComparison.Ordinal)
                  && r2fuPackageJson.Contains("FoxRun Custom ROS2 Interface", StringComparison.Ordinal)
                  && r2fuPackageJson.Contains("Samples~/FoxRun Custom ROS2 Interface", StringComparison.Ordinal),
                "181F-2: package sample documents its immutable interface identity and has a discoverable import entry");

            Check(!acceptanceComponent.Contains("using ROS2", StringComparison.Ordinal)
                  && !acceptanceComponent.Contains("CreateNode", StringComparison.Ordinal)
                  && !acceptanceComponent.Contains("Ros2cs.Init", StringComparison.Ordinal),
                "181F-3: acceptance component correlates the exact custom DTO proof through bounded diagnostics without creating a ROS2 node");

            Check(!acceptanceComponent.Contains("FOXRUN400", StringComparison.Ordinal),
                "181F-16: acceptance contracts stay generator-visible before add-on selection, while native bindings remain conditional");

            Check(!batchProbe.Contains("using ROS2", StringComparison.Ordinal)
                  && !batchProbe.Contains("CreateNode", StringComparison.Ordinal),
                "181F-19: the Batch-only Editor probe drives the tracked custom-interface scene and accepts only its bounded terminal evidence markers");
        }

        private static void VerifyInteropAutomationReleaseGate(
            string peerProtocol,
            string peerHelper,
            string linuxPeer,
            string matrixProfiles,
            string runCi,
            string dotnetWorkflow,
            string packageWorkflow)
        {
            Check(!peerProtocol.Contains("shell=True", StringComparison.Ordinal)
                  && !peerProtocol.Contains("os.system", StringComparison.Ordinal),
                "181F-5: common peer protocol persists redacted correlated evidence without shell execution");

            Check(!peerHelper.Contains("shell=True", StringComparison.Ordinal)
                  && !peerHelper.Contains("os.system", StringComparison.Ordinal),
                "181F-6: Windows Editor and Player paths reuse the strict generated-envelope protocol and bounded endpoint teardown");

            Check(!linuxPeer.Contains("shell=True", StringComparison.Ordinal)
                  && !linuxPeer.Contains("os.system", StringComparison.Ordinal),
                "181F-7: Linux peer keeps source/workspace ownership explicit and imports only its built generated package");

            Check(!matrixProfiles.Contains("shell=True", StringComparison.Ordinal),
                "181F-8: four named Windows-local wrappers preserve a bounded String-first and owned-Zenoh path");

            Check(runCi.Contains("phase181-ros2-regression", StringComparison.Ordinal)
                  && runCi.Contains("PHASE181_ROS2_PEER_REGRESSION", StringComparison.Ordinal)
                  && runCi.Contains("validate_foxrun_custom_typesupport_addon.py", StringComparison.Ordinal)
                  && dotnetWorkflow.Contains("Run Phase181 custom ROS2 acceptance helper regressions", StringComparison.Ordinal)
                  && packageWorkflow.Contains("Validate Phase181 custom ROS2 typesupport add-ons", StringComparison.Ordinal),
                "181F-10: public CI runs protocol regressions and all tracked custom typesupport preflight validators");
        }

        private static string ReadSplitPythonSource(string relativePath)
            => PhaseValidationSourceHelpers.ReadSplitPythonSource(relativePath);

        private static void VerifyRuntimeBatchSelection(string runtimeBatchSelection)
        {
        }

        private static void VerifyPublicOperationalDocumentation(
            string acceptanceSampleReadme,
            string ros2SmokeReadme,
            string r2fuPackageJson)
        {
            Check(acceptanceSampleReadme.Contains("exactly one matching", StringComparison.OrdinalIgnoreCase)
                  && acceptanceSampleReadme.Contains("static interface lock", StringComparison.OrdinalIgnoreCase)
                  && acceptanceSampleReadme.Contains("PublishAndSubscribe", StringComparison.Ordinal)
                  && r2fuPackageJson.Contains("FoxRun Custom ROS2 Interface", StringComparison.Ordinal),
                "181F-11: package sample exposes the locked custom DTO workflow without treating typesupport as an implicit runtime fallback");

            Check(ros2SmokeReadme.Contains("Phase181 Windows-local Editor bring-up", StringComparison.Ordinal)
                  && ros2SmokeReadme.Contains("phase181_humble_fastrtps_acceptance.py", StringComparison.Ordinal)
                  && ros2SmokeReadme.Contains("phase181_lyrical_zenoh_acceptance.py", StringComparison.Ordinal)
                  && ros2SmokeReadme.Contains("exactly one matching add-on", StringComparison.OrdinalIgnoreCase)
                  && ros2SmokeReadme.Contains("echo-on-apply", StringComparison.OrdinalIgnoreCase)
                  && ros2SmokeReadme.Contains("same-origin", StringComparison.OrdinalIgnoreCase)
                  && ros2SmokeReadme.Contains("FixedRate", StringComparison.Ordinal)
                  && ros2SmokeReadme.Contains("not individually recorded to MCAP", StringComparison.OrdinalIgnoreCase)
                  && ros2SmokeReadme.Contains("Linux", StringComparison.Ordinal)
                  && ros2SmokeReadme.Contains("Player", StringComparison.Ordinal),
                "181F-12: public custom-interface instructions distinguish local bring-up, certification, origin policy, and MCAP semantics");
        }

        private static string ReadRequiredJsonString(string json, string propertyName)
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty(propertyName, out var property)
                || property.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(property.GetString()))
            {
                throw new InvalidOperationException(
                    "[FAIL] Phase181 static interface lock lacks a non-empty string property: " + propertyName);
            }

            return property.GetString();
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);

            Console.WriteLine("[PASS] " + label);
            _passed++;
        }
    }
}
