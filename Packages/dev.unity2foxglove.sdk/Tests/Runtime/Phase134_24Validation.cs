// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 134-24 validation for Unity demo runtime script hardening.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase134_24Validation.
    /// </summary>
    public static class Phase134_24Validation
    {
        private const string ManualContextPath =
            "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase109Ros2ForUnityContext.cs";
        private const string Phase109SmokePath =
            "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase109Ros2ForUnityStringSmoke.cs";
        private const string Phase110BatchPath =
            "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase110StringSmokeBatchAcceptance.cs";
        private const string Phase125ManualPath =
            "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase125Ros2CdrTypedDecodeAcceptance.cs";
        private const string Phase127SmokePath =
            "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase127R2FURealProjectSmoke.cs";
        private const string FullDemoSetupPath =
            "Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs";

        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            _passed = 0;

            VerifyPhase109ContextUsesRequestedNodeName();
            VerifyPhase109EndpointCreationIsIdempotent();
            VerifyPhase110BatchAvoidsSmokePrivateFields();
            VerifyPhase125FixtureNamesAreUtcUnique();
            VerifyPhase127ReceiveCountersAreSynchronized();
            VerifyFullDemoUsesManagerFacadeAndBoundedLogging();

            Console.WriteLine($"Phase134_24Validation: PASS ({_passed} checks)");
        }

        private static void VerifyPhase109ContextUsesRequestedNodeName()
        {
            // 134-24-A4 migrated to PublisherSidecarInstallerAndDemoSampleContractsTests.
        }

        private static void VerifyPhase109EndpointCreationIsIdempotent()
        {
            // 134-24-B4 migrated to PublisherSidecarInstallerAndDemoSampleContractsTests.
        }

        private static void VerifyPhase110BatchAvoidsSmokePrivateFields()
        {
            // 134-24-C5 migrated to PublisherSidecarInstallerAndDemoSampleContractsTests.
        }

        private static void VerifyPhase125FixtureNamesAreUtcUnique()
        {
            // 134-24-D2 migrated to PublisherSidecarInstallerAndDemoSampleContractsTests.
        }

        private static void VerifyPhase127ReceiveCountersAreSynchronized()
        {
            // 134-24-E5 migrated to PublisherSidecarInstallerAndDemoSampleContractsTests.
        }

        private static void VerifyFullDemoUsesManagerFacadeAndBoundedLogging()
        {
            // 134-24-F4, F6, F7, and F8 migrated to PublisherSidecarInstallerAndDemoSampleContractsTests.
        }

        private static string ReadRepoFile(string relativePath)
        {
            var path = Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
                throw new FileNotFoundException("Missing repository file: " + relativePath, path);
            return File.ReadAllText(path);
        }

        private static string RepoRoot
            => Phase16Validation.FindRepoRoot()
               ?? throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);

        private static void Check(bool condition, string name)
        {
            if (!condition)
                throw new InvalidOperationException(name);
            _passed++;
            Console.WriteLine(name);
        }
    }
}
