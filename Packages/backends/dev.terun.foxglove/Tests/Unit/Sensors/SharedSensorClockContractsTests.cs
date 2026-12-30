// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class SharedSensorClockContractsTests
    {
        [Fact]
        public void SharedSensorClockOverflowClampContractHolds()
        {
            var clockRoot = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(
                TestSources.RepoRoot,
                "Packages", "backends", "dev.terun.foxglove", "Runtime", "Components", "Manager", "FoxgloveSharedSensorClock.cs")))
                .GetRoot();
            Assert.True(clockRoot.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(b =>
                b.IsKind(SyntaxKind.GreaterThanExpression)
                && b.Left.ToString() == "deltaNs"
                && b.Right.ToString() == "ulong.MaxValue"));
        }
    }
}
