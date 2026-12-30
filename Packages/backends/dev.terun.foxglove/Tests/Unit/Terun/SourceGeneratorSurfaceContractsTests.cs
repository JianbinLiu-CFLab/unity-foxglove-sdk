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

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class SourceGeneratorSurfaceContractsTests
    {
        [Fact]
        public void SourceGeneratorSurfaceContractsHold()
        {
            var propsDoc = XDocument.Parse(ReadText("Packages/backends/dev.terun.foxglove/Tests/FoxgloveSdk.TestSurface.props"));
            Assert.True(propsDoc.Descendants().Attributes()
                .Any(a => a.Value.Replace('\\', '/').EndsWith("Editor/SourceGenerators/src/**/*.cs", StringComparison.Ordinal)));

            var modelsRoot = Parse("Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/src/FoxgloveLogSourceGenerator.Models.cs");
            var serviceMethodClass = FindClass(modelsRoot, "ServiceMethodData");
            AssertMods(serviceMethodClass.Modifiers, SyntaxKind.InternalKeyword, SyntaxKind.SealedKeyword);
            var appendMembers = FindMethod(modelsRoot, "AppendRoslynMembers");
            AssertMods(appendMembers.Modifiers, SyntaxKind.PublicKeyword);
            Assert.Equal("void", appendMembers.ReturnType.ToString());

            var diagsRoot = Parse("Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/src/FoxgloveLogSourceGenerator.Diagnostics.cs");
            var diagsClass = FindClass(diagsRoot, "Diags");
            AssertMods(diagsClass.Modifiers, SyntaxKind.InternalKeyword, SyntaxKind.StaticKeyword);
            var unknownDiag = FindMethod(diagsClass, "UnknownTerunDiagnostic");
            AssertMods(unknownDiag.Modifiers, SyntaxKind.PublicKeyword, SyntaxKind.StaticKeyword);
            Assert.Equal("DiagnosticDescriptor", unknownDiag.ReturnType.ToString());

            var carrierRoot = Parse("Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/src/TerunDescriptorCarrierEmitter.cs");
            var carrierClass = FindClass(carrierRoot, "TerunDescriptorCarrierEmitter");
            AssertMods(carrierClass.Modifiers, SyntaxKind.InternalKeyword, SyntaxKind.StaticKeyword);
            var escapeLit = FindMethod(carrierClass, "EscapeStringLiteral");
            AssertMods(escapeLit.Modifiers, SyntaxKind.PublicKeyword, SyntaxKind.StaticKeyword);
            Assert.Equal("string", escapeLit.ReturnType.ToString());

            var typeHelpersRoot = Parse("Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/src/TerunService/TerunServiceRoslynTypeHelpers.cs");
            var typeHelpersClass = FindClass(typeHelpersRoot, "TerunServiceRoslynTypeHelpers");
            AssertMods(typeHelpersClass.Modifiers, SyntaxKind.InternalKeyword, SyntaxKind.StaticKeyword);
            var inheritedMembers = FindMethod(typeHelpersClass, "InheritedAndDeclaredMembers");
            AssertMods(inheritedMembers.Modifiers, SyntaxKind.PublicKeyword, SyntaxKind.StaticKeyword);

            var dtoRoot = Parse("Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/src/TerunService/TerunServiceRoslynDtoValidator.cs");
            Assert.True(HasUsingStatic(dtoRoot, "Unity.FoxgloveSDK.SourceGenerators.TerunServiceRoslynTypeHelpers"));
            var dtoClass = FindClass(dtoRoot, "TerunServiceRoslynDtoValidator");
            AssertMods(dtoClass.Modifiers, SyntaxKind.InternalKeyword, SyntaxKind.StaticKeyword);
            Assert.True(dtoClass.DescendantNodes().OfType<LocalDeclarationStatementSyntax>()
                .Any(l => l.Declaration.Variables.Any(v => v.Identifier.ValueText == "validatedTypes")));

            var schemaRoot = Parse("Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/src/TerunService/TerunServiceRoslynSchemaBuilder.cs");
            Assert.True(HasUsingStatic(schemaRoot, "Unity.FoxgloveSDK.SourceGenerators.TerunServiceRoslynTypeHelpers"));
            var schemaClass = FindClass(schemaRoot, "TerunServiceRoslynSchemaBuilder");
            AssertMods(schemaClass.Modifiers, SyntaxKind.InternalKeyword, SyntaxKind.StaticKeyword);
            Assert.True(schemaClass.Members.OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "Build" && m.ReturnType.ToString() == "TerunServiceSchemaModel"));
        }

        private static bool HasUsingStatic(SyntaxNode root, string target)
            => root.DescendantNodes().OfType<UsingDirectiveSyntax>()
                .Any(u => !u.StaticKeyword.IsKind(SyntaxKind.None) && u.Name != null && u.Name.ToString() == target);

        private static void AssertMods(SyntaxTokenList mods, params SyntaxKind[] expected)
        {
            foreach (var kind in expected)
                Assert.True(mods.Any(m => m.IsKind(kind)), $"Missing modifier {kind} in [{mods}]");
        }

        private static ClassDeclarationSyntax FindClass(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == name);

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static SyntaxNode Parse(string relativePath)
            => CSharpSyntaxTree.ParseText(ReadText(relativePath)).GetRoot();

        private static string ReadText(string relativePath)
        {
            var full = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return File.ReadAllText(full);
        }
    }
}
