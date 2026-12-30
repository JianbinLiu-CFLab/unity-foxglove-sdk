// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Write-failure behavior of the Terun manifest and schema-info artifact writers.

using System;
using System.IO;
using Terun;
using Unity.FoxgloveSDK.Editor;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunArtifactWriterFailureTests
    {
        [Fact]
        public void ManifestWriterFailsWithoutLeavingTempFilesWhenTargetCannotBeReplaced()
        {
            var root = CreateTempDirectory("manifest-write-failure");
            try
            {
                Directory.CreateDirectory(Path.Combine(root, TerunManifestWriter.ManifestJsonFileName));

                var error = Record.Exception(() => TerunManifestWriter.WriteManifestFiles(
                    root,
                    new[] { Member() },
                    "2026-01-01T00:00:00Z"));

                AssertWriteFailure(error);
                Assert.Empty(Directory.GetFileSystemEntries(root, "*.tmp-*", SearchOption.AllDirectories));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public void SchemaInfoWriterFailsWithoutLeavingTempFilesWhenTargetCannotBeReplaced()
        {
            var root = CreateTempDirectory("schema-info-write-failure");
            try
            {
                Directory.CreateDirectory(Path.Combine(root, TerunSchemaInfoWriter.SchemaInfoFileName));
                var manifest = TerunManifestBuilder.Build(new[] { Member() });

                var error = Record.Exception(() => TerunSchemaInfoWriter.WriteGeneratedInfoFilesWithResult(root, manifest));

                AssertWriteFailure(error);
                Assert.Empty(Directory.GetFileSystemEntries(root, "*.tmp-*", SearchOption.AllDirectories));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        private static void AssertWriteFailure(Exception error)
        {
            Assert.NotNull(error);
            Assert.True(
                error is IOException || error is UnauthorizedAccessException,
                "Expected an IO failure but got: " + error);
        }

        private static TerunManifestMember Member()
            => new TerunManifestMember(
                "Demo", "Robot", "_speed", "field", "System.Single",
                isValueType: true, isArray: false, elementTypeName: "",
                topic: "/speed", hz: 10f, schemaName: "",
                policy: (int)TerunPolicy.FixedRate, tolerance: 0f);

        private static string CreateTempDirectory(string label)
        {
            var path = Path.Combine(Path.GetTempPath(), "terun-" + label + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }
    }
}
