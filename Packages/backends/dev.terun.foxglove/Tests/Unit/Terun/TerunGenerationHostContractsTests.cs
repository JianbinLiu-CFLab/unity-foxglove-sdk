// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST contracts for Terun Roslyn source generator hot paths and Editor assembly discovery.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

using Unity.FoxgloveSDK.UnitTests.Harness;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    /// <summary>
    /// Verifies structural contracts for Terun Roslyn generator allocation-free hot paths,
    /// exception filters, descriptor carrier emission, and Editor assembly discovery.
    /// </summary>
    [Trait("Domain", "Terun")]
    public sealed class TerunGenerationHostContractsTests
    {
        private const string GeneratorDecomposed =
            "Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/src/FoxgloveLogSourceGenerator/";

        /// <summary>
        /// Verifies candidate filtering, semantic attribute matching, member appending,
        /// constant parsing catch filters, service grouping, diagnostic locations, and
        /// descriptor chunking/escaping in the Roslyn source generator.
        /// </summary>
        [Fact]
        public void RoslynGeneratorHotPathAndReviewContractsHold()
        {
            var candidateTree = ParseTree(GeneratorDecomposed + "FoxgloveLogSourceGenerator.Discovery.cs");
            var isTerunCandidate = FindMethod(candidateTree, "IsTerunCandidate");
            Assert.Contains(isTerunCandidate.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.GreaterThanExpression)
                    && b.Left.ToString().EndsWith("AttributeLists.Count", StringComparison.Ordinal)
                    && b.Right.ToString() == "0");

            var extractionTree = ParseTree(GeneratorDecomposed + "FoxgloveLogSourceGenerator.Members.cs");
            var extractMember = FindMethod(extractionTree, "ExtractMember");
            Assert.Contains(extractMember.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression)
                    && b.Left.ToString() == "attribute.AttributeClass?.ToDisplayString()"
                    && b.Right.ToString() == "AttrFullName");
            Assert.Contains(extractMember.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression)
                    && b.Left.ToString() == "attribute.AttributeClass?.ToDisplayString()"
                    && b.Right.ToString() == "FieldAttrFullName");

            var modelsTree = ParseTree("Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/src/FoxgloveLogSourceGenerator.Models.cs");
            var toRoslynMembers = FindMethod(modelsTree, "ToRoslynMembers");
            Assert.Contains(toRoslynMembers.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "AppendRoslynMembers"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "result");

            var generateTree = ParseTree(GeneratorDecomposed + "FoxgloveLogSourceGenerator.Generation.cs");
            var generate = FindMethod(generateTree, "Generate");
            Assert.Contains(generate.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "members"
                    && v.Initializer?.Value is ObjectCreationExpressionSyntax obj
                    && obj.Type.ToString() == "List<TerunRoslynGenerationMember>");
            Assert.Contains(generate.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "item.AppendRoslynMembers"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "members");
            var locationFor = FindMethod(generateTree, "LocationFor");
            Assert.Contains(locationFor.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "DiagnosticDeclaringType"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "diagnostic");
            Assert.Contains(locationFor.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.CoalesceExpression)
                    && SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("location ?? Location.None")));

            var utilitiesTree = ParseTree(GeneratorDecomposed + "FoxgloveLogSourceGenerator.Utilities.cs");
            VerifyConstantReadCatchFilter(FindMethod(utilitiesTree, "TryReadFloatConstant"), requireAllThree: true);
            VerifyConstantReadCatchFilter(FindMethod(utilitiesTree, "TryReadIntConstant"), requireAllThree: false);

            var servicesTree = ParseTree(GeneratorDecomposed + "FoxgloveLogSourceGenerator.Services.cs");
            var generateServices = FindMethod(servicesTree, "GenerateServices");
            Assert.Contains(generateServices.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "servicesByName"
                    && v.Initializer?.Value is ObjectCreationExpressionSyntax obj
                    && obj.Type.ToString() == "Dictionary<string, List<ServiceMethodData>>"
                    && obj.ArgumentList?.Arguments.Count == 1
                    && obj.ArgumentList.Arguments[0].Expression.ToString() == "StringComparer.Ordinal");

            var descriptorTree = ParseTree("Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/src/TerunDescriptorCarrierEmitter.cs");
            var chunked = FindMethod(descriptorTree, "ChunkedDescriptorCarrierSource");
            Assert.Contains(chunked.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText.EndsWith("public static readonly string DescriptorJson = string.Concat(", StringComparison.Ordinal));
            var escape = FindMethod(descriptorTree, "EscapeStringLiteral");
            Assert.Contains(escape.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "char.IsHighSurrogate"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "ch");
            Assert.Contains(escape.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "char.IsLowSurrogate"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "ch");
        }

        /// <summary>
        /// Verifies the Editor Terun generator preserves AppDomain loaded-assembly discovery,
        /// shared MonoBehaviour traversal, ReflectionTypeLoadException handling, and fail-closed
        /// Player source generation.
        /// </summary>
        [Fact]
        public void EditorGeneratorAssemblyDiscoveryContractsHold()
        {
            var generatorTree = ParseTree("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunCodeGenerator.cs");
            var scannerTree = ParseTree("Packages/backends/dev.terun.foxglove/Editor/Terun/TerunAssemblyScanner.cs");

            var collectTypes = FindMethod(generatorTree, "CollectTerunTypes");
            Assert.Contains(collectTypes.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "AppDomain.CurrentDomain.GetAssemblies"
                    && i.ArgumentList.Arguments.Count == 0);
            Assert.Contains(collectTypes.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "LoadedTerunComponentTypes"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "asm");
            Assert.Contains(collectTypes.DescendantNodes().OfType<CatchClauseSyntax>(),
                c => c.Declaration?.Type.ToString() == "ReflectionTypeLoadException");

            var generateSources = generatorTree.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "GenerateSourceFiles" && m.ParameterList.Parameters.Count == 2);
            Assert.Contains(generateSources.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ScanTerunMembersAndServices"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].NameColon?.Name.Identifier.ValueText == "ignoreReflectionTypeLoadExceptions"
                    && i.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.FalseLiteralExpression));

            var loadedTypes = FindMethod(scannerTree, "LoadedTerunComponentTypes");
            Assert.Contains(loadedTypes.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "typeof(MonoBehaviour).IsAssignableFrom"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "type");

            var scanMembers = FindMethod(scannerTree, "ScanTerunMembers");
            Assert.Contains(scanMembers.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "VisitLoadedTerunComponentTypes"
                    && i.ArgumentList.Arguments.Count >= 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "ignoreReflectionTypeLoadExceptions");

            var sharedTraversal = FindMethod(scannerTree, "VisitLoadedTerunComponentTypes");
            Assert.Contains(sharedTraversal.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "AppDomain.CurrentDomain.GetAssemblies"
                    && i.ArgumentList.Arguments.Count == 0);
            Assert.Contains(sharedTraversal.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "LoadedTerunComponentTypes"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "asm");
            Assert.Contains(sharedTraversal.DescendantNodes().OfType<CatchClauseSyntax>(),
                c => c.Declaration?.Type.ToString() == "ReflectionTypeLoadException");
        }

        private static void VerifyConstantReadCatchFilter(MethodDeclarationSyntax method, bool requireAllThree)
        {
            var catchClause = method.DescendantNodes().OfType<CatchClauseSyntax>().Single();
            Assert.NotNull(catchClause.Filter);
            var types = catchClause.Filter.FilterExpression.DescendantNodesAndSelf()
                .OfType<BinaryExpressionSyntax>()
                .Where(b => b.IsKind(SyntaxKind.IsExpression) && b.Left.ToString() == "exception")
                .Select(b => b.Right.ToString())
                .ToArray();
            Assert.Contains("OverflowException", types);
            if (requireAllThree)
            {
                Assert.Contains("InvalidCastException", types);
                Assert.Contains("FormatException", types);
            }
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string methodName)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == methodName);
        }

        private static CompilationUnitSyntax ParseTree(string relativePath)
        {
            var text = File.ReadAllText(ResolveFile(relativePath));
            return CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        }

        private static string ResolveFile(string relativePath)
        {
            var explicitRoot = Environment.GetEnvironmentVariable("UNITY2FOXGLOVE_REPO_ROOT");
            var dir = !string.IsNullOrWhiteSpace(explicitRoot)
                ? new DirectoryInfo(Path.GetFullPath(explicitRoot))
                : new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git"))
                    || File.Exists(Path.Combine(dir.FullName, ".git")))
                {
                    return Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                }

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root for " + relativePath);
        }
    }
}
