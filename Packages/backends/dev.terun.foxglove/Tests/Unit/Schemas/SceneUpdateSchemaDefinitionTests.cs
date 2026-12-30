// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: SceneUpdate JSON schema embedding guard.

using System;
using System.IO;
using System.Text;
using Foxglove.Schemas;
using Unity.FoxgloveSDK.Schemas;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    [Trait("Phase", "173-001")]
    [Trait("Domain", "Schemas")]
    public sealed class SceneUpdateSchemaDefinitionTests
    {
        [Fact]
        public void SceneUpdateSourceJsonMatchesEmbeddedRuntimeSchema()
        {
            var repoRoot = FindRepoRoot();
            var schemaPath = Path.Combine(
                repoRoot,
                "Packages",
                "backends",
                "dev.terun.foxglove",
                "Runtime",
                "Schemas",
                "Json",
                "SceneUpdate.json");
            var fileBytes = File.ReadAllBytes(schemaPath);
            var fileText = Encoding.UTF8.GetString(fileBytes);

            Assert.Equal(fileText, FoxgloveSchemaDefinitions.SceneUpdateSchema);
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "Packages", "backends", "dev.terun.foxglove"))
                    && (Directory.Exists(Path.Combine(dir.FullName, ".git"))
                        || File.Exists(Path.Combine(dir.FullName, ".git"))))
                    return dir.FullName;

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }
    }
}
