// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase163-38 Foxglove extension cursor bridge review closure.

using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_38Validation
    {
        public static void Validate()
        {
            var repoRoot = Phase16Validation.FindRepoRoot()
                           ?? throw new DirectoryNotFoundException("Could not locate repository root.");

            VerifyCursorEndpoint(repoRoot);
            VerifyTickCoordinator(repoRoot);
            VerifyExtensionTooling(repoRoot);
            VerifyWiring(repoRoot);

            Console.WriteLine("Phase 163-38: Foxglove cursor bridge checks passed.");
        }

        private static void VerifyCursorEndpoint(string repoRoot)
        {
            // Positive endpoint checks migrated to CursorBridgeAndPublishPanelContractsTests;
            // 163-38A-3 negative check migrated to RuntimePhase138MTo163AndPhase54To70ContractsTests.
        }

        private static void VerifyTickCoordinator(string repoRoot)
        {
            // 163-38B-2 migrated to RuntimePhase138MTo163AndPhase54To70ContractsTests.
        }

        private static void VerifyExtensionTooling(string repoRoot)
        {
            // 163-38C-1 and 163-38C-2 migrated to CursorBridgeAndPublishPanelContractsTests;
            // 163-38C-3 migrated to RuntimePhase138MTo163AndPhase54To70ContractsTests.
        }

        private static void VerifyWiring(string repoRoot)
        {
            // 163-38D-1 migrated to CursorBridgeAndPublishPanelContractsTests;
            // 163-38D-2 migrated to RuntimePhase138MTo163AndPhase54To70ContractsTests.
        }

        private static string Read(string repoRoot, string relativePath)
            => File.ReadAllText(Path.Combine(repoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));

        private static void Check(bool condition, string description)
        {
            if (!condition)
                throw new Exception("[FAIL] " + description);

            Console.WriteLine("[PASS] " + description);
        }
    }
}
