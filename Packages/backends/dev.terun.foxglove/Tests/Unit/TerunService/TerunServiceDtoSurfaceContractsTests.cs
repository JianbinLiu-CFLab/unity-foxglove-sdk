// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.TerunService
{
    [Trait("Domain", "TerunService")]
    public sealed class TerunServiceDtoSurfaceContractsTests
    {
        [Fact]
        public void TerunServiceDtoTypeShapeAndCiSafeRunnerContractsHold()
        {
            var genCsproj = XDocument.Load(RepoPath(
                "Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/FoxgloveLogSourceGenerator.csproj"));
            Assert.Contains(
                genCsproj.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => ((string)e.Attribute("Include") ?? string.Empty).Contains("TerunServiceDtoValidation", StringComparison.Ordinal));

            var reflVal = Parse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunServiceDtoReflectionValidator.cs");
            Assert.Contains(
                reflVal.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "validatedTypes");

            var typeShape = Parse("Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunTypeShape.cs");
            Assert.Contains(
                typeShape.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.Identifier.ValueText == "TerunTypeShape");
        }

        [Fact]
        public void ServiceReflectionCacheContractsHold()
        {
            var svcValidator = Parse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunServiceValidator.cs");
            Assert.Contains(
                svcValidator.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => HasExactMods(f, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword, SyntaxKind.ReadOnlyKeyword)
                    && f.Declaration.Type.ToString() == "PropertyInfo"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "IsByRefLikeProperty"));
            var isByRefLike = SingleMethod(svcValidator, "IsByRefLike");
            Assert.Contains(
                isByRefLike.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression) && b.ToString() == "IsByRefLikeProperty != null");
            Assert.Contains(
                isByRefLike.DescendantNodes().OfType<CastExpressionSyntax>(),
                c => c.Type.ToString() == "bool" && c.Expression.ToString() == "IsByRefLikeProperty.GetValue(type)");

            var dtoMembers = Parse(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunServiceDtoValidation/TerunServiceDtoReflectionMembers.cs");
            var serializable = SingleMethod(dtoMembers, "SerializableMembers");
            Assert.Contains(
                serializable.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "members" && v.Initializer?.Value.ToString() == "current.GetMembers(flags)");
            Assert.Contains(
                serializable.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Array.Sort"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "members"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "CompareMemberOrder");
            var isIgnored = SingleMethod(dtoMembers, "IsIgnored");
            Assert.Contains(
                isIgnored.DescendantNodes().OfType<ForEachStatementSyntax>(),
                f => f.Identifier.ValueText == "attribute"
                    && f.Expression.ToString() == "member.GetCustomAttributes(false)");

            var schemaBuilder = Parse(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunServiceSchema/TerunServiceSchemaReflectionBuilder.cs");
            var buildMethod = schemaBuilder.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Build" && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.Contains(
                buildMethod.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "typeKey" && v.Initializer?.Value.ToString() == "FullTypeName(type)");
            var fullTypeName = SingleMethod(schemaBuilder, "FullTypeName");
            Assert.Contains(
                fullTypeName.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.ToString() == "(type.FullName ?? type.Name).Replace('+', '.')");
        }

        private static bool HasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
            => member.Modifiers.Select(m => m.Kind()).OrderBy(k => k)
                .SequenceEqual(expected.OrderBy(k => k));

        private static MethodDeclarationSyntax SingleMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static string RepoPath(string relativePath)
            => Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static CompilationUnitSyntax Parse(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(RepoPath(relativePath))).GetCompilationUnitRoot();
    }
}
