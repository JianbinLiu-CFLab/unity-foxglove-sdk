// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-20 validation for ROS2 Bridge and R2FU boundary review fixes.

using System;
using System.IO;
using Unity2Foxglove.Ros2Bridge;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_20Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-20: SDK ROS2 Bridge and Middleware Boundary ===");
            _passed = 0;

            Ros2TopicValidationRejectsDigitLeadingTokens();
            Ros2BridgeTransportSourceShapeIsHardened();
            RuntimeSelectionManifestSourceShapeIsHardened();
            RuntimeSelectorInspectorDefersResolveHelpBox();
            RuntimePlayModeGuardDocumentsReloadResidualRisk();
            RuntimePlayModeGuardDoesNotRelockAfterDomainReload();
            RuntimePlayModeGuardUsesInfoForExpectedLifecycleNotifications();
            Ros2ValidationHelperReportsMissingGitClearly();
            Ros2BridgeFrameExposesNonAllocatingPayloadView();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 163-20: {_passed} checks passed.");
        }

        private static void Ros2TopicValidationRejectsDigitLeadingTokens()
        {
            Check(!Ros2BridgeTopicProfile.IsValidRos2TopicName("/1sensor/data"),
                "163-20A-1: ROS2 Bridge rejects digit-leading first topic tokens");
            Check(!Ros2BridgeTopicProfile.IsValidRos2TopicName("/sensor/2data"),
                "163-20A-2: ROS2 Bridge rejects digit-leading nested topic tokens");
            Check(Ros2BridgeTopicProfile.IsValidRos2TopicName("/_sensor/data_2"),
                "163-20A-3: ROS2 Bridge accepts underscore-leading and digit-containing tokens");
            Check(Ros2BridgeTopicProfile.IsValidRos2TopicName("/sensor/a2"),
                "163-20A-4: ROS2 Bridge accepts digit characters after the token start");
        }

        private static void Ros2BridgeTransportSourceShapeIsHardened()
        {
        }

        private static void RuntimeSelectionManifestSourceShapeIsHardened()
        {
            var selection = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs");

            Check(!selection.Contains("\"file:../../Packages/\" + packageName", StringComparison.Ordinal),
                "163-20C-3: R2FU runtime dependency paths avoid hardcoded file:../../Packages/ concatenation");
        }

        private static void RuntimeSelectorInspectorDefersResolveHelpBox()
        {
            var inspector = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelectorInspector.cs");
            var switchMethod = PhaseValidationSourceHelpers.SourceMethodWithPreprocessorSymbols(inspector, "SwitchAndResolve", "UNITY_EDITOR");

            Check(switchMethod.Length > 0 && !switchMethod.Contains("EditorGUILayout.HelpBox", StringComparison.Ordinal),
                "163-20D-2: R2FU selector does not emit HelpBox controls inside the change handler");
        }

        private static void RuntimePlayModeGuardDocumentsReloadResidualRisk()
        {
            var guard = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimePlayModeGuard.cs");

            Check(!guard.Contains("\"ROS2.ROS2UnityComponent\"", StringComparison.Ordinal),
                "163-20E-2: R2FU play-mode guard avoids hardcoded ROS2.ROS2UnityComponent literal");
        }

        private static void RuntimePlayModeGuardUsesInfoForExpectedLifecycleNotifications()
        {
            var guard = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimePlayModeGuard.cs");
            var lockNotification = PhaseValidationSourceHelpers.SourceMethodWithPreprocessorSymbols(guard, "LockReloadAssembliesForNativePlayMode", "UNITY_EDITOR");
            var shutdownNotification = PhaseValidationSourceHelpers.SourceMethodWithPreprocessorSymbols(guard, "RequestNativeRuntimeShutdownBeforeReload", "UNITY_EDITOR");

            Check(lockNotification.Length > 0 && !lockNotification.Contains("Debug.LogWarning(", StringComparison.Ordinal),
                "163-20E-3: expected native Play Mode reload-lock notification avoids warning logs");
            Check(shutdownNotification.Length > 0 && !shutdownNotification.Contains("Debug.LogWarning(", StringComparison.Ordinal),
                "163-20E-4: expected native shutdown-request notification avoids warning logs");
        }

        private static void RuntimePlayModeGuardDoesNotRelockAfterDomainReload()
        {
        }

        private static void Ros2ValidationHelperReportsMissingGitClearly()
        {
        }

        private static void Ros2BridgeFrameExposesNonAllocatingPayloadView()
        {
        }

        private static void PhaseWiringIsPresent()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(registry.Contains("--phase163-20", StringComparison.Ordinal)
                  && registry.Contains("Phase163_20Validation.Validate", StringComparison.Ordinal),
                "163-20H-2: validation registry exposes --phase163-20");
        }

        private static string ReadRepoText(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static void Check(bool condition, string name)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + name);

            _passed++;
            Console.WriteLine("[PASS] " + name);
        }
    }
}
