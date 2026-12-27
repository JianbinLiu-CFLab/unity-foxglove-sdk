// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Cover reviewed Editor schema and sample edge cases.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "187")]
    [Trait("Domain", "Editor schema and samples")]
    public sealed class EditorSchemaAndSampleReviewTests
    {
        [Fact]
        public void ReflectionSchemaPreservesInterfaceCollectionShape()
        {
            AssertArray(TerunServiceSchemaReflectionBuilder.Build(
                typeof(IList<int>), TerunServiceDtoRules.RequestSide));
            AssertArray(TerunServiceSchemaReflectionBuilder.Build(
                typeof(IReadOnlyList<int>), TerunServiceDtoRules.ResponseSide));
            AssertDictionary(TerunServiceSchemaReflectionBuilder.Build(
                typeof(IDictionary<string, int>), TerunServiceDtoRules.RequestSide));
            AssertDictionary(TerunServiceSchemaReflectionBuilder.Build(
                typeof(IReadOnlyDictionary<string, int>), TerunServiceDtoRules.ResponseSide));
        }

        [Fact]
        public void RoslynSchemaPreservesInterfaceCollectionShape()
        {
            const string source = @"
namespace Probe
{
    public sealed class Dto
    {
        public System.Collections.Generic.IList<int> MutableList;
        public System.Collections.Generic.IReadOnlyList<int> ReadOnlyList;
        public System.Collections.Generic.IDictionary<string, int> MutableMap;
        public System.Collections.Generic.IReadOnlyDictionary<string, int> ReadOnlyMap;
    }
}";
            var compilation = CSharpCompilation.Create(
                "SchemaProbe",
                new[] { CSharpSyntaxTree.ParseText(source) },
                TrustedPlatformReferences());
            var dto = compilation.GetTypeByMetadataName("Probe.Dto");
            Assert.NotNull(dto);

            AssertArray(BuildRoslyn(dto, "MutableList", TerunServiceDtoRules.RequestSide));
            AssertArray(BuildRoslyn(dto, "ReadOnlyList", TerunServiceDtoRules.ResponseSide));
            AssertDictionary(BuildRoslyn(dto, "MutableMap", TerunServiceDtoRules.RequestSide));
            AssertDictionary(BuildRoslyn(dto, "ReadOnlyMap", TerunServiceDtoRules.ResponseSide));
        }

        [Fact]
        public void GeneratedServiceDescriptorCacheUsesSafePublication()
        {
            new HarnessToolingEditorAndLongUptimeContractsTests()
                .EditorReviewMcapOwnershipAndLongUptimeContractsHold();
        }

        [Fact]
        public void MazeSceneBuildersEnumerateInactiveSceneRoots()
        {
            var paths = new[]
            {
                "Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Editor/Phase138MazeDemoSceneBuilder.cs",
                "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK/1.9.8/Virtual LiDAR Maze Demo/Editor/Phase138MazeDemoSceneBuilder.cs",
            };

            foreach (var path in paths)
            {
                var root = CSharpSyntaxTree.ParseText(
                    TestSources.Text(path),
                    CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_EDITOR")).GetRoot();
                var invocations = root.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
                Assert.False(invocations.Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("GameObject.Find(rootName)"))));
                Assert.True(invocations.Any(c => c.Expression is MemberAccessExpressionSyntax m
                    && m.Name.Identifier.ValueText == "GetRootGameObjects"
                    && c.ArgumentList.Arguments.Count == 0));
            }
        }

        [Fact]
        public void FullDemoPayloadPreviewBacksOffUtf8ContinuationByte()
        {
            var live = TestSources.Text(
                "Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs");
            var package = TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Samples~/FullDemoVisualization/Scripts/FoxgloveDemoSetup.cs");

            Assert.Equal(live, package);
            new HarnessToolingEditorAndLongUptimeContractsTests()
                .EditorReviewMcapOwnershipAndLongUptimeContractsHold();
        }

        [Fact]
        public void ManifestFirstPublishMoveParticipatesInRetryBoundary()
        {
            var root = CSharpSyntaxTree.ParseText(TestSources.Text(
                    "Packages/dev.unity2foxglove.sdk/Editor/Shared/SchemaManifest/Unity2FoxgloveSchemaManifestWriter.cs"))
                .GetCompilationUnitRoot();
            var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(candidate => candidate.Identifier.ValueText == "ReplaceFile");
            var firstMove = method.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(invocation => invocation.Expression.ToString() == "File.Move");

            Assert.True(firstMove.Ancestors().Any(ancestor => ancestor is TryStatementSyntax));
        }

        [Fact]
        public void ManifestSectionHashWritersRejectNullSectionsByName()
        {
            Assert.Equal("section", Assert.Throws<ArgumentNullException>(
                () => Unity2FoxgloveSchemaManifestJsonWriter.WriteTerunSectionHashInput(null)).ParamName);
            Assert.Equal("section", Assert.Throws<ArgumentNullException>(
                () => Unity2FoxgloveSchemaManifestJsonWriter.WriteProtobufRegistrySectionHashInput(null)).ParamName);
            Assert.Equal("section", Assert.Throws<ArgumentNullException>(
                () => Unity2FoxgloveSchemaManifestJsonWriter.WriteSdkTypedPublishersSectionHashInput(null)).ParamName);
        }

        private static TerunServiceSchemaModel BuildRoslyn(
            INamedTypeSymbol dto,
            string fieldName,
            string side)
        {
            var field = dto.GetMembers(fieldName).OfType<IFieldSymbol>().Single();
            return TerunServiceRoslynSchemaBuilder.Build(field.Type, side, 0);
        }

        private static void AssertArray(TerunServiceSchemaModel model)
        {
            Assert.Equal("array", model.JsonType);
            Assert.NotNull(model.Element);
            Assert.Equal("integer", model.Element.JsonType);
        }

        private static void AssertDictionary(TerunServiceSchemaModel model)
        {
            Assert.Equal("object", model.JsonType);
            Assert.NotNull(model.AdditionalProperties);
            Assert.Equal("integer", model.AdditionalProperties.JsonType);
        }

        private static IEnumerable<MetadataReference> TrustedPlatformReferences()
        {
            var trusted = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES");
            Assert.False(string.IsNullOrEmpty(trusted));
            return trusted.Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path));
        }
    }
}
