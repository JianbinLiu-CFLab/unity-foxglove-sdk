// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Components
// Purpose: Roslyn AST contract for FoxgloveSystemInfoPublisher manager availability guard.

using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Components
{
    [Trait("Domain", "Components")]
    public sealed class SystemInfoPublisherContractsTests
    {
        [Fact]
        public void SystemInfoPublisherUpdateChecksManagerAvailability()
        {
            var full = Path.Combine(
                TestRepoRootLocator.FindRepoRoot(),
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxgloveSystemInfoPublisher.cs".Replace('/', Path.DirectorySeparatorChar));
            var sysInfoRoot = CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetRoot();
            var update = sysInfoRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Update");
            Assert.True(update.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.Equal("void", update.ReturnType.ToString());
            Assert.True(update.DescendantNodes().OfType<IfStatementSyntax>().Any(ifs =>
                ifs.Condition.ToString() == "!EnsureManagerAvailable()"
                && ifs.Statement is ReturnStatementSyntax));
        }
    }
}
