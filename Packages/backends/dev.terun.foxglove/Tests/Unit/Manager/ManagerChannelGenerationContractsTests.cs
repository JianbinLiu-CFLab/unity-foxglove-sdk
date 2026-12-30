// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Manager
// Purpose: Roslyn AST contract for Volatile.Read on FoxgloveManager channel session generation.

using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Manager
{
    [Trait("Domain", "Manager")]
    public sealed class ManagerChannelGenerationContractsTests
    {
        [Fact]
        public void ManagerChannelGenerationUsesVolatileRead()
        {
            var full = Path.Combine(
                TestRepoRootLocator.FindRepoRoot(),
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Channels.cs".Replace('/', Path.DirectorySeparatorChar));
            var channelsRoot = CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetRoot();
            Assert.True(channelsRoot.DescendantNodes().OfType<UsingDirectiveSyntax>()
                .Any(u => u.Name.ToString() == "System.Threading"));
            var validateGen = channelsRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "ValidateChannelSessionGeneration");
            Assert.True(validateGen.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "Volatile.Read"
                && inv.ArgumentList.Arguments.Count == 1
                && inv.ArgumentList.Arguments[0].ToString() == "ref _connectionState.ChannelSessionGeneration"));
        }
    }
}
