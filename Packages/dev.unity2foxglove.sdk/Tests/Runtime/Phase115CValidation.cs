// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 115C schema evidence hardening validation.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Util;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase115CValidation.
    /// </summary>
    public static class Phase115CValidation
    {
        private const string ExpectedGlobalFixtureHash = "1f649388de6fd74a3fd3edf52d16e1afd9ca4566231e9f3c1fea755d1e6441ec";
        private const string SdkFixtureHash = "0000000000000000000000000000000000000000000000000000000000000000";
        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 115C: Schema Evidence Hardening ===");
            _passed = 0;

            VerifySidecarSafety();
            VerifyCanonicalAndWriterHardening();
            VerifyDebugOverlayNoThrowBoundary();
            VerifyProviderRegistryBoundary();
            VerifyInspectorAndSettingsSyncSource();

            Console.WriteLine($"Phase 115C: {_passed} checks passed.");
        }

        private static void VerifySidecarSafety()
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "unity2foxglove-phase115c-" + Guid.NewGuid().ToString("N"));
            var currentRoot = Path.Combine(tempRoot, "Generated");
            var mcapPath = Path.Combine(tempRoot, "recording_20260521_190000.mcap");
            var sidecarRoot = Path.ChangeExtension(mcapPath, ".schema");

            try
            {
                Directory.CreateDirectory(tempRoot);
                CreateIncompleteEvidenceFixture(currentRoot);
                var strict = SchemaEvidenceSidecarWriter.StageSidecar(
                    mcapPath,
                    currentRoot,
                    SchemaIdentityMode.Strict,
                    requireComplete: true);

                Check(!strict.Success
                      && !Directory.Exists(sidecarRoot)
                      && !Directory.EnumerateDirectories(tempRoot, "*.tmp-*").Any(),
                    "115C-A1: Strict incomplete evidence leaves no target or staged sidecar");

                Directory.CreateDirectory(sidecarRoot);
                var sentinel = Path.Combine(sidecarRoot, "sentinel.txt");
                File.WriteAllText(sentinel, "previous sidecar", Encoding.UTF8);

                var failedReplacement = SchemaEvidenceSidecarWriter.StageSidecar(
                    mcapPath,
                    currentRoot,
                    SchemaIdentityMode.Strict,
                    requireComplete: true);

                Check(!failedReplacement.Success
                      && File.Exists(sentinel)
                      && File.ReadAllText(sentinel, Encoding.UTF8) == "previous sidecar",
                    "115C-A2: failed sidecar replacement preserves an existing sidecar");

                CreateCompleteEvidenceFixture(currentRoot);
                var staged = SchemaEvidenceSidecarWriter.StageSidecar(
                    mcapPath,
                    currentRoot,
                    SchemaIdentityMode.Warn,
                    requireComplete: false);
                Check(staged.Success
                      && Directory.Exists(staged.TemporaryDirectory)
                      && File.Exists(sentinel),
                    "115C-A3: successful sidecar staging does not replace target before publish");

                Check(SchemaEvidenceSidecarWriter.PublishStagedSidecar(staged, out _)
                      && File.Exists(Path.Combine(sidecarRoot, "schema-evidence.json"))
                      && !File.Exists(sentinel),
                    "115C-A4: staged sidecar publishes into final location after explicit commit");

                // 115C-A5 migrated to CameraWirePolicyMsgPackAndManifestContractsTests.
            }
            finally
            {
                TryDeleteDirectory(tempRoot);
            }
        }

        private static void VerifyCanonicalAndWriterHardening()
        {
            // 115C-B1 migrated to CameraWirePolicyMsgPackAndManifestContractsTests.
            var manifest = FoxRunManifestBuilder.Build(Phase115BFixtureMembers());
            Check(manifest.GlobalManifestHash == ExpectedGlobalFixtureHash,
                "115C-B2: updated FoxRun fixture hash reflects G9 canonical text");
        }

        private static void VerifyDebugOverlayNoThrowBoundary()
        {
            Check(!FoxgloveDebugOverlayEnvelope.TryCreateValue(
                    "/debug/hostile",
                    "phase115c",
                    "bad",
                    new HostileObject(),
                    null,
                    out _),
                "115C-D1: debug overlay rejects arbitrary custom reference values");

            var throwingEnumerableAccepted = false;
            var throwingEnumerableThrew = Throws(() => throwingEnumerableAccepted = FoxgloveDebugOverlayEnvelope.TryCreateValue(
                "/debug/hostile",
                "phase115c",
                "bad",
                new ThrowingEnumerable(),
                null,
                out _));
            Check(!throwingEnumerableThrew && !throwingEnumerableAccepted,
                "115C-D2: debug overlay validation returns false instead of throwing for hostile enumerables");

            // 115C-D3 migrated to CameraWirePolicyMsgPackAndManifestContractsTests.
        }

        private static void VerifyProviderRegistryBoundary()
        {
            // 115C-E1 migrated to CameraWirePolicyMsgPackAndManifestContractsTests.
        }

        private static void VerifyInspectorAndSettingsSyncSource()
        {
            // 115C-F1 and 115C-F5 migrated to CameraWirePolicyMsgPackAndManifestContractsTests.
        }

        private static IReadOnlyList<FoxRunManifestMember> Phase115BFixtureMembers()
        {
            return new[]
            {
                new FoxRunManifestMember(
                    "Demo",
                    "RobotState",
                    "_batteryLevel",
                    "field",
                    "System.Single",
                    true,
                    false,
                    "",
                    "/phase112/battery",
                    10f,
                    "",
                    1,
                    0.001f)
            };
        }

        private static void CreateIncompleteEvidenceFixture(string currentRoot)
        {
            var foxRun = Path.Combine(currentRoot, "FoxRun");
            Directory.CreateDirectory(foxRun);
            File.WriteAllText(Path.Combine(foxRun, "foxrun.manifest.json"), "{}", Encoding.UTF8);
            File.WriteAllText(Path.Combine(foxRun, "foxrun.manifest.hash"), ExpectedGlobalFixtureHash + "\n", Encoding.UTF8);
        }

        private static void CreateCompleteEvidenceFixture(string currentRoot)
        {
            CreateIncompleteEvidenceFixture(currentRoot);
            var foxRun = Path.Combine(currentRoot, "FoxRun");
            File.WriteAllText(Path.Combine(foxRun, "foxrun.manifest.report.json"), "{}", Encoding.UTF8);
            File.WriteAllText(Path.Combine(foxRun, "FoxRunSchemaInfo.g.cs"), "// schema info\n", Encoding.UTF8);

            var aggregate = Path.Combine(currentRoot, "Unity2Foxglove");
            Directory.CreateDirectory(aggregate);
            File.WriteAllText(Path.Combine(aggregate, "unity2foxglove.schema-manifest.json"), "{}", Encoding.UTF8);
            File.WriteAllText(Path.Combine(aggregate, "unity2foxglove.schema-manifest.hash"), SdkFixtureHash + "\n", Encoding.UTF8);
            File.WriteAllText(Path.Combine(aggregate, "unity2foxglove.schema-manifest.report.json"), "{}", Encoding.UTF8);
        }

        private static bool Throws(Action action)
        {
            try
            {
                action();
                return false;
            }
            catch
            {
                return true;
            }
        }

        private static string ReadRepoText(string relativePath)
        {
            var path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
                throw new FileNotFoundException("Missing required Phase115C file: " + relativePath, path);
            return File.ReadAllText(path, Encoding.UTF8);
        }

        private static string RepoRoot()
        {
            var root = Phase16Validation.FindRepoRoot();
            if (string.IsNullOrEmpty(root))
                throw new DirectoryNotFoundException("Could not find repository root for Phase115C validation.");
            return root;
        }

        private static void TryDeleteDirectory(string path)
        {
            try
            {
                if (Directory.Exists(path))
                    Directory.Delete(path, recursive: true);
            }
            catch
            {
                // Best-effort cleanup for temporary validation directories.
            }
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
            _passed++;
            Console.WriteLine("[PASS] " + message);
        }

        private sealed class HostileObject
        {
            public string Value => throw new InvalidOperationException("getter should not be evaluated");
        }

        private sealed class ThrowingEnumerable : IEnumerable
        {
            /// <summary>
            /// Validation method for GetEnumerator.
            /// </summary>
            /// <returns>The value produced by the validation helper.</returns>
            public IEnumerator GetEnumerator()
            {
                throw new InvalidOperationException("enumeration failed");
            }
        }
    }
}
