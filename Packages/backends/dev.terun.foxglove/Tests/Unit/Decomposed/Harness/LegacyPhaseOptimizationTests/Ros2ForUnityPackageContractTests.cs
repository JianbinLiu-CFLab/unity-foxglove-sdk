// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 140-21/22/23/24/27 legacy phase optimization checks.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{

    [Trait("Phase", "140-24")]
    [Trait("Domain", "Harness")]
    public sealed class Ros2ForUnityPackageContractTests
    {
        private const string ManifestPath =
            "Packages/dev.unity2foxglove.ros2forunity/Compliance/ros2-for-unity-adoption-manifest.json";

        [Fact]
        public void ComplianceHashesAreLowercase()
        {
            using var manifest = StructuredConfigContract.LoadJsonDocument(ManifestPath);
            var hashes = ReadHashes(manifest.RootElement).ToArray();

            Assert.True(hashes.Length >= 2);
            Assert.All(hashes, hash =>
            {
                Assert.Equal(64, hash.Length);
                Assert.Equal(hash.ToLowerInvariant(), hash);
                Assert.Equal(32, Convert.FromHexString(hash).Length);
            });
        }

        [Fact]
        public void LyricalNoticesHashMatchesManifest()
        {
            using var manifest = StructuredConfigContract.LoadJsonDocument(ManifestPath);
            var runtime = Assert.Single(
                manifest.RootElement.GetProperty("supportedRuntimePackages").EnumerateArray(),
                item => item.GetProperty("runtimeId").GetString() == "r2fu-lyrical-win64");
            var notices = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/dev.unity2foxglove.ros2forunity/Compliance/r2fu-lyrical-win64-runtime-notices.md");
            var hashRow = Assert.Single(notices.TableRows, row => row.Cells[0] == "SHA-256");

            Assert.Equal(runtime.GetProperty("artifactSha256").GetString(), hashRow.Cells[1].Trim('`'));
        }

        private static IEnumerable<string> ReadHashes(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Array)
                return element.EnumerateArray().SelectMany(ReadHashes);
            if (element.ValueKind != JsonValueKind.Object)
                return Enumerable.Empty<string>();
            return element.EnumerateObject().SelectMany(property =>
                property.Name == "artifactSha256" || property.Name == "releaseAssetSha256"
                    ? new[] { property.Value.GetString() }
                    : ReadHashes(property.Value));
        }
    }
}
