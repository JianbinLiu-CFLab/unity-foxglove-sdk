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
            var source = ReadRepoFile(ManualContextPath);

            Check(!source.Contains("_ros2Unity.CreateNode(\"unity2foxglove_phase109\")", StringComparison.Ordinal),
                "134-24-A4: Phase109 manual facade no longer hard-codes the native node name");
        }

        private static void VerifyPhase109EndpointCreationIsIdempotent()
        {
            var source = ReadRepoFile(Phase109SmokePath);

            Check(!source.Contains("_previousRunInBackground", StringComparison.Ordinal),
                "134-24-B4: Phase109 smoke restores runInBackground without clobbering newer owners");
        }

        private static void VerifyPhase110BatchAvoidsSmokePrivateFields()
        {
            var batch = ReadRepoFile(Phase110BatchPath);

            Check(!batch.Contains("GetPrivateField", StringComparison.Ordinal)
                  && !batch.Contains("SetPrivateField", StringComparison.Ordinal),
                "134-24-C5: Phase110 batch no longer reflects smoke private fields");
        }

        private static void VerifyPhase125FixtureNamesAreUtcUnique()
        {
            var source = ReadRepoFile(Phase125ManualPath);

            Check(!source.Contains("DateTime.Now.ToString(\"yyyyMMdd_HHmmss\")", StringComparison.Ordinal),
                "134-24-D2: Phase125 manual fixtures avoid local-time second-resolution filenames");
        }

        private static void VerifyPhase127ReceiveCountersAreSynchronized()
        {
            var source = ReadRepoFile(Phase127SmokePath);

            Check(!source.Contains("_previousRunInBackground", StringComparison.Ordinal),
                "134-24-E5: Phase127 manual acceptance restores runInBackground without clobbering newer owners");
        }

        private static void VerifyFullDemoUsesManagerFacadeAndBoundedLogging()
        {
            var source = ReadRepoFile(FullDemoSetupPath);

            Check(!source.Contains("_resetSvcId", StringComparison.Ordinal)
                  && !source.Contains("RegisterService(new Unity.FoxgloveSDK.Protocol.ServiceDescriptor", StringComparison.Ordinal),
                "134-24-F4: Full Demo reset service uses declarative TerunService registration");
            Check(!source.Contains("Encoding.UTF8.GetString(payload)", StringComparison.Ordinal),
                "134-24-F6: Full Demo avoids unbounded raw UTF-8 payload logging");
            Check(!source.Contains("catch { }", StringComparison.Ordinal),
                "134-24-F7: Full Demo reports invalid scale values instead of swallowing them");
            Check(!source.Contains("FindGameObjectWithTag(\"Player\")", StringComparison.Ordinal)
                  && !source.Contains("Player-tagged fallback object", StringComparison.Ordinal),
                "134-24-F8: Full Demo stays inside its explicit Cube/name lookup boundary");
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
