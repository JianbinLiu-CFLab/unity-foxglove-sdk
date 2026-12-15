// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Architecture
// Purpose: Behavioral contract tests for canonical-change-gated schema manifest writers.

using System;
using System.IO;
using System.Text;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{
    public sealed class SchemaEvidenceManifestWriterContractTests
    {
        [Fact]
        public void FoxrunManifestWriterSkipsReportRewriteOnTimestampOnlyRefreshAndRewritesOnChangeOrDeletion()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "plan229b-foxrun-writer-" + Guid.NewGuid().ToString("N"));
            try
            {
                var members = CreateCanonicalSampleMembers("/plan229b/battery", 10f);
                const string firstTimestamp = "2026-01-01T00:00:00.0000000Z";
                const string secondTimestamp = "2026-12-31T23:59:59.0000000Z";

                var firstManifest = FoxrunManifestWriter.WriteManifestFiles(tempDir, members, firstTimestamp);
                var reportPath = Path.Combine(tempDir, FoxrunManifestWriter.ManifestReportFileName);
                var manifestPath = Path.Combine(tempDir, FoxrunManifestWriter.ManifestJsonFileName);
                var hashPath = Path.Combine(tempDir, FoxrunManifestWriter.ManifestHashFileName);

                Assert.True(File.Exists(manifestPath));
                Assert.True(File.Exists(hashPath));
                Assert.True(File.Exists(reportPath));

                var firstReportBytes = File.ReadAllBytes(reportPath);
                Assert.Contains(firstTimestamp, Encoding.UTF8.GetString(firstReportBytes), StringComparison.Ordinal);

                var pinnedUtc = new DateTime(2026, 2, 2, 12, 0, 0, DateTimeKind.Utc);
                File.SetLastWriteTimeUtc(reportPath, pinnedUtc);

                // Repeat with identical canonical members and a newer timestamp: report must stay untouched.
                var secondManifest = FoxrunManifestWriter.WriteManifestFiles(tempDir, members, secondTimestamp);
                Assert.Equal(firstManifest.GlobalManifestHash, secondManifest.GlobalManifestHash);
                Assert.Equal(firstReportBytes, File.ReadAllBytes(reportPath));
                Assert.Equal(pinnedUtc, File.GetLastWriteTimeUtc(reportPath));

                // Delete only the report file: writer must regenerate it with the newer timestamp.
                File.Delete(reportPath);
                FoxrunManifestWriter.WriteManifestFiles(tempDir, members, secondTimestamp);
                Assert.True(File.Exists(reportPath));
                var regeneratedReportText = File.ReadAllText(reportPath, Encoding.UTF8);
                Assert.Contains(secondTimestamp, regeneratedReportText, StringComparison.Ordinal);

                // Mutate canonical member definition: hash and report must update.
                var mutatedMembers = CreateCanonicalSampleMembers("/plan229b/battery_v2", 20f);
                const string thirdTimestamp = "2027-01-01T00:00:00.0000000Z";
                var mutatedManifest = FoxrunManifestWriter.WriteManifestFiles(tempDir, mutatedMembers, thirdTimestamp);
                Assert.NotEqual(firstManifest.GlobalManifestHash, mutatedManifest.GlobalManifestHash);
                var updatedReportText = File.ReadAllText(reportPath, Encoding.UTF8);
                Assert.Contains(thirdTimestamp, updatedReportText, StringComparison.Ordinal);
                Assert.Contains(mutatedManifest.GlobalManifestHash, updatedReportText, StringComparison.Ordinal);
            }
            finally
            {
                RemoveManifestTempDirectory(tempDir);
            }
        }

        [Fact]
        public void AggregateSchemaManifestWriterSkipsReportRewriteOnTimestampOnlyRefreshAndRewritesOnChangeOrDeletion()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "plan229b-agg-writer-" + Guid.NewGuid().ToString("N"));
            try
            {
                var foxRunA = FoxRunManifestBuilder.Build(
                    CreateCanonicalSampleMembers("/plan229b/agg_a", 10f),
                    manifestVersion: FoxrunManifestWriter.CurrentManifestVersion);
                var aggregateA = Unity2FoxgloveSchemaManifestBuilder.Build(foxRunA);
                const string firstTimestamp = "2026-01-01T00:00:00.0000000Z";
                const string secondTimestamp = "2026-12-31T23:59:59.0000000Z";

                Unity2FoxgloveSchemaManifestWriter.WriteManifestFiles(tempDir, aggregateA, firstTimestamp);
                var reportPath = Path.Combine(tempDir, Unity2FoxgloveSchemaManifestWriter.ManifestReportFileName);
                var manifestPath = Path.Combine(tempDir, Unity2FoxgloveSchemaManifestWriter.ManifestJsonFileName);
                var hashPath = Path.Combine(tempDir, Unity2FoxgloveSchemaManifestWriter.ManifestHashFileName);

                Assert.True(File.Exists(manifestPath));
                Assert.True(File.Exists(hashPath));
                Assert.True(File.Exists(reportPath));

                var firstReportBytes = File.ReadAllBytes(reportPath);
                Assert.Contains(firstTimestamp, Encoding.UTF8.GetString(firstReportBytes), StringComparison.Ordinal);

                var pinnedUtc = new DateTime(2026, 2, 2, 12, 0, 0, DateTimeKind.Utc);
                File.SetLastWriteTimeUtc(reportPath, pinnedUtc);

                // Repeat with identical aggregate manifest and newer timestamp: report must stay untouched.
                Unity2FoxgloveSchemaManifestWriter.WriteManifestFiles(tempDir, aggregateA, secondTimestamp);
                Assert.Equal(firstReportBytes, File.ReadAllBytes(reportPath));
                Assert.Equal(pinnedUtc, File.GetLastWriteTimeUtc(reportPath));

                // Delete only the report file: writer must regenerate it with the newer timestamp.
                File.Delete(reportPath);
                Unity2FoxgloveSchemaManifestWriter.WriteManifestFiles(tempDir, aggregateA, secondTimestamp);
                Assert.True(File.Exists(reportPath));
                Assert.Contains(secondTimestamp, File.ReadAllText(reportPath, Encoding.UTF8), StringComparison.Ordinal);

                // Mutate aggregate manifest: hash and report must update.
                var foxRunB = FoxRunManifestBuilder.Build(
                    CreateCanonicalSampleMembers("/plan229b/agg_b", 25f),
                    manifestVersion: FoxrunManifestWriter.CurrentManifestVersion);
                var aggregateB = Unity2FoxgloveSchemaManifestBuilder.Build(foxRunB);
                Assert.NotEqual(aggregateA.SdkSchemaManifestHash, aggregateB.SdkSchemaManifestHash);

                const string thirdTimestamp = "2027-01-01T00:00:00.0000000Z";
                Unity2FoxgloveSchemaManifestWriter.WriteManifestFiles(tempDir, aggregateB, thirdTimestamp);
                var updatedReportText = File.ReadAllText(reportPath, Encoding.UTF8);
                Assert.Contains(thirdTimestamp, updatedReportText, StringComparison.Ordinal);
                Assert.Contains(aggregateB.SdkSchemaManifestHash, updatedReportText, StringComparison.Ordinal);
            }
            finally
            {
                RemoveManifestTempDirectory(tempDir);
            }
        }

        private static FoxRunManifestMember[] CreateCanonicalSampleMembers(string topic, float hz)
        {
            return new[]
            {
                new FoxRunManifestMember(
                    "Demo.Plan229B",
                    "BatteryProbe",
                    "_charge",
                    "field",
                    "System.Single",
                    true,
                    false,
                    string.Empty,
                    topic,
                    hz,
                    string.Empty,
                    (int)FoxRunPolicy.Change,
                    0.001f)
            };
        }

        private static void RemoveManifestTempDirectory(string path)
        {
            try
            {
                if (Directory.Exists(path))
                    Directory.Delete(path, recursive: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
