// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 134-25 regression coverage for experimental OpenH264 probe hardening.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase134_25Validation.
    /// </summary>
    public static class Phase134_25Validation
    {
        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 134-25: Unity Demo Experimental Editor Scripts ===");
            _passed = 0;

            VerifyProbePublisher();
            VerifyProbeSidecarOptions();

            Console.WriteLine($"Phase 134-25: {_passed} checks passed.");
        }

        private static void VerifyProbePublisher()
        {
            var source = ReadRepoText("Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbePublisher.cs");
            Check(!source.Contains("AsyncGPUReadback.WaitAllRequests()", StringComparison.Ordinal),
                "134-25A-1: experimental OpenH264 probe does not wait for global GPU readback requests");
            Check(!source.Contains("_cleanupWhenReadbacksDrain", StringComparison.Ordinal),
                "134-25A-3: experimental OpenH264 probe cleans up capture resources without readback-drain waits");
            Check(!source.Contains("new byte[width * height * 3 / 2]", StringComparison.Ordinal),
                "134-25A-5: experimental OpenH264 probe computes checked frame size before allocation");
            Check(!source.Contains("EnsureCaptureResources();", StringComparison.Ordinal),
                "134-25A-6: experimental OpenH264 probe validates dimensions before creating capture resources");
            Check(!source.Contains("ComputeY(", StringComparison.Ordinal)
                  && !source.Contains("GetVerticallyFlippedRgbIndex", StringComparison.Ordinal),
                "134-25A-7: experimental OpenH264 probe delegates RGB24-to-I420 conversion to the shared SDK converter");
        }

        private static void VerifyProbeSidecarOptions()
        {
            var source = ReadRepoText("Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbeSidecar.cs");
            Check(!source.Contains("Width * Height * 3 / 2", StringComparison.Ordinal),
                "134-25B-4: experimental OpenH264 sidecar no longer exposes unchecked int frame-size math");
        }

        private static string ReadRepoText(string relativePath)
        {
            var fullPath = Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
                throw new FileNotFoundException("Missing repository file: " + relativePath, fullPath);

            return File.ReadAllText(fullPath);
        }

        private static string RepoRoot
            => Phase16Validation.FindRepoRoot()
               ?? throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new Exception("[FAIL] " + label);

            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
