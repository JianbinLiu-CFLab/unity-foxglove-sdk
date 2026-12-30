// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 174-002 source generator decomposition checks.

using System;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

using Unity.FoxgloveSDK.UnitTests.Harness;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Phase", "174-002")]
    [Trait("Domain", "Terun")]
    public sealed class SourceGeneratorSharedParityTests
    {
        [Fact]
        public void SourceGeneratorCompileSurfacesIncludeSplitFiles()
        {
            var testSurface = TestSources.Text("Packages/backends/dev.terun.foxglove/Tests/FoxgloveSdk.TestSurface.props");

            var testSurfaceDoc = XDocument.Parse(testSurface);
            Assert.True(testSurfaceDoc.Descendants().Attributes()
                .Any(a => a.Value.Replace('\\', '/').EndsWith("Editor/SourceGenerators/src/**/*.cs", StringComparison.Ordinal)));
        }

        [Fact]
        public void ProviderAnalyzerSharedSemanticsMatchCoreFallbacks()
        {
            foreach (var root in new[]
                     {
                         "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor",
                         "Packages/ros2/dev.terun.ros2.native/Editor/SourceGenerators/src/Shared",
                         "Packages/ros2/dev.terun.ros2.bridge/Editor/SourceGenerators/src/Shared",
                     })
            {
                var validatorRoot = CSharpSyntaxTree.ParseText(TestSources.Text(root + "/TerunGenerationModelValidator.cs")).GetRoot();
                var modelRoot = CSharpSyntaxTree.ParseText(TestSources.Text(root + "/TerunGenerationModel.cs")).GetRoot();

                Assert.True(validatorRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(c => SyntaxFactory.AreEquivalent(
                        c,
                        SyntaxFactory.ParseExpression("AddError(diagnostics, \"TERUN008\", member, \"Terun topic is required.\")"))));
                Assert.True(modelRoot.DescendantNodes().OfType<ArrowExpressionClauseSyntax>()
                    .Any(arrow => SyntaxFactory.AreEquivalent(
                        arrow.Expression,
                        SyntaxFactory.ParseExpression("!IsNonFinite(value) && value > 0f ? value : 10f"))));
            }
        }

        [Fact]
        public void TerunGenerationValidatorsRemainByteForByteIdentical()
        {
            var paths = new[]
            {
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationModelValidator.cs",
                "Packages/ros2/dev.terun.ros2.native/Editor/SourceGenerators/src/Shared/TerunGenerationModelValidator.cs",
                "Packages/ros2/dev.terun.ros2.bridge/Editor/SourceGenerators/src/Shared/TerunGenerationModelValidator.cs"
            };
            var expected = TestSources.Text(paths[0]);

            foreach (var path in paths.Skip(1))
                Assert.Equal(expected, TestSources.Text(path));
        }
    }
}
