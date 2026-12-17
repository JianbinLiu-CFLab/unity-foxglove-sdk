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

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "174-002")]
    [Trait("Domain", "Harness")]
    public sealed class SourceGeneratorDecompositionTests
    {
        [Fact]
        public void SourceGeneratorCompileSurfacesIncludeSplitFiles()
        {
            var runtimeProject = TestSources.Runtime("FoxgloveSdk.Tests.csproj");
            var testSurface = TestSources.Text("Packages/dev.unity2foxglove.sdk/Tests/FoxgloveSdk.TestSurface.props");

            var runtimeProjectDoc = XDocument.Parse(runtimeProject);
            Assert.True(runtimeProjectDoc.Descendants().Attributes()
                .Any(a => a.Value.Replace('\\', '/').EndsWith("Editor/SourceGenerators/src/**/*.cs", StringComparison.Ordinal)));
            Assert.Contains("Editor/SourceGenerators/src/**/*.cs", testSurface.Replace('\\', '/'), StringComparison.Ordinal);
        }

        [Fact]
        public void SourceGeneratorCoreResponsibilitiesAreSplit()
        {
            var main = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/src/FoxgloveLogSourceGenerator.cs");
            var models = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/src/FoxgloveLogSourceGenerator.Models.cs");
            var diagnostics = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/src/FoxgloveLogSourceGenerator.Diagnostics.cs");
            var descriptor = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/src/FoxRunDescriptorCarrierEmitter.cs");
            var typeHelpers = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/src/FoxService/FoxServiceRoslynTypeHelpers.cs");
            var dto = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/src/FoxService/FoxServiceRoslynDtoValidator.cs");
            var schema = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/src/FoxService/FoxServiceRoslynSchemaBuilder.cs");

            Assert.DoesNotContain("private sealed class ServiceMethodData", main, StringComparison.Ordinal);
            Assert.DoesNotContain("private sealed class MemberData", main, StringComparison.Ordinal);
            Assert.DoesNotContain("private static class Diags", main, StringComparison.Ordinal);
            Assert.DoesNotContain("private static string DescriptorCarrierSource", main, StringComparison.Ordinal);
            Assert.DoesNotContain("private static IEnumerable<ServiceDiagnostic> ValidateServiceDtoType", main, StringComparison.Ordinal);
            Assert.DoesNotContain("private static FoxServiceSchemaModel BuildServiceSchema", main, StringComparison.Ordinal);

            Assert.Contains("internal sealed class ServiceMethodData", models, StringComparison.Ordinal);
            Assert.Contains("public void AppendRoslynMembers", models, StringComparison.Ordinal);
            Assert.Contains("internal static class Diags", diagnostics, StringComparison.Ordinal);
            Assert.Contains("UnknownFoxRunDiagnostic", diagnostics, StringComparison.Ordinal);
            Assert.Contains("internal static class FoxRunDescriptorCarrierEmitter", descriptor, StringComparison.Ordinal);
            Assert.Contains("EscapeStringLiteral", descriptor, StringComparison.Ordinal);
            Assert.Contains("internal static class FoxServiceRoslynTypeHelpers", typeHelpers, StringComparison.Ordinal);
            Assert.Contains("InheritedAndDeclaredMembers", typeHelpers, StringComparison.Ordinal);
            Assert.Contains("using static Unity.FoxgloveSDK.SourceGenerators.FoxServiceRoslynTypeHelpers", dto, StringComparison.Ordinal);
            Assert.Contains("using static Unity.FoxgloveSDK.SourceGenerators.FoxServiceRoslynTypeHelpers", schema, StringComparison.Ordinal);
            Assert.Contains("internal static class FoxServiceRoslynDtoValidator", dto, StringComparison.Ordinal);
            Assert.Contains("validatedTypes", dto, StringComparison.Ordinal);
            Assert.Contains("internal static class FoxServiceRoslynSchemaBuilder", schema, StringComparison.Ordinal);
            Assert.Contains("FoxServiceSchemaModel Build", schema, StringComparison.Ordinal);
        }

        [Fact]
        public void ProviderAnalyzerSharedSemanticsMatchCoreFallbacks()
        {
            foreach (var root in new[]
                     {
                         "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunDescriptor",
                         "Packages/dev.unity2foxglove.ros2forunity/Editor/SourceGenerators/src/Shared",
                         "Packages/dev.unity2foxglove.ros2bridge/Editor/SourceGenerators/src/Shared",
                     })
            {
                var validatorRoot = CSharpSyntaxTree.ParseText(TestSources.Text(root + "/FoxRunGenerationModelValidator.cs")).GetRoot();
                var modelRoot = CSharpSyntaxTree.ParseText(TestSources.Text(root + "/FoxRunGenerationModel.cs")).GetRoot();

                Assert.True(validatorRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(c => SyntaxFactory.AreEquivalent(
                        c,
                        SyntaxFactory.ParseExpression("AddError(diagnostics, \"FOXRUN008\", member, \"FoxRun topic is required.\")"))));
                Assert.True(modelRoot.DescendantNodes().OfType<ArrowExpressionClauseSyntax>()
                    .Any(arrow => SyntaxFactory.AreEquivalent(
                        arrow.Expression,
                        SyntaxFactory.ParseExpression("!IsNonFinite(value) && value > 0f ? value : 10f"))));
            }
        }

        [Fact]
        public void FoxRunGenerationValidatorsRemainByteForByteIdentical()
        {
            var paths = new[]
            {
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunDescriptor/FoxRunGenerationModelValidator.cs",
                "Packages/dev.unity2foxglove.ros2forunity/Editor/SourceGenerators/src/Shared/FoxRunGenerationModelValidator.cs",
                "Packages/dev.unity2foxglove.ros2bridge/Editor/SourceGenerators/src/Shared/FoxRunGenerationModelValidator.cs"
            };
            var expected = TestSources.Text(paths[0]);

            foreach (var path in paths.Skip(1))
                Assert.Equal(expected, TestSources.Text(path));
        }
    }
}
