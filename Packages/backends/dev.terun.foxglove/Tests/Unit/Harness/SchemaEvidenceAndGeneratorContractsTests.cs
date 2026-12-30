// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class SchemaEvidenceAndGeneratorContractsTests
    {
        private static readonly string SchemaGenRepoRoot = SchemaGenFindRepoRoot();

        [Fact]
        public void SchemaEvidenceCachingAndManifestBuilderContractsHold()
        {
            var pathsRoot = SchemaGenParse("Packages/backends/dev.terun.foxglove/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidencePaths.cs");
            var cachedRootField = SchemaGenFindField(pathsRoot, "CachedProjectRoot");
            Assert.NotNull(cachedRootField);
            SchemaGenAssertMods(cachedRootField.Modifiers, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword, SyntaxKind.ReadOnlyKeyword);
            Assert.Equal("Lazy<string>", cachedRootField.Declaration.Type.ToString());
            var cachedRootVar = cachedRootField.Declaration.Variables.Single(v => v.Identifier.ValueText == "CachedProjectRoot");
            Assert.NotNull(cachedRootVar.Initializer);
            Assert.Equal("new Lazy<string>(ResolveProjectRoot)", cachedRootVar.Initializer.Value.ToString());

            var projectRootProp = pathsRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Single(p => p.Identifier.ValueText == "ProjectRoot");
            SchemaGenAssertMods(projectRootProp.Modifiers, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword);
            Assert.Equal("string", projectRootProp.Type.ToString());
            Assert.NotNull(projectRootProp.ExpressionBody);
            Assert.Equal("CachedProjectRoot.Value", projectRootProp.ExpressionBody.Expression.ToString());

            var settingsRoot = SchemaGenParse("Packages/backends/dev.terun.foxglove/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidenceSettings.cs");
            var cacheKeyField = SchemaGenFindField(settingsRoot, "s_resolvedRootCacheKey");
            Assert.NotNull(cacheKeyField);
            SchemaGenAssertMods(cacheKeyField.Modifiers, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword);
            Assert.Equal("string", cacheKeyField.Declaration.Type.ToString());
            var cacheKeyVar = cacheKeyField.Declaration.Variables.Single(v => v.Identifier.ValueText == "s_resolvedRootCacheKey");
            Assert.Null(cacheKeyVar.Initializer);

            var tryNorm = SchemaGenFindMethod(settingsRoot, "TryNormalizeAssetsRootCached");
            SchemaGenAssertMods(tryNorm.Modifiers, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword);
            Assert.Equal("bool", tryNorm.ReturnType.ToString());
            Assert.Equal(3, tryNorm.ParameterList.Parameters.Count);

            var drawSettings = SchemaGenFindMethod(settingsRoot, "DrawSettings");
            Assert.True(drawSettings.DescendantNodes().OfType<LocalDeclarationStatementSyntax>().Any(l =>
                l.Declaration.Variables.Any(v =>
                    v.Identifier.ValueText == "resolvedRoot"
                    && v.Initializer != null
                    && v.Initializer.Value is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "ResolveCurrentEvidenceRootCached"
                    && inv.ArgumentList.Arguments.Count == 0)));
            Assert.True(SchemaGenHasCall(drawSettings, "TryNormalizeAssetsRootCached", firstArg: "root"));
            Assert.True(
                SchemaGenHasCall(drawSettings, "System.IO.Directory.CreateDirectory", exactArgs: new[] { "resolvedRoot" })
                || SchemaGenHasCall(drawSettings, "Directory.CreateDirectory", exactArgs: new[] { "resolvedRoot" }));
            Assert.True(SchemaGenHasCall(drawSettings, "EditorUtility.RevealInFinder", exactArgs: new[] { "resolvedRoot" }));

            var builderRoot = SchemaGenParse("Packages/backends/dev.terun.foxglove/Editor/Shared/SchemaManifest/Unity2FoxgloveSchemaManifestBuilder.cs");
            var buildTerun = SchemaGenFindMethod(builderRoot, "BuildTerunSection");
            var typeLoop = buildTerun.DescendantNodes().OfType<ForEachStatementSyntax>()
                .Single(f => f.Identifier.ValueText == "type" && f.Expression.ToString() == "types");
            Assert.True(typeLoop.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.IsKind(SyntaxKind.AddAssignmentExpression)
                && a.Left.ToString() == "contracts"
                && a.Right.ToString() == "type.Contracts.Count"));
            Assert.True(typeLoop.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.IsKind(SyntaxKind.AddAssignmentExpression)
                && a.Left.ToString() == "fields"
                && a.Right.ToString() == "contract.Fields.Count"));

            Assert.True(builderRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "TerunManifestHasher.Sha256Hex"));

            var sortedField = SchemaGenFindField(builderRoot, "SortedSdkTypedPublisherEntries");
            Assert.NotNull(sortedField);
            SchemaGenAssertMods(sortedField.Modifiers, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword, SyntaxKind.ReadOnlyKeyword);
            Assert.Equal("Lazy<IReadOnlyList<Unity2FoxgloveSdkTypedPublisherEntry>>", sortedField.Declaration.Type.ToString());

            var buildSdk = SchemaGenFindMethod(builderRoot, "BuildSdkTypedPublishersSection");
            Assert.True(buildSdk.DescendantNodes().OfType<LocalDeclarationStatementSyntax>().Any(l =>
                l.Declaration.Variables.Any(v =>
                    v.Identifier.ValueText == "entries"
                    && v.Initializer != null
                    && v.Initializer.Value is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "GetSortedSdkTypedPublisherEntries"
                    && inv.ArgumentList.Arguments.Count == 0)));
            Assert.True(buildSdk.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(m => m.ToString() == "entries.Count"));

            var getSorted = SchemaGenFindMethod(builderRoot, "GetSortedSdkTypedPublisherEntries");
            Assert.True(getSorted.DescendantNodes().OfType<ReturnStatementSyntax>()
                .Any(r => r.Expression != null && r.Expression.ToString() == "SortedSdkTypedPublisherEntries.Value"));

            var buildSorted = SchemaGenFindMethod(builderRoot, "BuildSortedSdkTypedPublisherEntries");
            Assert.True(SchemaGenHasCall(buildSorted, "ValidatePublisherCatalog", exactArgs: new[] { "entries" }));

            var hasherRoot = SchemaGenParse("Packages/backends/dev.terun.foxglove/Editor/Shared/TerunManifest/TerunManifestHasher.cs");
            var sha256Hex = SchemaGenFindMethod(hasherRoot, "Sha256Hex");
            Assert.True(sha256Hex.DescendantNodes().OfType<LocalDeclarationStatementSyntax>().Any(l =>
                !l.UsingKeyword.IsKind(SyntaxKind.None)
                && l.Declaration.Variables.Any(v =>
                    v.Identifier.ValueText == "sha"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "SHA256.Create()")));
        }

        [Fact]
        public void SourceGeneratorDecompositionAndSurfaceContractsHold()
        {
            var propsDoc = XDocument.Parse(SchemaGenReadText("Packages/backends/dev.terun.foxglove/Tests/FoxgloveSdk.TestSurface.props"));
            Assert.True(propsDoc.Descendants().Attributes()
                .Any(a => a.Value.Replace('\\', '/').EndsWith("Editor/SourceGenerators/src/**/*.cs", StringComparison.Ordinal)));

            var modelsRoot = SchemaGenParse("Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/src/FoxgloveLogSourceGenerator.Models.cs");
            var serviceMethodClass = SchemaGenFindClass(modelsRoot, "ServiceMethodData");
            SchemaGenAssertMods(serviceMethodClass.Modifiers, SyntaxKind.InternalKeyword, SyntaxKind.SealedKeyword);
            var appendMembers = SchemaGenFindMethod(modelsRoot, "AppendRoslynMembers");
            SchemaGenAssertMods(appendMembers.Modifiers, SyntaxKind.PublicKeyword);
            Assert.Equal("void", appendMembers.ReturnType.ToString());

            var diagsRoot = SchemaGenParse("Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/src/FoxgloveLogSourceGenerator.Diagnostics.cs");
            var diagsClass = SchemaGenFindClass(diagsRoot, "Diags");
            SchemaGenAssertMods(diagsClass.Modifiers, SyntaxKind.InternalKeyword, SyntaxKind.StaticKeyword);
            var unknownDiag = SchemaGenFindMethod(diagsClass, "UnknownTerunDiagnostic");
            SchemaGenAssertMods(unknownDiag.Modifiers, SyntaxKind.PublicKeyword, SyntaxKind.StaticKeyword);
            Assert.Equal("DiagnosticDescriptor", unknownDiag.ReturnType.ToString());

            var carrierRoot = SchemaGenParse("Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/src/TerunDescriptorCarrierEmitter.cs");
            var carrierClass = SchemaGenFindClass(carrierRoot, "TerunDescriptorCarrierEmitter");
            SchemaGenAssertMods(carrierClass.Modifiers, SyntaxKind.InternalKeyword, SyntaxKind.StaticKeyword);
            var escapeLit = SchemaGenFindMethod(carrierClass, "EscapeStringLiteral");
            SchemaGenAssertMods(escapeLit.Modifiers, SyntaxKind.PublicKeyword, SyntaxKind.StaticKeyword);
            Assert.Equal("string", escapeLit.ReturnType.ToString());

            var typeHelpersRoot = SchemaGenParse("Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/src/TerunService/TerunServiceRoslynTypeHelpers.cs");
            var typeHelpersClass = SchemaGenFindClass(typeHelpersRoot, "TerunServiceRoslynTypeHelpers");
            SchemaGenAssertMods(typeHelpersClass.Modifiers, SyntaxKind.InternalKeyword, SyntaxKind.StaticKeyword);
            var inheritedMembers = SchemaGenFindMethod(typeHelpersClass, "InheritedAndDeclaredMembers");
            SchemaGenAssertMods(inheritedMembers.Modifiers, SyntaxKind.PublicKeyword, SyntaxKind.StaticKeyword);

            var dtoRoot = SchemaGenParse("Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/src/TerunService/TerunServiceRoslynDtoValidator.cs");
            Assert.True(SchemaGenHasUsingStatic(dtoRoot, "Unity.FoxgloveSDK.SourceGenerators.TerunServiceRoslynTypeHelpers"));
            var dtoClass = SchemaGenFindClass(dtoRoot, "TerunServiceRoslynDtoValidator");
            SchemaGenAssertMods(dtoClass.Modifiers, SyntaxKind.InternalKeyword, SyntaxKind.StaticKeyword);
            Assert.True(dtoClass.DescendantNodes().OfType<LocalDeclarationStatementSyntax>()
                .Any(l => l.Declaration.Variables.Any(v => v.Identifier.ValueText == "validatedTypes")));

            var schemaRoot = SchemaGenParse("Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/src/TerunService/TerunServiceRoslynSchemaBuilder.cs");
            Assert.True(SchemaGenHasUsingStatic(schemaRoot, "Unity.FoxgloveSDK.SourceGenerators.TerunServiceRoslynTypeHelpers"));
            var schemaClass = SchemaGenFindClass(schemaRoot, "TerunServiceRoslynSchemaBuilder");
            SchemaGenAssertMods(schemaClass.Modifiers, SyntaxKind.InternalKeyword, SyntaxKind.StaticKeyword);
            Assert.True(schemaClass.Members.OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "Build" && m.ReturnType.ToString() == "TerunServiceSchemaModel"));
        }

        private static bool SchemaGenHasUsingStatic(SyntaxNode root, string target)
            => root.DescendantNodes().OfType<UsingDirectiveSyntax>()
                .Any(u => !u.StaticKeyword.IsKind(SyntaxKind.None) && u.Name != null && u.Name.ToString() == target);

        private static void SchemaGenAssertMods(SyntaxTokenList mods, params SyntaxKind[] expected)
        {
            foreach (var kind in expected)
                Assert.True(mods.Any(m => m.IsKind(kind)), $"Missing modifier {kind} in [{mods}]");
        }

        private static FieldDeclarationSyntax SchemaGenFindField(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));

        private static ClassDeclarationSyntax SchemaGenFindClass(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == name);

        private static MethodDeclarationSyntax SchemaGenFindMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static bool SchemaGenHasCall(SyntaxNode scope, string expr, string[] exactArgs = null, string firstArg = null)
            => scope.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
            {
                if (inv.Expression.ToString() != expr)
                    return false;
                var args = inv.ArgumentList.Arguments;
                if (exactArgs != null)
                    return args.Count == exactArgs.Length && args.Select(a => a.ToString()).SequenceEqual(exactArgs);
                if (firstArg != null)
                    return args.Count >= 1 && args[0].ToString() == firstArg;
                return true;
            });

        private static SyntaxNode SchemaGenParse(string relativePath)
            => CSharpSyntaxTree.ParseText(SchemaGenReadText(relativePath)).GetRoot();

        private static string SchemaGenReadText(string relativePath)
        {
            var full = Path.Combine(SchemaGenRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return File.ReadAllText(full);
        }

        private static string SchemaGenFindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || File.Exists(Path.Combine(dir.FullName, ".git"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git")))
                    return dir.FullName;
                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }
    }
}
