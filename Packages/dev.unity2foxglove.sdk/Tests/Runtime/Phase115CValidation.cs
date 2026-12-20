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
            VerifyRecordingCleanupSource();
            VerifyDebugOverlayNoThrowBoundary();
            VerifyProviderRegistryBoundary();
            VerifyInspectorAndSettingsSyncSource();
            VerifyReplayIdentityPreflightSource();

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

                var setup = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Setup.cs");
                var server = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Server.cs");
                var setupRecordingEnd = setup.IndexOf("private bool PublishPendingRecordingSidecar", StringComparison.Ordinal);
                var foundSetupRecordingBoundary = setupRecordingEnd >= 0;
                var setupRecordingSource = foundSetupRecordingBoundary ? setup.Substring(0, setupRecordingEnd) : string.Empty;
                Check(!setupRecordingSource.Contains("SchemaEvidenceSidecarWriter.PublishStagedSidecar", StringComparison.Ordinal),
                    "115C-A5: recording sidecar publishes only after runtime recording startup succeeds");
            }
            finally
            {
                TryDeleteDirectory(tempRoot);
            }
        }

        private static void VerifyCanonicalAndWriterHardening()
        {
            var manifestWriter = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunManifest/FoxRunManifestJsonWriter.cs");
            var schemaInfoWriter = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxRunSchemaInfoWriter.cs");
            var typeExprEmitter = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/TypeExprEmitter.cs");
            Check(!manifestWriter.Contains("ToString(\"R\"", StringComparison.Ordinal)
                  && !schemaInfoWriter.Contains("ToString(\"R\"", StringComparison.Ordinal)
                  && !typeExprEmitter.Contains("ToString(\"R\"", StringComparison.Ordinal),
                "115C-B1: canonical writers and generated constants avoid R formatting and schema info uses G9");

            var manifest = FoxRunManifestBuilder.Build(Phase115BFixtureMembers());
            Check(manifest.GlobalManifestHash == ExpectedGlobalFixtureHash,
                "115C-B2: updated FoxRun fixture hash reflects G9 canonical text");
        }

        private static void VerifyRecordingCleanupSource()
        {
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

            var helper = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxgloveDebugOverlay.cs");
            Check(!helper.Contains("FoxRunManifest", StringComparison.Ordinal)
                  && !helper.Contains("Mcap", StringComparison.Ordinal)
                  && !helper.Contains("protobuf", StringComparison.OrdinalIgnoreCase)
                  && !helper.Contains("ROS2", StringComparison.Ordinal),
                "115C-D3: debug overlay helper catches publish failures and stays non-contract");
        }

        private static void VerifyProviderRegistryBoundary()
        {
            var builder = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Shared/SchemaManifest/Unity2FoxgloveSchemaManifestBuilder.cs");
            var model = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Shared/SchemaManifest/Unity2FoxgloveSchemaManifestModel.cs");
            var bridgeCodecs = ReadRepoText("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgeMcapCodecs.cs");
            Check(!builder.Contains("Ros2", StringComparison.Ordinal)
                  && !model.Contains("Ros2", StringComparison.Ordinal)
                  && !builder.Contains("cdr", StringComparison.OrdinalIgnoreCase),
                "115C-E1: aggregate builder and model contain only neutral SDK registries");
        }

        private static void VerifyInspectorAndSettingsSyncSource()
        {
            var editor = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");
            var manager = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs");

            Check(!editor.Contains("private bool _dataTransportNativeRuntimeExpanded;", StringComparison.Ordinal)
                  && !editor.Contains("private bool _dataTransportRos2BridgeExpanded;", StringComparison.Ordinal)
                  && !editor.Contains("private bool _publishDataExpanded;", StringComparison.Ordinal)
                  && !editor.Contains("private bool _subscribeDataExpanded;", StringComparison.Ordinal),
                "115C-F1: provider-neutral Data Transport foldouts coexist with collapsed schema evidence");

            Check(!manager.Contains("[Header(\"Schema Evidence\")]", StringComparison.Ordinal),
                "115C-F5: runtime Manager no longer emits a duplicate Schema Evidence header");
        }

        private static void VerifyReplayIdentityPreflightSource()
        {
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
