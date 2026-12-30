// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Core
// Purpose: The package link.xml keeps the runtime and Newtonsoft.Json from IL2CPP stripping.

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    /// <summary>Assemblies the package link.xml preserves for IL2CPP player builds.</summary>
    [Trait("Domain", "Core")]
    public sealed class PackageLinkXmlTests
    {
        [Fact]
        public void PackageLinkXmlPreservesRuntimeAndNewtonsoftAssemblies()
        {
            var root = FindRepoRoot();
            Assert.True(root != null, "Repo root found for package link.xml preservation contract");
            var path = Path.Combine(root, "Packages", "backends", "dev.terun.foxglove", "Runtime", "link.xml");
            Assert.True(File.Exists(path), $"Package link.xml preservation contract exists at {path}");

            var preserved = XDocument.Load(path).Root.Elements("assembly")
                .Where(assembly => (string)assembly.Attribute("preserve") == "all")
                .Select(assembly => (string)assembly.Attribute("fullname"))
                .ToList();
            Assert.True(preserved.Contains("Newtonsoft.Json"), "Package link.xml preservation contract: preserves Newtonsoft.Json");
            Assert.True(preserved.Contains("Unity.FoxgloveSDK"), "Package link.xml preservation contract: preserves Unity.FoxgloveSDK");
        }

        private static string FindRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (dir != null && !File.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                dir = Path.GetDirectoryName(dir);
            return dir;
        }
    }
}
