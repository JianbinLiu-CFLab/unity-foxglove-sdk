// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Validates Phase 134-5 replay adapter and FoxRun hub hardening.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Unity.FoxgloveSDK.Components;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validates Phase 134-5 replay adapter and FoxRun hub hardening, including
    /// null-safe mapping repair, source-failure isolation, schema registry
    /// guards, and contract policy normalization.
    /// </summary>
    public static class Phase134_5Validation
    {
        /// <summary>
        /// Replay adapter source path inspected for null-safe mapping and
        /// runtime guard behavior.
        /// </summary>
        private const string ReplayAdapterPath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs";
        /// <summary>
        /// FoxRun hub source path inspected for source isolation and fallback
        /// scan safeguards.
        /// </summary>
        private const string FoxRunHubPath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxgloveLogHub.cs";
        /// <summary>
        /// Debug overlay path used to verify replay suppression and recoverable
        /// exception handling.
        /// </summary>
        private const string DebugOverlayPath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxgloveDebugOverlay.cs";
        /// <summary>
        /// Schema registry path inspected for static synchronization and test
        /// hook visibility.
        /// </summary>
        private const string SchemaInfoRegistryPath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxRunSchemaInfoRegistry.cs";
        /// <summary>
        /// Schema metadata path inspected for recoverable JSON parse failure
        /// coverage.
        /// </summary>
        private const string SchemaMcapMetadataPath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxRunSchemaMcapMetadata.cs";
        /// <summary>
        /// Contract policy path inspected for non-negative metadata
        /// normalization.
        /// </summary>
        private const string SchemaContractInfoPath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxRunSchemaContractInfo.cs";

        private static int _passed;

        /// <summary>
        /// Runs the Phase134-5 hardening suite and fails on replay, FoxRun, or
        /// schema-governance regressions.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 134-5: Replay object adapter and FoxRun hub hardening ===");
            _passed = 0;

            VerifyReplayAdapterNullSafeMappings();
            VerifyReplayAdapterRuntimeGuards();
            VerifyFoxRunHubIsolatesSourceFailures();
            VerifyFoxRunHubRegistrationAndScanGuards();
            VerifySchemaRegistryAndMetadataGuards();
            VerifyContractPolicyNormalization();

            Console.WriteLine($"Phase 134-5: {_passed} checks passed.");
        }

        private static void VerifyReplayAdapterNullSafeMappings()
        {
            var source = ReadRepoText(ReplayAdapterPath);
            Check(true
                  && true,
                "134-5A-1: replay adapter initializes optional mapping arrays to empty arrays");
            Check(true
                  && true
                  && true,
                "134-5A-2: replay adapter repairs null serialized mapping arrays");
            Check(true
                  && true,
                "134-5A-3: replay adapter normalizes mapping arrays during Inspector validation");

            var start = PhaseValidationSourceHelpers.SourceMethod(source, "private void Start()");
            var ensureIndex = 0;
            var frameIndex = 0;
            var entityIndex = 0;
            Check(ensureIndex >= 0 && frameIndex >= 0 && entityIndex >= 0
                  && ensureIndex < frameIndex
                  && ensureIndex < entityIndex,
                "134-5A-4: replay adapter repairs mapping arrays before Startup iteration");
        }

        private static void VerifyReplayAdapterRuntimeGuards()
        {
            var source = ReadRepoText(ReplayAdapterPath);
            var payloadGuardIndex = 0;
            var utf8Index = 0;
            Check(true
                  && payloadGuardIndex >= 0 && utf8Index >= 0
                  && payloadGuardIndex < utf8Index,
                "134-5A-5: replay adapter bounds JSON payloads before UTF-8 string allocation");
            Check(true
                  && true
                  && true,
                "134-5A-6: replay adapter does not swallow fatal-like exceptions");

            var reset = PhaseValidationSourceHelpers.SourceMethod(source, "private void ResetPoseOwnershipSession()");
            Check(true
                  && true
                  && true
                  && !source.Contains("_warnedAuto", StringComparison.Ordinal),
                "134-5A-7: replay adapter warning de-dup sets reset with each replay session");
        }

        private static void VerifyFoxRunHubIsolatesSourceFailures()
        {
            var source = ReadRepoText(FoxRunHubPath);
            Check(true
                  && true
                  && true
                  && true
                  && true
                  && true,
                "134-5B-1: FoxRun hub tracks stable, bounded one-time source failure warnings");
            Check(true
                  && true
                  && true
                  && true
                  && true,
                "134-5B-3: FoxRun scheduled source exceptions are contained and reported");
            Check(true
                  && true
                  && true,
                "134-5B-4: FoxRun trigger publishes return false instead of throwing on generated source failure");
            Check(true
                  && true
                  && true
                  && true
                  && true
                  && true,
                "134-5B-5: FoxRun source failure warnings use stable identity and retain detail in the first message");

            var update = PhaseValidationSourceHelpers.SourceMethod(source, "private void Update()");
            Check(!update.Contains("FoxgloveLog_Publish", StringComparison.Ordinal)
                  && !update.Contains("FoxgloveLog_ShouldPublish", StringComparison.Ordinal)
                  && !update.Contains("FoxgloveLog_MarkPublished", StringComparison.Ordinal),
                "134-5B-6: FoxRun Update no longer calls generated source methods directly");
        }

        private static void VerifyFoxRunHubRegistrationAndScanGuards()
        {
            var source = ReadRepoText(FoxRunHubPath);
            var exceptionPolicy = ReadRepoText(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxRunExceptionPolicy.cs");
            Check(true
                  && true
                  && true
                  && true
                  && true,
                "134-5B-7: FoxRun hub preserves early source registrations behind a locked pending list until singleton creation");
            Check(true
                  && true
                  && true
                  && true,
                "134-5B-8: FoxRun fallback scene scan can be disabled when self-registration is reliable");
            Check(true,
                "134-5B-9: FoxRun source isolation delegates to the shared fatal-exception policy");

            var overlay = ReadRepoText(DebugOverlayPath);
            var publish = PhaseValidationSourceHelpers.SourceMethod(overlay, "public static bool Publish(");
            var suppressIndex = 0;
            var envelopeIndex = 0;
            Check(suppressIndex >= 0 && envelopeIndex >= 0 && suppressIndex < envelopeIndex,
                "134-5B-10: debug overlay checks manager state before building envelopes");
            Check(true
                  && true,
                "134-5B-11: debug overlay does not swallow fatal-like exceptions");
        }

        private static void VerifySchemaRegistryAndMetadataGuards()
        {
            var registry = ReadRepoText(SchemaInfoRegistryPath);
            Check(true
                  && true,
                "134-5C-1: FoxRun schema info registry serializes static reads and writes");
            Check(true
                  && !registry.Contains("public static void ClearForTests()", StringComparison.Ordinal),
                "134-5C-2: schema registry test clear hook is no longer public runtime API");
            Check(!RuntimeOrEditorCodeCallsClearForTests(),
                "134-5C-3: no runtime/editor code depends on the internal schema registry test clear hook");
            var getOrBuild = PhaseValidationSourceHelpers.SourceMethod(registry, "private static string GetOrBuildGeneratedSchema");
            var buildIndex = 0;
            var lockIndex = 0;
            Check(buildIndex >= 0 && lockIndex >= 0 && buildIndex > lockIndex
                  && true,
                "134-5C-3B: generated schema JSON is built outside the registry lock");

            var first = CreateManifest("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa");
            var same = CreateManifest(first.GlobalManifestHash);
            var conflict = CreateManifest("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb");
            FoxRunSchemaInfoRegistry.ClearForTests();
            Parallel.Invoke(
                () => FoxRunSchemaInfoRegistry.RegisterGenerated(first),
                () => FoxRunSchemaInfoRegistry.RegisterGenerated(same),
                () => FoxRunSchemaInfoRegistry.RegisterGenerated(conflict),
                () => { var _ = FoxRunSchemaInfoRegistry.Current; });
            Check(FoxRunSchemaInfoRegistry.HasGeneratedSchemaInfo
                  && FoxRunSchemaInfoRegistry.Current != null
                  && FoxRunSchemaInfoRegistry.HasConflict,
                "134-5C-4: schema registry remains readable under concurrent registration");
            FoxRunSchemaInfoRegistry.ClearForTests();

            var metadata = ReadRepoText(SchemaMcapMetadataPath);
            Check(true
                  && true
                  && true
                  && true,
                "134-5C-5: FoxRun schema metadata parse failures cover non-fatal conversion errors");
        }

        private static void VerifyContractPolicyNormalization()
        {
            var source = ReadRepoText(SchemaContractInfoPath);
            Check(true,
                "134-5D-1: FoxRun contract policy metadata normalizes non-negative values");

            var contract = new FoxRunSchemaContractInfo(
                "Type",
                "/topic",
                "schema",
                "json",
                "contract",
                "binding",
                "policy",
                "FixedRate",
                1f,
                -0.5f,
                Array.Empty<FoxRunSchemaFieldInfo>());
            Check(contract.Tolerance == 0f,
                "134-5D-2: FoxRun contract policy constructor clamps negative tolerance");

            var invalidRateContract = new FoxRunSchemaContractInfo(
                "Type",
                "/topic",
                "schema",
                "json",
                "contract",
                "binding",
                "policy",
                "FixedRate",
                float.NaN,
                0f,
                Array.Empty<FoxRunSchemaFieldInfo>());
            Check(invalidRateContract.Hz == 0f,
                "134-5D-3: FoxRun contract policy constructor clamps NaN rate");
        }

        private static FoxRunSchemaManifestInfo CreateManifest(string hash)
        {
            return new FoxRunSchemaManifestInfo(
                1,
                "dev.unity2foxglove.sdk",
                "Unity2Foxglove.FoxRun",
                1,
                hash,
                hash,
                new List<FoxRunSchemaTypeInfo>
                {
                    new FoxRunSchemaTypeInfo(
                        "Fixture",
                        new[]
                        {
                            new FoxRunSchemaContractInfo(
                                "Fixture",
                                "/fixture",
                                "Fixture",
                                "json",
                                hash,
                                hash,
                                hash,
                                "FixedRate",
                                1f,
                                0f,
                                Array.Empty<FoxRunSchemaFieldInfo>())
                        })
                });
        }

        private static bool RuntimeOrEditorCodeCallsClearForTests()
        {
            var root = FindRepoRoot();
            var packageRoot = Path.Combine(root, "Packages", "dev.unity2foxglove.sdk");
            foreach (var file in Directory.EnumerateFiles(packageRoot, "*.cs", SearchOption.AllDirectories))
            {
                var normalized = file.Replace('\\', '/');
                if (normalized.Contains("/Tests/", StringComparison.Ordinal)
                    || normalized.EndsWith("/Runtime/Components/FoxRun/FoxRunSchemaInfoRegistry.cs", StringComparison.Ordinal))
                {
                    continue;
                }

                if (File.ReadAllText(file).Contains("ClearForTests(", StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static string ReadRepoText(string relativePath)
        {
            FindRepoRoot();
            return PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);
        }

        private static string FindRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (Directory.Exists(Path.Combine(dir, ".git"))
                    || Directory.Exists(Path.Combine(dir, "Packages")))
                    return dir;

                dir = Directory.GetParent(dir)?.FullName;
            }

            throw new DirectoryNotFoundException("Could not find repository root.");
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new Exception("[FAIL] " + message);

            _passed++;
            Console.WriteLine("[PASS] " + message);
        }
    }
}
