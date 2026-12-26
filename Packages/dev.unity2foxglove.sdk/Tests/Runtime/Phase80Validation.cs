// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 80 validation for source-only OpenH264 encoder spike.

using System;
using System.IO;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validates the Phase 80 OpenH264 source-only spike through source
    /// and package boundary checks. The runtime test assembly intentionally
    /// does not reference UnityEngine or OpenH264.
    /// </summary>
    public static class Phase80Validation
    {
        private static int _passed;

        /// <summary>Runs all Phase 80 validation checks.</summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 80: OpenH264 Source-Only Encoder Spike ===");
            _passed = 0;

            VerifyPackageBoundaries();
            VerifyProbeSource();
            VerifyNativeHelperSource();
            VerifySpikeDocumentation();

            Console.WriteLine($"Phase 80: {_passed} checks passed.");
        }

        private static void VerifyPackageBoundaries()
        {
            var sdkPackage = ReadRepoText("Packages/dev.unity2foxglove.sdk/package.json");
            Check(!ContainsAny(sdkPackage, "openh264", "OpenH264", "Unity.WebRTC", "com.unity.webrtc"),
                "80A-2: SDK package.json has no OpenH264 or WebRTC dependency");

            // 80A-3 migrated to ReplaySchemaSidecarAndSystemInfoStructuralContractTests.OpenH264ProbeAndNativeHelperContractsHold.
            Check(!OpenH264ValidationHelpers.HasCommittedOpenH264BinaryArtifacts(),
                "80A-4: no OpenH264 binary artifacts are committed under package/assets paths");
        }

        private static void VerifyProbeSource()
        {
            var source = ReadRepoText("Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbePublisher.cs");
            Check(!string.IsNullOrEmpty(source),
                "80B-1: demo OpenH264 probe publisher exists");
            // 80B-2..7 and 80B-11 migrated to ReplaySchemaSidecarAndSystemInfoStructuralContractTests.OpenH264ProbeAndNativeHelperContractsHold.
            Check(!ContainsAny(source, "FFmpeg", "Unity.WebRTC", "RTCRtpScriptTransform"),
                "80B-12: OpenH264 probe does not depend on FFmpeg or Unity WebRTC");
        }

        private static void VerifyNativeHelperSource()
        {
            var sidecar = ReadRepoText("Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbeSidecar.cs");
            Check(!string.IsNullOrEmpty(sidecar),
                "80C-1: managed OpenH264 probe sidecar exists");
            // 80C-2..3 migrated to ReplaySchemaSidecarAndSystemInfoStructuralContractTests.OpenH264ProbeAndNativeHelperContractsHold.

            var helper = ReadRepoText("Scripts/native/openh264_probe/openh264_probe_encoder.cpp");
            Check(!string.IsNullOrEmpty(helper),
                "80C-4: native OpenH264 helper source exists");
            // 80C-5..7 migrated to ReplaySchemaSidecarAndSystemInfoStructuralContractTests.OpenH264ProbeAndNativeHelperContractsHold.

            // 80C-8 migrated to RuntimePhase76To89VideoOpenH264AndDracoDocsContractsTests.
        }

        private static void VerifySpikeDocumentation()
        {
            // 80D-1..80D-3 migrated to RuntimePhase76To89VideoOpenH264AndDracoDocsContractsTests.
        }

        private static bool ContainsAny(string text, params string[] needles)
        {
            if (string.IsNullOrEmpty(text))
                return false;

            return needles.Any(needle =>
                text.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static void Check(bool condition, string name)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + name);

            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = FindRepoRoot();
            if (root == null)
                throw new DirectoryNotFoundException("Could not find repository root.");

            var full = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full))
                throw new FileNotFoundException("Required validation fixture is missing: " + relativePath, full);

            return File.ReadAllText(full);
        }

        private static string FindRepoRoot()
            => Phase16Validation.FindRepoRoot();
    }
}
