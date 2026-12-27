// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 113 Terun runtime schema info and drift gate validation.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase113Validation.
    /// </summary>
    public static partial class Phase113Validation
    {
        private const string ExpectedGlobalFixtureHash = "d4b1d5be368cc422c55cae737d4960f478c0a1e7d76d970ac0ba21d8b7cd19e0";
        private const string ExpectedTerunFixtureHash = "b35e6b56c8dd0da65b5d32b0835f130ae577bba655eefca8eef4fb66ddfec116";
        private const string SchemaWriterPath = "Packages/dev.unity2foxglove.sdk/Editor/Terun/TerunSchemaInfoWriter.cs";
        private const string CodeGeneratorPath = "Packages/dev.unity2foxglove.sdk/Editor/Terun/TerunCodeGenerator.cs";
        private const string BuildPreprocessPath = "Packages/dev.unity2foxglove.sdk/Editor/Terun/TerunBuildPreprocess.cs";
        private const string PlayModeHookPath = "Packages/dev.unity2foxglove.sdk/Editor/Terun/TerunManifestPlayModeHook.cs";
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
            Console.WriteLine("=== Phase 113: Terun SchemaInfo Runtime Registry And Drift Gate ===");
            _passed = 0;

            VerifyGeneratedSourceFixture();
            VerifyRuntimeRegistryBehavior();
            VerifyWriterFilesAndMeta();
            VerifySourceBoundariesAndWiring();

            Console.WriteLine($"Phase 113: {_passed} checks passed.");
        }

        private static void VerifyGeneratedSourceFixture()
        {
            var manifest = FixtureManifest();
            var source = TerunSchemaInfoWriter.GenerateSource(manifest);
            var verification = TerunSchemaInfoWriter.VerifyGeneratedInfo(manifest, source);

            Check(verification.IsValid
                  && verification.ActualGlobalManifestHash == ExpectedGlobalFixtureHash
                  && verification.ActualTerunManifestHash == ExpectedTerunFixtureHash,
                "113-A1: generated schema info constants match fixture manifest hashes"
                + $" (expected global {ExpectedGlobalFixtureHash}, expected terun {ExpectedTerunFixtureHash}, "
                + $"actual global {verification.ActualGlobalManifestHash}, actual terun {verification.ActualTerunManifestHash})");

            Check(source.Contains("public const int TypeCount = 1;", StringComparison.Ordinal)
                  && source.Contains("public const int ContractCount = 1;", StringComparison.Ordinal)
                  && source.Contains("public const int FieldCount = 1;", StringComparison.Ordinal)
                  && source.Contains("TerunSchemaInfoRegistry.RegisterGenerated", StringComparison.Ordinal),
                "113-A2: generated schema info includes counts and registration call");

            Check(HasBalancedGeneratedSourceDelimiters(source)
                  && !NormalizeNewlines(source).Contains("}),\n", StringComparison.Ordinal),
                "113-A2b: generated schema info has balanced C# initializer delimiters");
            Check(HasBalancedGeneratedSourceDelimiters("class C { void M() { var value = $\"value={x}\"; } }"),
                "113-A2c: source delimiter scan treats interpolated string braces as string content");

            Check(!source.Contains("#if !UNITY_EDITOR", StringComparison.Ordinal)
                  && source.Contains("RuntimeInitializeOnLoadMethod", StringComparison.Ordinal),
                "113-A3: generated schema info is visible to Editor Play Mode and Player runtime");

            foreach (var token in new[] { "generatedAtUtc", "Library/", "MCAP", "replay", "ROS2", "typed-publisher" })
            {
                Check(!source.Contains(token, StringComparison.OrdinalIgnoreCase),
                    "113-A4: generated schema info avoids out-of-scope token: " + token);
            }
        }

        private static void VerifyRuntimeRegistryBehavior()
        {
            var manifest = FixtureManifest();
            var first = ToRuntimeInfo(manifest);
            var sameHash = ToRuntimeInfo(manifest);
            var conflicting = new TerunSchemaManifestInfo(
                first.ManifestVersion,
                first.PackageName,
                first.GeneratorName,
                first.GeneratorMajorVersion,
                "0000000000000000000000000000000000000000000000000000000000000000",
                first.TerunManifestHash,
                first.Types);

            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                Check(!TerunSchemaInfoRegistry.HasGeneratedSchemaInfo
                      && !TerunSchemaInfoRegistry.HasConflict
                      && TerunSchemaInfoRegistry.Current == null,
                    "113-B1: registry starts empty after test clear");

                TerunSchemaInfoRegistry.RegisterGenerated(first);
                Check(TerunSchemaInfoRegistry.HasGeneratedSchemaInfo
                      && TerunSchemaInfoRegistry.Current == first
                      && TerunSchemaInfoRegistry.Current.GlobalManifestHash == ExpectedGlobalFixtureHash
                      && TerunSchemaInfoRegistry.Current.TypeCount == 1
                      && TerunSchemaInfoRegistry.Current.ContractCount == 1
                      && TerunSchemaInfoRegistry.Current.FieldCount == 1,
                    "113-B2: registry exposes manifest hash and schema metadata without reflection");

                TerunSchemaInfoRegistry.RegisterGenerated(sameHash);
                Check(!TerunSchemaInfoRegistry.HasConflict
                      && TerunSchemaInfoRegistry.Current == first,
                    "113-B3: same-hash duplicate registration preserves the first manifest");

                TerunSchemaInfoRegistry.RegisterGenerated(conflicting);
                Check(TerunSchemaInfoRegistry.HasConflict
                      && TerunSchemaInfoRegistry.Current == first
                      && TerunSchemaInfoRegistry.ConflictingHash == conflicting.GlobalManifestHash
                      && TerunSchemaInfoRegistry.ConflictMessage.Contains("different manifest hash", StringComparison.Ordinal),
                    "113-B4: different-hash registration records conflict without replacing current manifest");
            }
            finally
            {
                TerunSchemaInfoRegistry.ClearForTests();
            }
        }

        private static void VerifyWriterFilesAndMeta()
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "unity2foxglove-phase113-" + Guid.NewGuid().ToString("N"));
            try
            {
                var manifest = FixtureManifest();
                var verification = TerunSchemaInfoWriter.WriteGeneratedInfoFiles(tempRoot, manifest);
                var sourcePath = Path.Combine(tempRoot, TerunSchemaInfoWriter.SchemaInfoFileName);
                var metaPath = Path.Combine(tempRoot, TerunSchemaInfoWriter.SchemaInfoMetaFileName);
                var sourceBytes = File.ReadAllBytes(sourcePath);

                Check(verification.IsValid
                      && File.Exists(sourcePath)
                      && File.Exists(metaPath)
                      && !sourceBytes.Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }),
                    "113-C1: writer emits schema info source and stable Unity meta without BOM");

                var firstMeta = File.ReadAllText(metaPath);
                Check(firstMeta.Contains("fileFormatVersion: 2", StringComparison.Ordinal)
                      && firstMeta.Contains("guid:", StringComparison.Ordinal),
                    "113-C2: writer creates a valid minimal Unity meta file");

                const string customMeta = "fileFormatVersion: 2\nguid: 11111111111111111111111111111111\n";
                File.WriteAllText(metaPath, customMeta);
                TerunSchemaInfoWriter.WriteGeneratedInfoFiles(tempRoot, manifest);
                Check(File.ReadAllText(metaPath) == customMeta,
                    "113-C3: writer preserves an existing schema info meta file");
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
        }

        private static void VerifySourceBoundariesAndWiring()
        {
            foreach (var path in new[]
            {
                SchemaWriterPath,
                CodeGeneratorPath,
                BuildPreprocessPath,
                PlayModeHookPath,
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Terun/TerunSchemaManifestInfo.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Terun/TerunSchemaTypeInfo.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Terun/TerunSchemaContractInfo.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Terun/TerunSchemaFieldInfo.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Terun/TerunSchemaInfoRegistry.cs"
            })
            {
                Check(RepoFileExists(path), "113-D1: schema info source file exists: " + path);
            }

            var writer = ReadRepoText(SchemaWriterPath);
            foreach (var token in new[] { "TerunManifestHasher", "WriteCanonical", "SHA256", "generatedAtUtc", "MCAP", "replay", "typed-publisher" })
            {
                Check(!writer.Contains(token, StringComparison.OrdinalIgnoreCase),
                    "113-D2: schema writer avoids second hash path or out-of-scope token: " + token);
            }
            // Positive checks (113-D3..D8) migrated to Ros2SmokeBridgeAndSchemaRegistryStructuralContractTests.
            var playModeHook = ReadRepoText(PlayModeHookPath);
            Check(!playModeHook.Contains("GenerateSourceFiles()", StringComparison.Ordinal),
                "113-D4: Editor Play Mode refresh writes manifest and schema info without physical publisher fallback files");

            var playModeRefresh = PhaseValidationSourceHelpers.SourceMethod(
                playModeHook,
                "private static void OnPlayModeStateChanged");
            Check(!playModeRefresh.Contains("AssetDatabase.Refresh", StringComparison.Ordinal),
                "113-D6c: Play Mode refresh cancels before queueing the synchronous import in a stable Editor update");

            var validationRegistry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(validationRegistry.Contains("--phase113", StringComparison.Ordinal)
                  && validationRegistry.Contains("Phase113Validation.Validate", StringComparison.Ordinal),
                "113-D8: validation registry dispatches --phase113 and full validation includes Phase113");
        }

        private static TerunCanonicalManifest FixtureManifest() => FixtureManifestCache.Value;

        private static TerunCanonicalManifest CreateFixtureManifest()
        {
            return TerunManifestBuilder.Build(new[]
            {
                new TerunManifestMember(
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
            });
        }

        private static TerunSchemaManifestInfo ToRuntimeInfo(TerunCanonicalManifest manifest)
        {
            return new TerunSchemaManifestInfo(
                manifest.ManifestVersion,
                manifest.Package,
                manifest.Generator.Name,
                manifest.Generator.MajorVersion,
                manifest.GlobalManifestHash,
                manifest.Sections.Terun.ManifestHash,
                manifest.Sections.Terun.Types.Select(type =>
                    new TerunSchemaTypeInfo(
                        type.DeclaringType,
                        type.Contracts.Select(contract =>
                            new TerunSchemaContractInfo(
                                contract.DeclaringType,
                                contract.Topic,
                                contract.SchemaName,
                                contract.Encoding,
                                contract.ContractHash,
                                contract.BindingHash,
                                contract.PolicyHash,
                                contract.Policy.Mode,
                                contract.Policy.Hz,
                                contract.Policy.Tolerance,
                                contract.Fields.Select(field =>
                                    new TerunSchemaFieldInfo(
                                        field.JsonName,
                                        field.MemberName,
                                        field.MemberKind,
                                        field.Type,
                                        field.Nullable,
                                        field.Array)).ToList())).ToList())).ToList());
        }

        private static bool RepoFileExists(string relativePath)
        {
            return File.Exists(RepoPath(relativePath));
        }

        private static bool HasBalancedGeneratedSourceDelimiters(string source)
        {
            var paren = 0;
            var brace = 0;
            var bracket = 0;
            var inString = false;
            var inVerbatimString = false;
            var inChar = false;
            var inLineComment = false;
            var inBlockComment = false;
            var escaped = false;

            for (var i = 0; i < source.Length; i++)
            {
                var c = source[i];
                var next = i + 1 < source.Length ? source[i + 1] : '\0';

                if (inLineComment)
                {
                    if (c == '\n')
                        inLineComment = false;
                    continue;
                }

                if (inBlockComment)
                {
                    if (c == '*' && next == '/')
                    {
                        inBlockComment = false;
                        i++;
                    }
                    continue;
                }

                if (inVerbatimString)
                {
                    if (c == '"' && next == '"')
                    {
                        i++;
                        continue;
                    }

                    if (c == '"')
                        inVerbatimString = false;
                    continue;
                }

                if (inString)
                {
                    if (escaped)
                    {
                        escaped = false;
                        continue;
                    }

                    if (c == '\\')
                    {
                        escaped = true;
                        continue;
                    }

                    if (c == '"')
                        inString = false;
                    continue;
                }

                if (inChar)
                {
                    if (escaped)
                    {
                        escaped = false;
                        continue;
                    }

                    if (c == '\\')
                    {
                        escaped = true;
                        continue;
                    }

                    if (c == '\'')
                        inChar = false;
                    continue;
                }

                if (c == '/' && next == '/')
                {
                    inLineComment = true;
                    i++;
                    continue;
                }

                if (c == '/' && next == '*')
                {
                    inBlockComment = true;
                    i++;
                    continue;
                }

                if (c == '@' && next == '"')
                {
                    inVerbatimString = true;
                    i++;
                    continue;
                }

                if (c == '$' && next == '@' && i + 2 < source.Length && source[i + 2] == '"')
                {
                    inVerbatimString = true;
                    i += 2;
                    continue;
                }

                if (c == '$' && next == '"')
                {
                    inString = true;
                    i++;
                    continue;
                }

                if (c == '"')
                {
                    inString = true;
                    continue;
                }

                if (c == '\'')
                {
                    inChar = true;
                    continue;
                }

                switch (c)
                {
                    case '(': paren++; break;
                    case ')': paren--; break;
                    case '{': brace++; break;
                    case '}': brace--; break;
                    case '[': bracket++; break;
                    case ']': bracket--; break;
                }

                if (paren < 0 || brace < 0 || bracket < 0)
                    return false;
            }

            return !inString
                   && !inVerbatimString
                   && !inChar
                   && !inBlockComment
                   && paren == 0
                   && brace == 0
                   && bracket == 0;
        }
    }
}
