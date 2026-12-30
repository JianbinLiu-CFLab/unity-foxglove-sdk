// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunTypeIdentityContractsTests
    {
        [Fact]
        public void TerunTypeIdentityProjectAndFixtureContractsHold()
        {
            var memberRoot = Parse(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/Decomposed/TerunGenerationModel/GenerationMember.cs");
            foreach (var fieldName in new[] { "EmissionTypeName", "RawObservedTypeName" })
            {
                var field = memberRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                    .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == fieldName));
                Assert.True(HasExactMods(field, SyntaxKind.PublicKeyword, SyntaxKind.ReadOnlyKeyword), fieldName);
                Assert.Equal("string", field.Declaration.Type.ToString());
            }
            var toTopicMember = memberRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "ToTopicMember");
            var topicMemberCreation = toTopicMember.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                .Single(oc => oc.Type.ToString() == "FoxgloveSourceEmitter.TopicMember");
            Assert.Equal("MemberName", topicMemberCreation.ArgumentList.Arguments[0].Expression.ToString());
            Assert.Equal("EmissionTypeName", topicMemberCreation.ArgumentList.Arguments[1].Expression.ToString());

            var comparerRoot = Parse(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationDescriptorComparer.cs");
            Assert.Contains(
                comparerRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "CompareSemantic"
                    && inv.ArgumentList.Arguments.Count == 5
                    && inv.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax lit
                    && lit.Token.ValueText == "emissionTypeName"
                    && inv.ArgumentList.Arguments[2].Expression.ToString() == "left.EmissionTypeName"
                    && inv.ArgumentList.Arguments[3].Expression.ToString() == "right.EmissionTypeName");

            Assert.True(File.Exists(RepoPath(
                "Packages/backends/dev.terun.foxglove/Tests/Unit/TestHelpers/TerunGenerationDescriptorJsonReader.cs")));

            var fixtureRoot = Parse(
                "Packages/backends/dev.terun.foxglove/Tests/Unit/TestHelpers/Fixtures/TerunGenerationModelFixture.cs",
                "TERUN_FIXTURE_EXTRA");
            var fixtureClass = fixtureRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "TerunGenerationModelFixture");
            Assert.Contains(fixtureClass.Members.OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Nested");
            foreach (var (fieldName, fieldType) in new[]
            {
                ("_samples", "float[]"),
                ("_sampleList", "List<float>"),
                ("_optionalCount", "int?"),
                ("_nested", "Nested"),
                ("_position", "UnityEngine.Vector3")
            })
            {
                var field = fixtureClass.Members.OfType<FieldDeclarationSyntax>()
                    .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == fieldName));
                Assert.Equal(fieldType, field.Declaration.Type.ToString());
            }
        }

        private static CompilationUnitSyntax Parse(string relativePath, params string[] preprocessorSymbols)
        {
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(RepoPath(relativePath)), options);
            Assert.DoesNotContain(tree.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
            return tree.GetCompilationUnitRoot();
        }

        private static bool HasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
            => member.Modifiers.Select(m => m.Kind()).OrderBy(k => k)
                .SequenceEqual(expected.OrderBy(k => k));

        private static string RepoPath(string relativePath)
            => Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
    }
}
