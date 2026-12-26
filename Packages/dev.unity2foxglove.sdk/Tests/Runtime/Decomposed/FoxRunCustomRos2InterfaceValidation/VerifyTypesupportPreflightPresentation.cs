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
            // 181E-1 and 181E-2 migrated to CustomRos2InterfaceAndDataTransportContractsTests.
        }

        private static void VerifyEditModeCustomContractSnapshot(
            string foxRunCodeGenerator,
            string managerR2fuRuntimeInspector)
        {
            // 181F-18 migrated to CustomRos2InterfaceAndDataTransportContractsTests.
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
            // 181F-2, 181F-3, 181F-13..16, and 181F-19 migrated to CustomRos2InterfaceAndDataTransportContractsTests.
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
            // 181F-5..8 and 181F-10 migrated to CustomRos2InterfaceAndDataTransportContractsTests.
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
            // 181F-11 and 181F-12 migrated to CustomRos2InterfaceAndDataTransportContractsTests.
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
