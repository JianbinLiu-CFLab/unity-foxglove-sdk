// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 114 Terun MCAP metadata and replay schema guard validation.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Transport;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase114Validation.
    /// </summary>
    public static partial class Phase114Validation
    {
        private const string ExpectedGlobalFixtureHash = "d4b1d5be368cc422c55cae737d4960f478c0a1e7d76d970ac0ba21d8b7cd19e0";
        private const string ExpectedTerunFixtureHash = "b35e6b56c8dd0da65b5d32b0835f130ae577bba655eefca8eef4fb66ddfec116";
        private const string MismatchedHash = "0000000000000000000000000000000000000000000000000000000000000000";
        private const string MetadataRuntimePath = "Packages/dev.unity2foxglove.sdk/Runtime/Components/Terun/TerunSchemaMcapMetadata.cs";
        private const string RecordingControllerPath = "Packages/dev.unity2foxglove.sdk/Runtime/Core/Recording/RecordingController.cs";
        private const string ReplayControllerPath = "Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/ReplayController.cs";
        private const string ReplayFileValidatorPath = "Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/ReplayFileValidator.cs";
        private const string ReplayEnginePath = "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/McapReplayEngine.cs";
        private const string ManagerRuntimePath = "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs";
        private const string ManagerServerPath = "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Server.cs";
        private const string ManagerSetupPath = "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Setup.cs";
        private static readonly Lazy<TerunCanonicalManifest> FixtureManifestCache =
            new Lazy<TerunCanonicalManifest>(CreateFixtureManifest);
        private static int _passed;
        private static string _repoRoot;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 114: Terun MCAP Metadata And Replay Schema Guard ===");
            _passed = 0;

            VerifyMetadataJsonShape();
            VerifyGuardStates();
            VerifyMcapMetadataRoundtrip();
            VerifyRecordingControllerWritesMetadata();
            VerifyReplayControllerGuardBehavior();
            VerifySourceBoundariesAndWiring();
            VerifyDocs();

            Console.WriteLine($"Phase 114: {_passed} checks passed.");
        }

        private static void VerifyMetadataJsonShape()
        {
            var current = FixtureRuntimeInfo();
            Check(TerunSchemaMcapMetadata.TryCreateJson(current, out var json),
                "114-A1: runtime schema info serializes to an MCAP metadata JSON value");

            var parsed = JObject.Parse(json);
            Check((int)parsed["schemaMetadataVersion"] == 4
                  && (int)parsed["manifestVersion"] == current.ManifestVersion
                  && (string)parsed["generatorVersion"] == "1.0.0"
                  && (int)parsed["generatorMajorVersion"] == 1,
                "114-A2: metadata JSON includes schema and generator versions");

            Check((string)parsed["globalManifestHash"] == ExpectedGlobalFixtureHash
                  && (string)parsed["manifestHash"] == ExpectedTerunFixtureHash
                  && (int)parsed["typeCount"] == 1
                  && (int)parsed["contractCount"] == 1
                  && (int)parsed["fieldCount"] == 1,
                "114-A3: metadata JSON preserves distinct global and Terun manifest hashes");

            var contract = (JObject)parsed["contracts"][0];
            Check((string)contract["topic"] == "/phase112/battery"
                  && (string)contract["schemaName"] == string.Empty
                  && (string)contract["encoding"] == "json"
                  && !string.IsNullOrWhiteSpace((string)contract["contractHash"])
                  && !string.IsNullOrWhiteSpace((string)contract["bindingHash"])
                  && !string.IsNullOrWhiteSpace((string)contract["policyHash"]),
                "114-A4: metadata JSON carries compact contract diagnostic hashes");

            foreach (var forbidden in new[] { "generatedAtUtc", "filePath", "Library/", "AbsolutePath" })
            {
                Check(!json.Contains(forbidden, StringComparison.OrdinalIgnoreCase),
                    "114-A5: metadata JSON avoids non-canonical runtime-only token: " + forbidden);
            }

            Check(TerunSchemaMcapMetadata.TryParseJson(json, out var record, out var error)
                  && string.IsNullOrEmpty(error)
                  && record.GlobalManifestHash == ExpectedGlobalFixtureHash
                  && record.ManifestHash == ExpectedTerunFixtureHash
                  && record.Contracts.Count == 1,
                "114-A6: metadata JSON parses back into the runtime record DTO");
        }

        private static void VerifyGuardStates()
        {
            var current = FixtureRuntimeInfo();
            TerunSchemaMcapMetadata.TryCreateJson(current, out var matchingJson);
            TerunSchemaMcapMetadata.TryCreateJson(MismatchedRuntimeInfo(), out var mismatchedJson);

            var match = TerunSchemaMcapMetadata.EvaluateRecordedJson(matchingJson, current);
            Check(match.State == TerunReplaySchemaGuardState.Match && !match.IsBlocking,
                "114-B1: matching global manifest hash allows replay");

            var missingRecorded = TerunSchemaMcapMetadata.CreateMissingRecordedResult();
            Check(missingRecorded.State == TerunReplaySchemaGuardState.MissingRecorded && !missingRecorded.IsBlocking,
                "114-B2: missing recorded metadata is warning-only");

            var missingCurrent = TerunSchemaMcapMetadata.EvaluateRecordedJson(matchingJson, null);
            Check(missingCurrent.State == TerunReplaySchemaGuardState.MissingCurrent && !missingCurrent.IsBlocking,
                "114-B3: missing current schema info is warning-only");

            var malformed = TerunSchemaMcapMetadata.EvaluateRecordedJson("{\"schemaMetadataVersion\":1}", current);
            Check(malformed.State == TerunReplaySchemaGuardState.MalformedRecorded && !malformed.IsBlocking,
                "114-B4: malformed recorded metadata is warning-only");

            var mismatch = TerunSchemaMcapMetadata.EvaluateRecordedJson(mismatchedJson, current);
            Check(mismatch.State == TerunReplaySchemaGuardState.Mismatch
                  && mismatch.IsBlocking
                  && mismatch.Message.Contains("Terun replay schema mismatch.", StringComparison.Ordinal)
                  && mismatch.Message.Contains("Recorded: " + MismatchedHash.Substring(0, 12), StringComparison.Ordinal)
                  && mismatch.Message.Contains("Current:  " + ExpectedGlobalFixtureHash.Substring(0, 12), StringComparison.Ordinal),
                "114-B5: global manifest hash mismatch blocks replay with short-hash diagnostics");

            var editedDiagnostic = JObject.Parse(matchingJson);
            editedDiagnostic["manifestHash"] = MismatchedHash;
            var sameGlobalDifferentDiagnostic = TerunSchemaMcapMetadata.EvaluateRecordedJson(
                editedDiagnostic.ToString(Newtonsoft.Json.Formatting.None),
                current);
            Check(sameGlobalDifferentDiagnostic.State == TerunReplaySchemaGuardState.Match,
                "114-B6: replay guard compares only globalManifestHash, not diagnostic fields");
        }

        private static void VerifyMcapMetadataRoundtrip()
        {
            var current = FixtureRuntimeInfo();
            TerunSchemaMcapMetadata.TryCreateJson(current, out var json);
            using var ms = new MemoryStream();

            using (var recorder = new McapRecorder(ms, leaveOpen: true))
            {
                recorder.AddChannel(1, "/phase114/a", "json", "", "", "");
                recorder.WriteMessage(1, 10, Encoding.UTF8.GetBytes("{}"));
                recorder.WriteMetadata(TerunSchemaMcapMetadata.MetadataName, json);
                recorder.Close();
            }

            ms.Position = 0;
            using var indexed = new McapIndexedReader(ms, leaveOpen: true);
            var metadataIndex = indexed.MetadataIndexes.Single(x => x.Name == TerunSchemaMcapMetadata.MetadataName);
            var metadata = indexed.ReadMetadata(metadataIndex);

            Check(metadata.Name == TerunSchemaMcapMetadata.MetadataName
                  && metadata.Metadata.TryGetValue("value", out var value)
                  && value == json,
                "114-C1: MCAP metadata record roundtrips through summary metadata index");
        }

        private static void VerifyRecordingControllerWritesMetadata()
        {
            var path = TempMcapPath("recording");
            var logger = new CaptureLogger();
            TerunSchemaInfoRegistry.ClearForTests();
            TerunSchemaInfoRegistry.RegisterGenerated(FixtureRuntimeInfo());

            try
            {
                var parameters = new FoxgloveParameterStore();
                parameters.Register("/phase114/enabled", JToken.FromObject(true), "bool", writable: true);
                using var session = new FoxgloveSession(
                    "phase114-recording",
                    new FakeTransport(),
                    paramStore: parameters,
                    logger: logger);
                using var controller = new RecordingController(logger);
                controller.Enable(path);
                controller.AttachToSession(new PlaybackClock(new FixedClock(123)), parameters, session);
                controller.DetachFromSession();

                using var indexed = McapIndexedReader.OpenRead(path);
                var names = indexed.MetadataIndexes.Select(x => x.Name).ToList();
                Check(names.Contains("foxglove.parameters.snapshot")
                      && names.Contains(TerunSchemaMcapMetadata.MetadataName),
                    "114-D1: RecordingController writes parameter snapshot and Terun schema metadata");

                var metadataIndex = indexed.MetadataIndexes.Single(x => x.Name == TerunSchemaMcapMetadata.MetadataName);
                var metadata = indexed.ReadMetadata(metadataIndex);
                Check(metadata.Metadata.TryGetValue("value", out var value)
                      && value.Contains(ExpectedTerunFixtureHash, StringComparison.Ordinal),
                    "114-D2: recorded Terun schema metadata includes current Terun manifest hash");
            }
            finally
            {
                TerunSchemaInfoRegistry.ClearForTests();
                TryDelete(path);
            }
        }

        private static void VerifyReplayControllerGuardBehavior()
        {
            var current = FixtureRuntimeInfo();
            TerunSchemaMcapMetadata.TryCreateJson(current, out var matchingJson);
            TerunSchemaMcapMetadata.TryCreateJson(MismatchedRuntimeInfo(), out var mismatchedJson);

            var matchingPath = CreateTempMcapWithSchemaMetadata(matchingJson, "matching");
            var mismatchPath = CreateTempMcapWithSchemaMetadata(mismatchedJson, "mismatch");
            var missingRecordedPath = CreateTempMcapWithSchemaMetadata(null, "missing");
            try
            {
                TerunSchemaInfoRegistry.ClearForTests();
                TerunSchemaInfoRegistry.RegisterGenerated(current);

                var matchLogger = new CaptureLogger();
                using (var matchController = new ReplayController(matchLogger))
                {
                    matchController.Enable(matchingPath, new PlaybackClock(new FixedClock(0)), recordingEnabled: false);
                    Check(matchController.IsEnabled && string.IsNullOrEmpty(matchLogger.LastError),
                        "114-E1: ReplayController enables replay when recorded and current schema hashes match");
                }

                var mismatchLogger = new CaptureLogger();
                using (var mismatchController = new ReplayController(mismatchLogger))
                {
                    mismatchController.Enable(mismatchPath, new PlaybackClock(new FixedClock(0)), recordingEnabled: false);
                    var diagnosticStart = mismatchLogger.LastError.IndexOf("Terun replay schema mismatch.", StringComparison.Ordinal);
                    Check(!mismatchController.IsEnabled
                          && mismatchController.LastEnableBlockedBySchemaMismatch
                          && diagnosticStart >= 0
                          && mismatchController.LastEnableFailureMessage == mismatchLogger.LastError.Substring(diagnosticStart)
                          && mismatchLogger.LastError.Contains("Replay blocked.", StringComparison.Ordinal),
                        "114-E2: ReplayController blocks replay when schema hashes mismatch");
                }

                var missingLogger = new CaptureLogger();
                using (var missingController = new ReplayController(missingLogger))
                {
                    missingController.Enable(missingRecordedPath, new PlaybackClock(new FixedClock(0)), recordingEnabled: false);
                    Check(missingController.IsEnabled
                          && missingLogger.LastWarning.Contains("does not contain Terun schema metadata", StringComparison.Ordinal),
                        "114-E3: ReplayController allows missing recorded metadata with a warning");
                }

                using var engine = new McapReplayEngine();
                engine.Load(matchingPath);
                var metadata = engine.FindMetadata(TerunSchemaMcapMetadata.MetadataName);
                Check(metadata != null
                      && metadata.Metadata.TryGetValue("value", out var value)
                      && value == matchingJson,
                    "114-E4: McapReplayEngine exposes named metadata for pre-playback guards");
            }
            finally
            {
                TerunSchemaInfoRegistry.ClearForTests();
                TryDelete(matchingPath);
                TryDelete(mismatchPath);
                TryDelete(missingRecordedPath);
            }
        }

        private static void VerifySourceBoundariesAndWiring()
        {
            foreach (var path in new[]
            {
                MetadataRuntimePath,
                MetadataRuntimePath + ".meta",
                RecordingControllerPath,
                ReplayControllerPath,
                ReplayFileValidatorPath,
                ReplayFileValidatorPath + ".meta",
                ReplayEnginePath,
                ManagerRuntimePath,
                ManagerServerPath,
                ManagerSetupPath
            })
            {
                Check(RepoFileExists(path), "114-F1: required source file exists: " + path);
            }

            var metadataSource = ReadRepoText(MetadataRuntimePath);
            foreach (var forbidden in new[] { "McapRecorder", "McapReplayEngine", "ReplayController", "RecordingController", "generatedAtUtc" })
            {
                Check(!metadataSource.Contains(forbidden, StringComparison.Ordinal),
                    "114-F2: metadata helper remains pure runtime schema logic, avoids: " + forbidden);
            }

            // 114-F3, 114-F7, 114-F8, 114-F10, and 114-F11 positive source checks migrated to ManagerReplayAndTransportSecurityContractsTests.
            // 114-F4 and 114-F5 are covered behaviorally by ReplayCallbackAndSessionContractTests.

            var replayFileValidator = ReadRepoText(ReplayFileValidatorPath);
            var validateBody = PhaseValidationSourceHelpers.SourceMethod(replayFileValidator, "internal static void ValidateReplayFileForLoad");
            Check(!string.IsNullOrEmpty(validateBody)
                  && !validateBody.Contains("Terun", StringComparison.Ordinal)
                  && !validateBody.Contains(TerunSchemaMcapMetadata.MetadataName, StringComparison.Ordinal),
                "114-F6: file-shape validation remains free of Terun schema metadata policy");

            var validationRegistry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(validationRegistry.Contains("--phase114", StringComparison.Ordinal)
                  && validationRegistry.Contains("Phase114Validation.Validate", StringComparison.Ordinal),
                "114-F9: validation registry dispatches --phase114 and full validation includes Phase114");
        }

        private static TerunCanonicalManifest FixtureManifest() => FixtureManifestCache.Value;
}
}
