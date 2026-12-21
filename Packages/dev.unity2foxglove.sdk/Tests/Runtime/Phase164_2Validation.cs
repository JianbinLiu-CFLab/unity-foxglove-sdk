// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase164-2 optimization regression coverage for runtime lifecycle hot paths.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase164_2Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-2 Tests ---");
            _passed = 0;

            VerifyNativeBridgeEditorWarmupStopsPollingTime();
            VerifyRegistryAndCompileEntry();

            Console.WriteLine("Phase 164-2: " + _passed + " checks passed.\n");
        }

        private static void VerifyNativeBridgeEditorWarmupStopsPollingTime()
        {
            var gate = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityNativeBridgeLifecycleGate.cs");
            Check(!gate.Contains("EditorPlayModeStableDelaySeconds", StringComparison.Ordinal)
                  && !gate.Contains("_editorEnteredPlayModeAt", StringComparison.Ordinal),
                "164-2B-1: shared lifecycle gate removes legacy warmup delay fields");
        }

        private static void VerifyRegistryAndCompileEntry()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(registry.Contains("Ci(\"--phase164-2\", \"Phase 164-2: phase164-2 optimization regression coverage for runtime lifecycle hot paths\", Phase164_2Validation.Validate", StringComparison.Ordinal),
                "164-2E-1: validation registry exposes Phase164-2");
        }

        private static string SourceMethod(string source, string signature)
        {
            var method = PhaseValidationSourceHelpers.SourceMethod(source, signature);
            if (string.IsNullOrEmpty(method))
                throw new InvalidOperationException("Missing method: " + signature);
            return method;
        }

        private static string ReadRepoText(string relativePath)
            => File.ReadAllText(RepoPath(relativePath));

        private static string RepoPath(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new DirectoryNotFoundException("Could not locate repository root.");
            return Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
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
