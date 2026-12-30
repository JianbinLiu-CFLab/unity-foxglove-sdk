// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.TerunService
{
    [Trait("Domain", "TerunService")]
    public sealed class ServiceHubInvocationTests
    {
        [Fact]
        public void FoxgloveServiceHubSourcesDoNotUseMethodInfoReflectionInvoke()
        {
            var repoRoot = TestSources.RepoRoot;
            var terunServiceDir = Path.Combine(
                repoRoot, "Packages", "backends", "dev.terun.foxglove", "Runtime", "Components", "TerunService");
            var hubFiles = Directory.GetFiles(terunServiceDir, "FoxgloveServiceHub*.cs", SearchOption.AllDirectories);
            Assert.NotEmpty(hubFiles);

            foreach (var file in hubFiles)
            {
                var root = CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot();
                var reflectionInvokes = root.DescendantNodes()
                    .OfType<MemberAccessExpressionSyntax>()
                    .Where(m => m.Name.Identifier.ValueText == "Invoke"
                                && m.Expression.ToString().Contains("MethodInfo", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(reflectionInvokes);
            }
        }
    }
}
