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
    public sealed class TerunCodegenTraversalContractsTests
    {
        [Fact]
        public void TerunCodegenSharedTraversalContractsHold()
        {
            var codegenRoot = Parse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunCodeGenerator.cs");
            var codegenCls = codegenRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "TerunCodeGenerator");
            Assert.True(HasExactMods(codegenCls, SyntaxKind.PublicKeyword, SyntaxKind.StaticKeyword, SyntaxKind.PartialKeyword));

            var memberDataRoot = Parse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunMemberData.cs");
            var memberDataCls = memberDataRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "MemberData");
            Assert.True(HasExactMods(memberDataCls, SyntaxKind.PublicKeyword, SyntaxKind.SealedKeyword));

            var scannerRoot = Parse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunAssemblyScanner.cs");
            var combinedScan = SingleMethod(scannerRoot, "ScanTerunMembersAndServices");
            Assert.True(HasExactMods(combinedScan, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword));
            Assert.Equal("TerunAndServiceScanResult", combinedScan.ReturnType.ToString());
            Assert.True(CallsSharedTraversal(combinedScan));
            Assert.False(HasGetAssembliesCall(combinedScan));

            var memberScan = SingleMethod(scannerRoot, "ScanTerunMembers");
            Assert.True(HasExactMods(memberScan, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword));
            Assert.Equal("TerunScanResult", memberScan.ReturnType.ToString());
            Assert.True(CallsSharedTraversal(memberScan));
            Assert.False(HasGetAssembliesCall(memberScan));

            var sharedTraversal = SingleMethod(scannerRoot, "VisitLoadedTerunComponentTypes");
            Assert.True(HasExactMods(sharedTraversal, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword));
            Assert.Equal("void", sharedTraversal.ReturnType.ToString());
            Assert.True(HasGetAssembliesCall(sharedTraversal));
            Assert.True(sharedTraversal.DescendantNodes().OfType<CatchClauseSyntax>()
                .Any(cc => cc.Declaration?.Type.ToString() == "ReflectionTypeLoadException"));

            var loadedTypes = SingleMethod(scannerRoot, "LoadedTerunComponentTypes");
            Assert.True(loadedTypes.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "typeof(MonoBehaviour).IsAssignableFrom"
                && inv.ArgumentList.Arguments.Count == 1
                && inv.ArgumentList.Arguments[0].ToString() == "type"));

            var validatorRoot = Parse("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunServiceValidator.cs");
            var scanService = SingleMethod(validatorRoot, "ScanServiceType");
            Assert.True(HasExactMods(scanService, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword));
            Assert.Equal("List<TerunServiceSourceEmitter.ServiceMethod>", scanService.ReturnType.ToString());
            var validateService = SingleMethod(validatorRoot, "ValidateServiceMethod");
            Assert.True(HasExactMods(validateService, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword));
            Assert.Equal("void", validateService.ReturnType.ToString());
        }

        private static bool CallsSharedTraversal(MethodDeclarationSyntax method)
            => method.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "VisitLoadedTerunComponentTypes"
                && inv.ArgumentList.Arguments.Count >= 1
                && inv.ArgumentList.Arguments[0].ToString() == "ignoreReflectionTypeLoadExceptions");

        private static bool HasGetAssembliesCall(SyntaxNode scope)
            => scope.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "AppDomain.CurrentDomain.GetAssemblies");

        private static MethodDeclarationSyntax SingleMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static bool HasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
            => member.Modifiers.Select(m => m.Kind()).OrderBy(k => k)
                .SequenceEqual(expected.OrderBy(k => k));

        private static SyntaxNode Parse(string relativePath)
            => CSharpSyntaxTree.ParseText(
                File.ReadAllText(Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)))).GetRoot();
    }
}
