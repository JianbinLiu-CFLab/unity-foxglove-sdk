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
            var source = Read(repoRoot, "Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");

            // Positive endpoint checks (163-38A-1, 163-38A-2, positive 163-38A-3) migrated to CursorBridgeAndPublishPanelContractsTests.
            Check(!source.Contains("new char[maxBodyBytes + 1]", StringComparison.Ordinal),
                "163-38A-3: cursor endpoint avoids char-array request body allocation");
        }

        private static void VerifyTickCoordinator(string repoRoot)
        {
            var source = Read(repoRoot, "Packages/dev.unity2foxglove.sdk/Runtime/Core/Runtime/TickCoordinator.cs");

            Check(!source.Contains("TryConsumeReplaySceneSnapshot(out ulong timeNs, IFoxgloveClock wallClock)", StringComparison.Ordinal),
                "163-38B-2: scene snapshot consumption no longer carries an unused wall-clock parameter");
        }

        private static void VerifyExtensionTooling(string repoRoot)
        {
            // 163-38C-1 (including package.json typecheck) and 163-38C-2 migrated to CursorBridgeAndPublishPanelContractsTests.
            var readme = Read(repoRoot, "Tools/foxglove-extensions/unity-cursor-bridge/README.md");

            Check(readme.Contains("npm run typecheck", StringComparison.Ordinal)
                  && readme.Contains("Bearer-token authentication", StringComparison.Ordinal)
                  && readme.Contains("Foxglove Desktop", StringComparison.Ordinal)
                  && readme.Contains("actual cursor request", StringComparison.Ordinal),
                "163-38C-3: README documents typecheck and browser/token preflight boundary");
        }

        private static void VerifyWiring(string repoRoot)
        {
            // 163-38D-1 migrated to CursorBridgeAndPublishPanelContractsTests.
            var registry = Read(repoRoot, "Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("Ci(\"--phase163-38\",", StringComparison.Ordinal)
                && registry.Contains("Phase163_38Validation.Validate, includeInDefault: false", StringComparison.Ordinal),
                "163-38D-2: validation registry exposes --phase163-38");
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
