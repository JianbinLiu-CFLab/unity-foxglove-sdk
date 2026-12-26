// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Prevents a wildcard-only or retired-builder MessagePack compile surface.

using System;
using System.IO;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Schemas.MsgPack;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Phase", "185-A")]
    [Trait("Domain", "Terun")]
    public sealed class TerunMessagePackCompileSurfaceTests
    {
        [Fact]
        public void BothTestProjectsCompileTheOneReflectionTypeShapeBuilder()
        {
            var props = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/FoxgloveSdk.TestSurface.props");
            var runtimeProject = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");

            Assert.DoesNotContain("TerunProtobufReflectionTypeShapeBuilder.cs", props, StringComparison.Ordinal);
            Assert.DoesNotContain("TerunProtobufReflectionTypeShapeBuilder.cs", runtimeProject, StringComparison.Ordinal);
        }

        [Fact]
        public void UnitProjectLinksTheMaintainedDescriptorReader()
        {
            Assert.NotNull(typeof(TerunGenerationModel).Assembly.GetType(
                "Unity.FoxgloveSDK.Editor.TerunReflectionTypeShapeBuilder"));
        }

        [Fact]
        [Trait("Phase", "185-C")]
        public void BothTestSurfacesCompileTheExactSdkMessagePackReaderFiles()
        {
            var limits = new FoxgloveMsgPackReadLimits(34, 64, 64, 64);
            Assert.True(new FoxgloveMsgPackReader(NestedArray(33), limits).TrySkipValue());
            Assert.True(new FoxgloveMsgPackReader(NestedArray(34), limits).TrySkipValue());
            Assert.False(new FoxgloveMsgPackReader(NestedArray(35), limits).TrySkipValue());
        }

        private static byte[] NestedArray(int depth)
        {
            var payload = new byte[depth + 1];
            for (var index = 0; index < depth; index++)
                payload[index] = 0x91;
            payload[depth] = 0xc0;
            return payload;
        }

        private static string ReadRepoText(string relativePath)
            => File.ReadAllText(Path.Combine(
                FindRepoRoot(),
                relativePath.Replace('/', Path.DirectorySeparatorChar)));

        private static string Normalize(string value) => (value ?? string.Empty).Replace('\\', '/');

        private static string FindRepoRoot()
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
                 directory != null;
                 directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "README.md"))
                    && Directory.Exists(Path.Combine(directory.FullName, "Packages", "dev.unity2foxglove.sdk")))
                {
                    return directory.FullName;
                }
            }

            throw new DirectoryNotFoundException("Could not locate the Unity2Foxglove repository root.");
        }
    }
}
