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
            var diagnostics = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/FoxRunRos2SubscriptionDiagnostics.cs");
            var slot = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/FoxRunRos2OwnedLatestSlot.cs");
            var armBurst = RequiredRos2ForUnityMethod(
                probe,
                "public void ArmBurstAttempt()",
                "Phase179Ros2OwnershipProbe.cs");
            var emitBurst = RequiredRos2ForUnityMethod(
                probe,
                "private void TryEmitBurstLatestMarker",
                "Phase179Ros2OwnershipProbe.cs");
            var observe = RequiredRos2ForUnityMethod(
                probe,
                "private void ObserveGeneratedOwnedCopy()",
                "Phase179Ros2OwnershipProbe.cs");
            var attachSessionObserver = RequiredRos2ForUnityMethod(
                probe,
                "private void AttachManagerSessionPolicyObserver()",
                "Phase179Ros2OwnershipProbe.cs");
            var detachSessionObserver = RequiredRos2ForUnityMethod(
                probe,
                "private void DetachManagerSessionPolicyObserver()",
                "Phase179Ros2OwnershipProbe.cs");
            var captureSessionPolicy = RequiredRos2ForUnityMethod(
                probe,
                "private void CaptureManagerSessionPolicy(",
                "Phase179Ros2OwnershipProbe.cs");
            var onEnable = RequiredRos2ForUnityMethod(
                probe,
                "private void OnEnable()",
                "Phase179Ros2OwnershipProbe.cs");
            var onDisable = RequiredRos2ForUnityMethod(
                probe,
                "private void OnDisable()",
                "Phase179Ros2OwnershipProbe.cs");
            var repoRoot = PhaseValidationSourceHelpers.FindRequiredRepoRoot();
            var probeMetaAbsolute = Path.Combine(
                repoRoot,
                (probePath + ".meta").Replace('/', Path.DirectorySeparatorChar));
            var probeGuid = ReadUnityAssetGuid(probeMetaAbsolute);

            Check(OccursBefore(
                      onEnable,
                      "AttachManagerSessionPolicyObserver();",
                      "#if UNITY2FOXGLOVE_ROS2_FOR_UNITY")
                  && !attachSessionObserver.Contains("Find", StringComparison.Ordinal)
                  && !captureSessionPolicy.Contains("Create", StringComparison.Ordinal)
                  && !captureSessionPolicy.Contains("Selector", StringComparison.Ordinal),
                "manual ownership probe captures the immutable neutral Manager session through symmetric event observation only");

            Check(!emitBurst.Contains("TryGetAttempt", StringComparison.Ordinal)
                  && !emitBurst.Contains("EndAttempt", StringComparison.Ordinal)
                  && !probe.Contains("Burst Baseline", StringComparison.Ordinal)
                  && !probe.Contains("_burstBaseline", StringComparison.Ordinal)
                  && !probe.Contains("HasPositiveBurstProgressFrom", StringComparison.Ordinal)
                  && !probe.Contains("receivedDelta=", StringComparison.Ordinal)
                  && !probe.Contains("inferredReplaced", StringComparison.OrdinalIgnoreCase),
                "manual burst acceptance arms an idle epoch and requires exact one-apply latest-wins accounting for the matching token");

            Check(!probe.Contains("_lastObservedValue", StringComparison.Ordinal)
                  && !probe.Contains("_pendingNextFrameValue", StringComparison.Ordinal)
                  && OccursBefore(
                      observe,
                      "if (_burstCompletionPending)",
                      "currentFingerprint == _lastObservedFingerprint")
                  && OccursBefore(observe, "currentFingerprint == _lastObservedFingerprint", "TryParseBurstValue(")
                  && CountOccurrences(probe, "if (CanEmitMarker)") >= 6,
                "manual probe retains only bounded Inspector strings, fingerprints unchanged values, and stops constructing capped evidence markers");

            Check(!string.IsNullOrEmpty(probeGuid)
                  && CountUnityAssetGuidOccurrences(repoRoot, probeGuid) == 1,
                "manual ownership probe metadata keeps one unique 32-hex Unity GUID and a complete MonoImporter block");

            Check(!probe.Contains("CreateSubscription", StringComparison.Ordinal)
                  && !probe.Contains("CreateNode", StringComparison.Ordinal)
                  && !probe.Contains("ROS2Node", StringComparison.Ordinal)
                  && !probe.Contains("ISubscription", StringComparison.Ordinal)
                  && !probe.Contains("OnRos2", StringComparison.Ordinal)
                  && !probe.Contains("rawCallback", StringComparison.OrdinalIgnoreCase)
                  && !probe.Contains("Debug.Log(inbound", StringComparison.Ordinal),
                "manual ownership probe uses only the generated host and bounds diagnostics without retaining callback objects");
        }

        private static void VerifyInteropAcceptanceSurface()
        {
            var sample = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Packages/dev.unity2foxglove.ros2forunity/Samples~/FoxRun ROS2 Native Subscribe/Phase179FoxRunRos2NativeSubscribe.cs");
            var sampleReadme = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Packages/dev.unity2foxglove.ros2forunity/Samples~/FoxRun ROS2 Native Subscribe/README.md");
            var importedSampleReadme = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/FoxRun ROS2 Native Subscribe/README.md");
            var packageReadme = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Packages/dev.unity2foxglove.ros2forunity/README.md");
            var packageJson = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Packages/dev.unity2foxglove.ros2forunity/package.json");
            var acceptance = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase179FoxRunRos2NativeSubscribeAcceptance.cs");
            var playerBuilder = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Unity2Foxglove/Assets/Editor/ManualAcceptance/Phase179AcceptancePlayerBuilder.cs");

            Check(sample.Contains("std_msgs.msg.String", StringComparison.Ordinal)
                  && sample.Contains("geometry_msgs.msg.Twist", StringComparison.Ordinal)
                  && sample.Contains("sensor_msgs.msg.Joy", StringComparison.Ordinal)
                  && sample.Contains("sensor_msgs.msg.Imu", StringComparison.Ordinal)
                  && CountOccurrences(
                      sample,
                      "FoxRunRos2TransportProvider.IdValue") == 4
                  && !sample.Contains("FoxRunEndpoint", StringComparison.Ordinal)
                  && sample.Contains("#if UNITY2FOXGLOVE_ROS2_FOR_UNITY", StringComparison.Ordinal)
                  && sample.Contains("CopyBounded", StringComparison.Ordinal)
                  && packageJson.Contains("FoxRun ROS2 Native Subscribe", StringComparison.Ordinal),
                "public sample exposes four explicit R2FU typed Subscribe contracts with bounded Inspector copies");

            Check(sampleReadme.Contains("phase179_humble_fastrtps_acceptance.py", StringComparison.Ordinal)
                  && sampleReadme.Contains("phase179_jazzy_fastrtps_acceptance.py", StringComparison.Ordinal)
                  && sampleReadme.Contains("phase179_lyrical_fastrtps_acceptance.py", StringComparison.Ordinal)
                  && sampleReadme.Contains("phase179_lyrical_zenoh_acceptance.py", StringComparison.Ordinal)
                  && sampleReadme.Contains("ros2-windows/ros2_<distro>", StringComparison.Ordinal)
                  && sampleReadme.Contains("PEER_PUBLISH_COMPLETE_UNITY_PROOF_PENDING", StringComparison.Ordinal)
                  && sampleReadme.Contains("ZENOH_SESSION_CONFIG_URI", StringComparison.Ordinal)
                  && sampleReadme.Contains("first `Ok()`", StringComparison.Ordinal)
                  && importedSampleReadme.Contains("phase179_humble_fastrtps_acceptance.py", StringComparison.Ordinal)
                  && importedSampleReadme.Contains("phase179_jazzy_fastrtps_acceptance.py", StringComparison.Ordinal)
                  && importedSampleReadme.Contains("phase179_lyrical_fastrtps_acceptance.py", StringComparison.Ordinal)
                  && importedSampleReadme.Contains("phase179_lyrical_zenoh_acceptance.py", StringComparison.Ordinal)
                  && importedSampleReadme.Contains("ros2-windows/ros2_<distro>", StringComparison.Ordinal)
                  && importedSampleReadme.Contains("PEER_PUBLISH_COMPLETE_UNITY_PROOF_PENDING", StringComparison.Ordinal)
                  && importedSampleReadme.Contains("ZENOH_SESSION_CONFIG_URI", StringComparison.Ordinal)
                  && importedSampleReadme.Contains("first `Ok()`", StringComparison.Ordinal),
                "source and imported native-subscribe samples document the four named Linux interop profiles, pending half-evidence, repo-local Windows CLI, and Zenoh first-initialization boundary");

            Check(OccursBefore(
                      playerBuilder,
                      "CleanupStaleSampleMetadataStaging();",
                      "Directory.CreateDirectory(stagingSampleAbsolutePath)"),
                "sample metadata generator recovers only its recognized stale staging root before retrying Unity generation");

            Check(!playerBuilder.Contains("AssetDatabase.ImportAsset(assetPath", StringComparison.Ordinal),
                "sample metadata generator stages source files under Assets so Unity generates sidecars before package copy-back");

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

            Check(!acceptance.Contains("CreateSubscription", StringComparison.Ordinal)
                  && !acceptance.Contains("CreateNode", StringComparison.Ordinal),
                "acceptance receiver emits bounded redacted correlation markers, uses a new READY token for each activation, carries a current peer token to tokenless Twist evidence, preserves a terminal latest-wins burst value, and auto-quits only from its main-thread surface");

            Check(!playerBuilder.Contains(
                      "SceneManager.SetActiveScene(acceptanceScene)",
                      StringComparison.Ordinal),
                "tracked scene builder fails closed, obtains Unity-generated sample metadata, verifies the actual acceptance scene, records one resolved runtime, and keeps Player output under repository build paths");

            Check(sampleReadme.Contains("FOXR2F007", StringComparison.Ordinal)
                  && sampleReadme.Contains("Foxglove Desktop is unrelated", StringComparison.Ordinal)
                  && sampleReadme.Contains(
                      "Generated custom DTO native Publish, Subscribe, and diagnostic full duplex",
                      StringComparison.Ordinal)
                  && sampleReadme.Contains("Subscribe-only `FoxRunStream<T>`", StringComparison.Ordinal)
                  && sampleReadme.Contains("4 MiB", StringComparison.Ordinal)
                  && sampleReadme.Contains("1 KiB", StringComparison.Ordinal)
                  && sampleReadme.Contains("CopyFailed", StringComparison.Ordinal)
                  && packageReadme.Contains("WindowsStandalone64", StringComparison.Ordinal)
                  && packageReadme.Contains("ROS domain IDs are discovery isolation, not authentication", StringComparison.Ordinal)
                  && packageReadme.Contains("FOXR2F007", StringComparison.Ordinal)
                  && packageReadme.Contains("4 MiB", StringComparison.Ordinal)
                  && packageReadme.Contains("CopyFailed", StringComparison.Ordinal),
                "public native-subscribe documentation states assembly, transport, copy-budget, security, Player, custom-message, and stream boundaries");
        }
    }
}
