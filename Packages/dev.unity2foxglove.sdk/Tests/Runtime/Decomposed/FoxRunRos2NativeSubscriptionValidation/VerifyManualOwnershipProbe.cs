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
        private static void VerifyManualOwnershipProbe()
        {
            const string probePath =
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase179Ros2OwnershipProbe.cs";
            var probe = PhaseValidationSourceHelpers.ReadRequiredRepoText(probePath);
            var observe = RequiredRos2ForUnityMethod(
                probe,
                "private void ObserveGeneratedOwnedCopy()",
                "Phase179Ros2OwnershipProbe.cs");
            var onEnable = RequiredRos2ForUnityMethod(
                probe,
                "private void OnEnable()",
                "Phase179Ros2OwnershipProbe.cs");
            var repoRoot = PhaseValidationSourceHelpers.FindRequiredRepoRoot();
            var probeMetaAbsolute = Path.Combine(
                repoRoot,
                (probePath + ".meta").Replace('/', Path.DirectorySeparatorChar));
            var probeGuid = ReadUnityAssetGuid(probeMetaAbsolute);

            Check(OccursBefore(
                      onEnable,
                      "AttachManagerSessionPolicyObserver();",
                      "#if UNITY2FOXGLOVE_ROS2_FOR_UNITY"),
                "manual ownership probe captures the immutable neutral Manager session through symmetric event observation");

            Check(OccursBefore(
                      observe,
                      "if (_burstCompletionPending)",
                      "currentFingerprint == _lastObservedFingerprint")
                  && OccursBefore(observe, "currentFingerprint == _lastObservedFingerprint", "TryParseBurstValue(")
                  && CountOccurrences(probe, "if (CanEmitMarker)") >= 6,
                "manual probe fingerprints unchanged values and stops constructing capped evidence markers");

            Check(!string.IsNullOrEmpty(probeGuid)
                  && CountUnityAssetGuidOccurrences(repoRoot, probeGuid) == 1,
                "manual ownership probe metadata keeps one unique 32-hex Unity GUID and a complete MonoImporter block");

            // Negative probe AST guards migrated to FoxRunRos2NativeSubAndCiContractsTests.
        }

        private static void VerifyInteropAcceptanceSurface()
        {
            var playerBuilder = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Unity2Foxglove/Assets/Editor/ManualAcceptance/Phase179AcceptancePlayerBuilder.cs");

            // Positive sample checks migrated to Ros2ForUnityLifecycleAndBridgeCatalogContractsTests.
            // Negative sample/builder/acceptance AST guards and README contracts migrated to FoxRunRos2NativeSubAndCiContractsTests.
            Check(OccursBefore(
                      playerBuilder,
                      "CleanupStaleSampleMetadataStaging();",
                      "Directory.CreateDirectory(stagingSampleAbsolutePath)"),
                "sample metadata generator recovers only its recognized stale staging root before retrying Unity generation");

            var repoRoot = PhaseValidationSourceHelpers.FindRequiredRepoRoot();
            var phase179AssetPaths = new[]
            {
                "Packages/dev.unity2foxglove.ros2forunity/Samples~/FoxRun ROS2 Native Subscribe",
                "Packages/dev.unity2foxglove.ros2forunity/Samples~/FoxRun ROS2 Native Subscribe/Phase179FoxRunRos2NativeSubscribe.cs",
                "Packages/dev.unity2foxglove.ros2forunity/Samples~/FoxRun ROS2 Native Subscribe/README.md",
                "Unity2Foxglove/Assets/Scenes/Phase179FoxRunRos2NativeSubscribeAcceptance.unity",
                "Unity2Foxglove/Assets/Editor/ManualAcceptance/Phase179AcceptancePlayerBuilder.cs",
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase179FoxRunRos2NativeSubscribeAcceptance.cs",
            };
            var phase179MetadataPaths = phase179AssetPaths
                .Select(path => Path.Combine(repoRoot, path.Replace('/', Path.DirectorySeparatorChar)) + ".meta")
                .ToArray();
            var phase179ScriptMetadataPaths = new[]
            {
                "Packages/dev.unity2foxglove.ros2forunity/Samples~/FoxRun ROS2 Native Subscribe/Phase179FoxRunRos2NativeSubscribe.cs.meta",
                "Unity2Foxglove/Assets/Editor/ManualAcceptance/Phase179AcceptancePlayerBuilder.cs.meta",
                "Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/FoxRun ROS2 Native Subscribe/Phase179FoxRunRos2NativeSubscribe.cs.meta",
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase179FoxRunRos2NativeSubscribeAcceptance.cs.meta",
            }
                .Select(path => Path.Combine(repoRoot, path.Replace('/', Path.DirectorySeparatorChar)))
                .ToArray();
            var phase179Guids = phase179MetadataPaths
                .Where(File.Exists)
                .Select(ReadUnityAssetGuid)
                .ToArray();
            Check(phase179Guids.Length == phase179MetadataPaths.Length
                  && phase179Guids.All(guid => !string.IsNullOrEmpty(guid))
                  && phase179Guids.Distinct(StringComparer.OrdinalIgnoreCase).Count() == phase179Guids.Length
                  && phase179Guids.All(guid => CountUnityAssetGuidOccurrences(repoRoot, guid) == 1)
                  && phase179ScriptMetadataPaths.All(HasCompleteUnityScriptMetadata),
                "Unity-generated Phase179 sample, scene, and manual-acceptance metadata use valid unique GUIDs and complete script importers");
        }
    }
}
