// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class MessagePackSourceLinkContractsTests
    {
        [Fact]
        public void MessagePackCompileSurfaceLinksMaintainedFiles()
        {
            var full = Path.Combine(
                TestSources.RepoRoot,
                "Packages", "backends", "dev.terun.foxglove", "Tests", "FoxgloveSdk.TestSurface.props");
            Assert.True(File.Exists(full), "Missing file: " + full);
            var propsIncludes = XDocument.Load(full).Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => ((string)e.Attribute("Include") ?? string.Empty).Replace('\\', '/'))
                .ToArray();

            Assert.Contains(propsIncludes, p => p.EndsWith("Editor/Terun/TerunReflectionTypeShapeBuilder.cs", StringComparison.Ordinal));
            Assert.True(File.Exists(Path.Combine(
                TestSources.RepoRoot,
                "Packages/backends/dev.terun.foxglove/Tests/Unit/TestHelpers/TerunGenerationDescriptorJsonReader.cs")));

            foreach (var name in new[]
                     {
                         "../Runtime/Schemas/MsgPack/FoxgloveMsgPackWriter.cs",
                         "../Runtime/Schemas/MsgPack/FoxgloveMsgPackReader.cs",
                         "../Runtime/Schemas/MsgPack/FoxgloveMsgPackReadLimits.cs"
                     })
            {
                Assert.Contains("$(MSBuildThisFileDirectory)" + name, propsIncludes);
            }
        }
    }
}
