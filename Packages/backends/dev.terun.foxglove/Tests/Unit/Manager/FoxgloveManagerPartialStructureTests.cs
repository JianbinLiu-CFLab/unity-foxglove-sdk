// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 140I2 FoxgloveManager structure checks.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Manager
{
    [Trait("Phase", "140I2")]
    [Trait("Domain", "Harness")]
    public sealed class FoxgloveManagerPartialStructureTests
    {
        [Fact]
        public void ServiceAndParameterFacadeLivesInFocusedPartial()
        {
            const string servicesPath = "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Services.cs";
            const string servicesMetaPath = servicesPath + ".meta";

            Assert.True(File.Exists(PathOf(servicesPath)), servicesPath + " should exist.");
            Assert.True(File.Exists(PathOf(servicesMetaPath)), servicesMetaPath + " should exist.");

            var meta = Text(servicesMetaPath);

            Assert.True(HasValidUnityGuid(meta), servicesMetaPath + " should have a valid Unity GUID.");
            Assert.True(HasTopLevelYamlKey(meta, "MonoImporter:"), servicesMetaPath + " should use MonoImporter.");
        }

        [Fact]
        public void ClientEventQueueLivesInFocusedPartial()
        {
            const string clientEventsPath = "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.ClientEvents.cs";
            const string clientEventsMetaPath = clientEventsPath + ".meta";

            Assert.True(File.Exists(PathOf(clientEventsPath)), clientEventsPath + " should exist.");
            Assert.True(File.Exists(PathOf(clientEventsMetaPath)), clientEventsMetaPath + " should exist.");

            var meta = Text(clientEventsMetaPath);

            Assert.True(HasValidUnityGuid(meta), clientEventsMetaPath + " should have a valid Unity GUID.");
            Assert.True(HasTopLevelYamlKey(meta, "MonoImporter:"), clientEventsMetaPath + " should use MonoImporter.");
        }

        private static bool HasTopLevelYamlKey(string yaml, string key)
            => yaml.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
                .Any(line => string.Equals(line, key, StringComparison.Ordinal));

        private static string Text(string relativePath)
        {
            var path = PathOf(relativePath);
            Assert.True(File.Exists(path), relativePath + " should exist at " + path);
            return File.ReadAllText(path);
        }

        private static string PathOf(string relativePath)
            => Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static bool HasValidUnityGuid(string meta)
        {
            const string prefix = "guid:";
            foreach (var rawLine in meta.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var line = rawLine.Trim();
                if (!line.StartsWith(prefix, StringComparison.Ordinal))
                    continue;

                var guid = line.Substring(prefix.Length).Trim();
                if (guid.Length != 32)
                    return false;

                for (var i = 0; i < guid.Length; i++)
                {
                    var c = guid[i];
                    var isHex = (c >= '0' && c <= '9')
                                || (c >= 'a' && c <= 'f')
                                || (c >= 'A' && c <= 'F');
                    if (!isHex)
                        return false;
                }

                return true;
            }

            return false;
        }

        private static string RepoRoot
        {
            get
            {
                var dir = new DirectoryInfo(AppContext.BaseDirectory);
                while (dir != null)
                {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git"))
                    || File.Exists(Path.Combine(dir.FullName, ".git")))
                        return dir.FullName;

                    dir = dir.Parent;
                }

                Assert.Fail("Could not locate repository root from " + AppContext.BaseDirectory);
                return string.Empty;
            }
        }
    }
}
