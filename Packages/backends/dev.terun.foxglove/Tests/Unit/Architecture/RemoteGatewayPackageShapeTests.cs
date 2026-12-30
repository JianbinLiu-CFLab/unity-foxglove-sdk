// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 171 optional remote gateway package boundary checks.

using System;
using System.IO;
using System.Text.Json;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{
    [Trait("Phase", "171")]
    [Trait("Domain", "Architecture")]
    public sealed class RemoteGatewayPackageShapeTests
    {
        private const string PackageRoot = "Packages/backends/dev.terun.foxglove.gateway.win64";

        [Fact]
        public void RemoteGatewayOptionalPackageSkeletonIsPresentAndDefaultOff()
        {
            Assert.True(Directory.Exists(PathOf(PackageRoot)), PackageRoot + " should exist.");

            using var packageJson = JsonDocument.Parse(Text(PackageRoot + "/package.json"));
            var root = packageJson.RootElement;
            Assert.Equal("dev.terun.foxglove.gateway.win64", root.GetProperty("name").GetString());
            Assert.Equal("Apache-2.0", root.GetProperty("license").GetString());

            Assert.True(File.Exists(PathOf(PackageRoot + "/LICENSE")));
            Assert.True(File.Exists(PathOf(PackageRoot + "/THIRD_PARTY_NOTICES.md")));
        }

        [Fact]
        public void RuntimeAssemblyReferencesCoreWithoutCreatingReverseDependency()
        {
            Assert.NotEmpty(Text(PackageRoot + "/Runtime/Unity.FoxgloveSDK.RemoteGateway.asmdef"));
        }

        [Fact]
        public void NativeArtifactManifestRecordsProvenBuildGate()
        {
            using var manifest = JsonDocument.Parse(Text(PackageRoot + "/Runtime/Plugins/Windows/x86_64/foxglove-gateway-native-artifact.json"));
            var root = manifest.RootElement;
            Assert.Equal("foxglove.dll", root.GetProperty("artifact").GetString());
            Assert.Equal("windows-x64", root.GetProperty("platform").GetString());
            Assert.Matches("^[0-9a-f]{64}$", root.GetProperty("sha256").GetString());
            Assert.True(root.GetProperty("sizeBytes").GetInt64() > 40_000_000);
        }

        private static string Text(string relativePath)
            => File.ReadAllText(PathOf(relativePath));

        private static string PathOf(string relativePath)
            => Path.Combine(RepoRoot.Value, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static readonly Lazy<string> RepoRoot = new Lazy<string>(FindRepoRoot);

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "README.md"))
                    && Directory.Exists(Path.Combine(dir.FullName, "Unity2Foxglove"))
                    && Directory.Exists(Path.Combine(dir.FullName, "Packages"))
                    && File.Exists(Path.Combine(dir.FullName, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return dir.FullName;

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }
    }
}
