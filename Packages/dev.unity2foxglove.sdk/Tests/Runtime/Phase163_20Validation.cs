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
            // 163-20C-3 migrated to RuntimePhase16310To24McapVideoAndBuildContractsTests.
        }

        private static void RuntimeSelectorInspectorDefersResolveHelpBox()
        {
            // 163-20D-2 migrated to RuntimePhase16310To24McapVideoAndBuildContractsTests.
        }

        private static void RuntimePlayModeGuardDocumentsReloadResidualRisk()
        {
            // 163-20E-2 migrated to RuntimePhase16310To24McapVideoAndBuildContractsTests.
        }

        private static void RuntimePlayModeGuardUsesInfoForExpectedLifecycleNotifications()
        {
            // 163-20E-3 and 163-20E-4 migrated to RuntimePhase16310To24McapVideoAndBuildContractsTests.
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
            // 163-20H-2 migrated to RuntimePhase16310To24McapVideoAndBuildContractsTests.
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
