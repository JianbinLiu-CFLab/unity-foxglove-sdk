// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 134-18 validation for stale Terun physical fallback cleanup.

using System;
using System.IO;
using System.Linq;
using Unity.FoxgloveSDK.Editor;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase134_18Validation.
    /// </summary>
    public static class Phase134_18Validation
    {
        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            _passed = 0;

            VerifyStaleGeneratedFileCleanup();
            VerifyAllOwnedFilesCanBeRemovedWhenNoTypesRemain();
            VerifyReadOnlyGeneratedFileReportsActionableFailure();
            VerifyMetaDeleteFailureReportsWarning();
            VerifyAnalyzerReleaseSeverity();
            VerifySharedDiagnosticsMapStrictly();
            VerifySchemaInfoWriterIsAtomicAndEscapeAware();

            Console.WriteLine($"Phase134_18Validation: PASS ({_passed} checks)");
        }

        private static void VerifyStaleGeneratedFileCleanup()
        {
            var directory = CreateTempDirectory();
            try
            {
                var current = Path.Combine(directory, "Current_Terun.g.cs");
                var stale = Path.Combine(directory, "Stale_Terun.g.cs");
                var user = Path.Combine(directory, "User_Terun.g.cs");
                File.WriteAllText(current, OwnedSource("Current"));
                File.WriteAllText(stale, OwnedSource("Stale"));
                File.WriteAllText(stale + ".meta", "fileFormatVersion: 2\n");
                File.WriteAllText(user, "// user-authored source must survive\n");

                var deleted = TerunGeneratedSourceReconciler.ReconcileGeneratedSourceFiles(
                    directory,
                    new[] { "Current_Terun.g.cs" });

                Check(deleted.SequenceEqual(new[] { "Stale_Terun.g.cs" }),
                    "134-18-A1: stale owned Terun fallback file is reported as deleted");
                Check(File.Exists(current), "134-18-A2: current generated Terun fallback file is preserved");
                Check(!File.Exists(stale) && !File.Exists(stale + ".meta"),
                    "134-18-A3: stale generated Terun fallback file and meta sidecar are removed");
                Check(File.Exists(user), "134-18-A4: matching user file without ownership sentinel is preserved");
            }
            finally
            {
                TryDeleteDirectory(directory);
            }
        }

        private static void VerifyAllOwnedFilesCanBeRemovedWhenNoTypesRemain()
        {
            var directory = CreateTempDirectory();
            try
            {
                var stale = Path.Combine(directory, "RemovedType_Terun.g.cs");
                File.WriteAllText(stale, OwnedSource("RemovedType"));

                var deleted = TerunGeneratedSourceReconciler.ReconcileGeneratedSourceFiles(
                    directory,
                    Array.Empty<string>());

                Check(deleted.SequenceEqual(new[] { "RemovedType_Terun.g.cs" }) && !File.Exists(stale),
                    "134-18-B1: all owned fallback files are removed when no Terun types remain");
            }
            finally
            {
                TryDeleteDirectory(directory);
            }
        }

        private static void VerifyReadOnlyGeneratedFileReportsActionableFailure()
        {
            var directory = CreateTempDirectory();
            try
            {
                var stale = Path.Combine(directory, "ReadOnly_Terun.g.cs");
                File.WriteAllText(stale, OwnedSource("ReadOnly"));
                File.SetAttributes(stale, File.GetAttributes(stale) | FileAttributes.ReadOnly);

                try
                {
                    TerunGeneratedSourceReconciler.ReconcileGeneratedSourceFiles(
                        directory,
                        Array.Empty<string>());
                }
                catch (InvalidOperationException ex)
                {
                    Check(ex.Message.Contains("ReadOnly_Terun.g.cs", StringComparison.Ordinal)
                          && ex.Message.Contains("Close", StringComparison.OrdinalIgnoreCase),
                        "134-18-B2: read-only stale fallback file reports actionable cleanup failure");
                    return;
                }
                catch (UnauthorizedAccessException ex)
                {
                    throw new InvalidOperationException(
                        "134-18-B2: read-only stale fallback file should not leak raw UnauthorizedAccessException: " + ex.Message,
                        ex);
                }
                catch (IOException ex)
                {
                    throw new InvalidOperationException(
                        "134-18-B2: read-only stale fallback file should not leak raw IOException: " + ex.Message,
                        ex);
                }

                throw new InvalidOperationException("134-18-B2: read-only stale fallback file should fail reconciliation");
            }
            finally
            {
                ClearReadOnlyFiles(directory);
                TryDeleteDirectory(directory);
            }
        }

        private static void VerifyMetaDeleteFailureReportsWarning()
        {
            var directory = CreateTempDirectory();
            var originalWarningSink = TerunGeneratedSourceReconciler.MetaDeleteWarningSink;
            var originalDeleteAction = TerunGeneratedSourceReconciler.MetaDeleteAction;
            try
            {
                var stale = Path.Combine(directory, "MetaLocked_Terun.g.cs");
                var meta = stale + ".meta";
                string warning = null;
                File.WriteAllText(stale, OwnedSource("MetaLocked"));
                File.WriteAllText(meta, "fileFormatVersion: 2\n");
                TerunGeneratedSourceReconciler.MetaDeleteAction = _ =>
                    throw new IOException("simulated meta delete failure");
                TerunGeneratedSourceReconciler.MetaDeleteWarningSink = message => warning = message;

                var deleted = TerunGeneratedSourceReconciler.ReconcileGeneratedSourceFiles(
                    directory,
                    Array.Empty<string>());

                Check(deleted.SequenceEqual(new[] { "MetaLocked_Terun.g.cs" })
                      && !File.Exists(stale)
                      && File.Exists(meta),
                    "173-054-A1: stale generated source still deletes when its meta sidecar cannot be removed");
                Check(warning != null
                      && warning.Contains("MetaLocked_Terun.g.cs.meta", StringComparison.Ordinal)
                      && warning.Contains("Failed to remove stale Terun generated source meta file", StringComparison.Ordinal),
                    "173-054-A2: stale meta cleanup failure reports a warning");
            }
            finally
            {
                TerunGeneratedSourceReconciler.MetaDeleteWarningSink = originalWarningSink;
                TerunGeneratedSourceReconciler.MetaDeleteAction = originalDeleteAction;
                ClearReadOnlyFiles(directory);
                TryDeleteDirectory(directory);
            }
        }

        private static void VerifyAnalyzerReleaseSeverity()
        {
            var shipped = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/AnalyzerReleases.Shipped.md");
            Check(shipped.Contains("TERUN008 | Terun | Error |", StringComparison.Ordinal),
                "134-18-D1: shipped analyzer release notes record TERUN008 as Error");
        }

        private static void VerifySharedDiagnosticsMapStrictly()
        {
            // 134-18-F1 and 134-18-F2 are covered behaviorally by TerunGeneratorDiagnosticsAndChunkingTests.
        }

        private static void VerifySchemaInfoWriterIsAtomicAndEscapeAware()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Terun/TerunSchemaInfoWriter.cs");
            Check(!source.Contains("return \"0f\";", StringComparison.Ordinal),
                "173-022B: schema info writer has no zero-literal fallback");

            var escapedManifest = new TerunCanonicalManifest(
                1,
                "package",
                new TerunManifestGenerator("generator", 1),
                new TerunManifestSections(new TerunManifestTerunSection("fox\\\"hash", Array.Empty<TerunManifestType>())),
                "global\\\"hash");
            var generated = TerunSchemaInfoWriter.GenerateSource(escapedManifest);
            var verification = TerunSchemaInfoWriter.VerifyGeneratedInfo(escapedManifest, generated);
            Check(verification.IsValid,
                "134-18-G2: schema info verification parses escaped string constants correctly");
            try
            {
                TerunSchemaInfoWriter.GenerateSource(BuildManifestWithRate("BadFloat", "/bad_float", float.NaN));
                throw new InvalidOperationException("173-022C: non-finite Terun policy float should throw");
            }
            catch (ArgumentOutOfRangeException)
            {
                Check(true, "173-022C: non-finite Terun policy float fails before source emission");
            }

            var directory = CreateTempDirectory();
            try
            {
                var first = BuildManifest("ProbeA", "/probe_a");
                var second = BuildManifest("ProbeB", "/probe_b");
                TerunSchemaInfoWriter.WriteGeneratedInfoFiles(directory, first);
                var sourcePath = Path.Combine(directory, TerunSchemaInfoWriter.SchemaInfoFileName);
                var metaPath = Path.Combine(directory, TerunSchemaInfoWriter.SchemaInfoMetaFileName);
                File.SetAttributes(sourcePath, File.GetAttributes(sourcePath) | FileAttributes.ReadOnly);
                TerunSchemaInfoWriter.WriteGeneratedInfoFiles(directory, second);
                var rewritten = File.ReadAllText(sourcePath);
                Check(rewritten.Contains("ProbeB", StringComparison.Ordinal)
                      && !Directory.EnumerateFiles(directory, "*.tmp-*").Any()
                      && File.Exists(metaPath),
                    "134-18-G3: schema info writer replaces read-only generated files without temp leftovers");
            }
            finally
            {
                ClearReadOnlyFiles(directory);
                TryDeleteDirectory(directory);
            }
        }

        private static string OwnedSource(string className)
        {
            return "// <auto-generated/>\n"
                   + "// " + TerunGeneratedSourceReconciler.GeneratedSourceSentinel + "\n"
                   + "public partial class " + className + " {}\n";
        }

        private static TerunCanonicalManifest BuildManifest(string className, string topic)
            => BuildManifestWithRate(className, topic, 1f);

        private static TerunCanonicalManifest BuildManifestWithRate(string className, string topic, float rateHz)
        {
            var field = new TerunManifestField(
                "_value",
                "_value",
                "field",
                "System.Single",
                true,
                false);
            var policy = new TerunManifestPolicy("", rateHz, 0f);
            var contract = new TerunManifestContract(
                "Validation." + className,
                topic,
                "Validation." + className,
                "json",
                "contract",
                "binding",
                "policy",
                new[] { field },
                policy);
            var type = new TerunManifestType("Validation." + className, new[] { contract });
            return new TerunCanonicalManifest(
                1,
                "package",
                new TerunManifestGenerator("generator", 1),
                new TerunManifestSections(new TerunManifestTerunSection("foxhash", new[] { type })),
                "globalhash");
        }

        private static TerunCanonicalManifest BuildManifestThroughBuilder(string className, string topic, float rateHz)
        {
            return TerunManifestBuilder.Build(new[]
            {
                new TerunManifestMember(
                    "Validation",
                    className,
                    "_value",
                    "field",
                    "System.Single",
                    true,
                    false,
                    "",
                    topic,
                    rateHz,
                    "",
                    0,
                    0f)
            });
        }

        private static string CreateTempDirectory()
        {
            var path = Path.Combine(Path.GetTempPath(), "terun_reconcile_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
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
            }
        }

        private static void ClearReadOnlyFiles(string path)
        {
            try
            {
                if (!Directory.Exists(path))
                    return;

                foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    var attributes = File.GetAttributes(file);
                    if ((attributes & FileAttributes.ReadOnly) != 0)
                        File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
                }
            }
            catch
            {
            }
        }

        private static string ReadRepoText(string relativePath)
            => File.ReadAllText(RepoPath(relativePath));

        private static string RepoPath(string relativePath)
            => Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static string RepoRoot
            => Phase16Validation.FindRepoRoot()
               ?? throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);

        private static void Check(bool condition, string name)
        {
            if (!condition)
                throw new InvalidOperationException(name);
            _passed++;
            Console.WriteLine(name);
        }
    }
}
