// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Generator, validator, model, comparer, reconciler, scanner, and compile-surface negative contracts.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed class TerunValidatorContractTests
    {
        [Fact]
        public void TerunValidatorModelComparerAndReconcilerNegativeContractsHold()
        {
            var validatorRoots = RoslynNegativeContractAssert.ParseRepositoryFileWithDecomposedAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationModelValidator.cs");
            Assert.Contains(validatorRoots, r => r.SyntaxTree.FilePath.EndsWith("TerunGenerationModelValidator.Rules.cs", StringComparison.Ordinal));
            Assert.Contains(validatorRoots, r => r.SyntaxTree.FilePath.EndsWith("TerunGenerationModelValidator.Topology.cs", StringComparison.Ordinal));
            AssertTerunValidatorContracts(validatorRoots);

            var isNativeContainer = validatorRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "IsUnityNativeContainerTypeName"))
                .ToArray();
            Assert.NotEmpty(isNativeContainer);
            foreach (var method in isNativeContainer)
                Assert.Empty(method.DescendantNodes().OfType<ImplicitArrayCreationExpressionSyntax>());

            var modelRoots = new[]
                {
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationModel.cs",
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunNormalizedScheduleTuple.cs",
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunEncodingVariantAvailability.cs",
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationType.cs",
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationMember.cs",
                }
                .SelectMany(path => RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(path))
                .ToArray();
            Assert.Contains(modelRoots, r => r.SyntaxTree.FilePath.EndsWith("TerunGenerationMember.cs", StringComparison.Ordinal));
            AssertTerunModelConstructorContracts(modelRoots);

            var selectCanonical = modelRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "SelectCanonicalSourceType"))
                .ToArray();
            Assert.NotEmpty(selectCanonical);
            RoslynNegativeContractAssert.AssertNoInvocation(
                selectCanonical,
                "NormalizeCSharpTypeName",
                inv => inv.ArgumentList.Arguments.Count == 1
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "ElementTypeName", StringComparison.Ordinal));

            var comparerRoots = ParseDecomposedAcrossProfiles(
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationDescriptorComparer.cs")
                .Concat(ParseDecomposedAcrossProfiles(
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationDescriptorComparison.cs"))
                .ToArray();
            RoslynNegativeContractAssert.AssertNoInvocation(comparerRoots, "Except");
            RoslynNegativeContractAssert.AssertNoInvocation(comparerRoots, "Intersect");

            var reconcilerRoots = ParseDecomposedAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGeneratedSourceReconciler.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                reconcilerRoots,
                "ReadAllText",
                inv => inv.Expression is MemberAccessExpressionSyntax m
                       && string.Equals(m.Expression.ToString(), "File", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Count == 1
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "path", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoUsingDirective(reconcilerRoots, "System.Linq");
        }

        [Fact]
        public void TerunCodegenScannerPreprocessAndCompileSurfaceContractsHold()
        {
            var codegenRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunCodeGenerator.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                codegenRoots,
                "WriteAllBytes",
                inv => inv.Expression is MemberAccessExpressionSyntax m
                       && string.Equals(m.Expression.ToString(), "File", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Count == 2
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "absolutePath", StringComparison.Ordinal)
                       && string.Equals(inv.ArgumentList.Arguments[1].Expression.ToString(), "sourceBytes", StringComparison.Ordinal));
            foreach (var root in codegenRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<FieldDeclarationSyntax>(), f =>
                    f.Modifiers.Any(m => m.IsKind(SyntaxKind.ConstKeyword))
                    && string.Equals(f.Declaration.Type.ToString(), "string", StringComparison.Ordinal)
                    && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "OutputDir", StringComparison.Ordinal)));
            }

            var buildPreprocessRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunBuildPreprocess.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                buildPreprocessRoots,
                "WriteAllText",
                inv => inv.Expression is MemberAccessExpressionSyntax m
                       && string.Equals(m.Expression.ToString(), "File", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Count == 2
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "linkPath", StringComparison.Ordinal)
                       && string.Equals(inv.ArgumentList.Arguments[1].Expression.ToString(), "linkXml", StringComparison.Ordinal));

            var items = StructuredConfigContract.ExtractMsBuildCompileItems(
                StructuredConfigContract.LoadXmlDocument("Packages/backends/dev.terun.foxglove/Tests/FoxgloveSdk.TestSurface.props"));
            Assert.NotEmpty(items);
            Assert.DoesNotContain(
                items.SelectMany(ExpandMsBuildIncludePaths),
                path => MatchesFileName(path, "TerunProtobufReflectionTypeShapeBuilder.cs"));

            EnforceTerunCodeGeneratorDecompositionContract();
            EnforceTerunAssemblyScannerTraversalContract();
        }

        [Fact]
        public void DecomposedValidatorAndModelContractsCatchMutations()
        {
            var cleanValidator = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class V { static readonly string[] Prefixes = { \"NativeArray\" }; void Check(object diagnostics, object member) { AddError(diagnostics, \"TERUN008\", member, \"bad\"); foreach (var prefix in Prefixes) { } } }",
                "Decomposed/TerunGenerationModelValidator/ValidationTopology.cs");
            AssertTerunValidatorContracts(cleanValidator);

            var badDiagValidator = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class V { void Check(object diagnostics, object member) { AddError(diagnostics, \"TERUN001\", member, \"bad\"); } }",
                "Decomposed/TerunGenerationModelValidator/ValidationRules.cs");
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertTerunValidatorContracts(badDiagValidator));

            var badPrefixAllocValidator = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class V { void Check() { foreach (var prefix in new[] { \"NativeArray\", \"NativeSlice\" }) { } } }",
                "Decomposed/TerunGenerationModelValidator/ValidationTopology.cs");
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertTerunValidatorContracts(badPrefixAllocValidator));

            var cleanModel = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class M { public M(string rawTypeName) : this(rawTypeName, null) {} public M(string rawTypeName, string normalized) { var x = TerunEmissionTypeNameFormatter.NormalizeCSharpTypeName(rawTypeName); } }",
                "Decomposed/TerunGenerationModel/GenerationMember.cs");
            AssertTerunModelConstructorContracts(cleanModel);

            var badModelChaining = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class M { public M(string rawTypeName) : this(rawTypeName, TerunEmissionTypeNameFormatter.NormalizeCSharpTypeName(rawTypeName)) {} public M(string rawTypeName, string normalized) {} }",
                "Decomposed/TerunGenerationModel/GenerationMember.cs");
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertTerunModelConstructorContracts(badModelChaining));

            var badQualifiedModelChaining = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(
                "class M { public M(string rawTypeName) : this(rawTypeName, Unity.FoxgloveSDK.Editor.TerunEmissionTypeNameFormatter.NormalizeCSharpTypeName(rawTypeName)) {} public M(string rawTypeName, string normalized) {} }",
                "Decomposed/TerunGenerationModel/GenerationMember.cs");
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertTerunModelConstructorContracts(badQualifiedModelChaining));
        }

        [Fact]
        public void MsBuildMultiFileIncludeExpansionDetectsForbiddenEntries()
        {
            var multiItem = new MsBuildCompileItem(
                @"TerunProtobufReflectionTypeShapeBuilder.cs;Other\ValidFile.cs",
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty);
            var expanded = ExpandMsBuildIncludePaths(multiItem).ToArray();
            Assert.Equal(2, expanded.Length);
            Assert.Contains(expanded, path => MatchesFileName(path, "TerunProtobufReflectionTypeShapeBuilder.cs"));
            Assert.DoesNotContain(expanded, path => MatchesFileName(path, "Phase140_96Validation.cs"));

            var propPrefixedItem = new MsBuildCompileItem(
                @"$(MSBuildThisFileDirectory)TerunProtobufReflectionTypeShapeBuilder.cs;$(RepoRoot)$(SubDir)Phase140_96Validation.cs",
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty);
            var propExpanded = ExpandMsBuildIncludePaths(propPrefixedItem).ToArray();
            Assert.Contains(propExpanded, path => MatchesFileName(path, "TerunProtobufReflectionTypeShapeBuilder.cs"));
            Assert.Contains(propExpanded, path => MatchesFileName(path, "Phase140_96Validation.cs"));
            Assert.False(MatchesFileName(
                "$(MSBuildThisFileDirectory)PrefixTerunProtobufReflectionTypeShapeBuilder.cs",
                "TerunProtobufReflectionTypeShapeBuilder.cs"));
        }

        private static void EnforceTerunCodeGeneratorDecompositionContract()
        {
            var codegenRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunCodeGenerator.cs");
            foreach (var root in codegenRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<ClassDeclarationSyntax>(), c =>
                    string.Equals(c.Identifier.ValueText, "MemberData", StringComparison.Ordinal));
                Assert.DoesNotContain(root.DescendantNodes().OfType<MethodDeclarationSyntax>(), m =>
                    string.Equals(m.Identifier.ValueText, "ScanTerunMembersAndServices", StringComparison.Ordinal)
                    || string.Equals(m.Identifier.ValueText, "ScanServiceType", StringComparison.Ordinal)
                    || string.Equals(m.Identifier.ValueText, "ValidateServiceMethod", StringComparison.Ordinal));
            }
        }

        private static void EnforceTerunAssemblyScannerTraversalContract()
        {
            var scannerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunAssemblyScanner.cs");
            var scanTargets = scannerRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "ScanTerunMembersAndServices")
                    .Concat(RoslynNegativeContractAssert.FindMethodsByName(r, "ScanTerunMembers")))
                .ToArray();
            Assert.NotEmpty(scanTargets);
            RoslynNegativeContractAssert.AssertNoInvocation(scanTargets, "GetAssemblies");
        }

        private static void AssertTerunValidatorContracts(IReadOnlyList<CompilationUnitSyntax> validatorRoots)
        {
            RoslynNegativeContractAssert.AssertNoInvocation(
                validatorRoots,
                "AddError",
                inv => inv.ArgumentList.Arguments.Count >= 3
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "diagnostics", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax lit
                       && lit.IsKind(SyntaxKind.StringLiteralExpression)
                       && string.Equals(lit.Token.ValueText, "TERUN001", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments[2].Expression.ToString().StartsWith("member", StringComparison.Ordinal));
            foreach (var root in validatorRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<ForEachStatementSyntax>(),
                    fe => string.Equals(fe.Identifier.ValueText, "prefix", StringComparison.Ordinal)
                          && (fe.Expression is ImplicitArrayCreationExpressionSyntax
                              || fe.Expression is ArrayCreationExpressionSyntax));
            }
        }

        private static void AssertTerunModelConstructorContracts(IReadOnlyList<CompilationUnitSyntax> modelRoots)
        {
            RoslynNegativeContractAssert.AssertNoInvocation(
                modelRoots,
                "NormalizeCSharpTypeName",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                       && string.Equals(ExtractTerminalIdentifier(ma.Expression), "TerunEmissionTypeNameFormatter", StringComparison.Ordinal)
                       && inv.ArgumentList.Arguments.Count == 1
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "rawTypeName", StringComparison.Ordinal)
                       && inv.Ancestors().OfType<ConstructorInitializerSyntax>().Any());
        }

        private static string ExtractTerminalIdentifier(ExpressionSyntax expr)
        {
            while (expr is ParenthesizedExpressionSyntax paren)
                expr = paren.Expression;

            if (expr is IdentifierNameSyntax id)
                return id.Identifier.ValueText;
            if (expr is GenericNameSyntax gen)
                return gen.Identifier.ValueText;
            if (expr is MemberAccessExpressionSyntax ma)
                return ma.Name.Identifier.ValueText;
            if (expr is AliasQualifiedNameSyntax aq)
                return aq.Name.Identifier.ValueText;
            if (expr is QualifiedNameSyntax qn)
                return qn.Right.Identifier.ValueText;
            return null;
        }

        private static IReadOnlyList<CompilationUnitSyntax> ParseDecomposedAcrossProfiles(string facadeRelativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var facadeFull = RoslynNegativeContractAssert.ResolveRepositoryFile(facadeRelativePath);
            var files = new List<string> { facadeRelativePath };
            var dir = Path.GetDirectoryName(facadeFull);
            var stem = Path.GetFileNameWithoutExtension(facadeFull);
            var decomposedDir = Path.Combine(dir, "Decomposed", stem);
            if (Directory.Exists(decomposedDir))
            {
                foreach (var child in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    files.Add(Path.GetRelativePath(repoRoot, child).Replace('\\', '/'));
                }
            }

            var result = new List<CompilationUnitSyntax>();
            foreach (var path in files)
                result.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(path));
            return result;
        }

        private static IEnumerable<string> ExpandMsBuildIncludePaths(MsBuildCompileItem item)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Include))
                yield break;

            foreach (var raw in item.Include.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var normalized = raw.Trim().Replace('\\', '/');
                if (normalized.Length > 0)
                    yield return normalized;
            }
        }

        private static string NormalizeMsBuildPathForFileNameMatch(string normalizedPath)
        {
            if (string.IsNullOrEmpty(normalizedPath))
                return string.Empty;

            var sb = new System.Text.StringBuilder(normalizedPath.Length);
            var i = 0;
            while (i < normalizedPath.Length)
            {
                if (normalizedPath[i] == '$' && i + 1 < normalizedPath.Length && normalizedPath[i + 1] == '(')
                {
                    var close = normalizedPath.IndexOf(')', i + 2);
                    if (close > i + 1)
                    {
                        sb.Append('/');
                        i = close + 1;
                        continue;
                    }
                }

                sb.Append(normalizedPath[i]);
                i++;
            }

            return sb.ToString();
        }

        private static bool MatchesFileName(string normalizedPath, string fileName)
        {
            var resolved = NormalizeMsBuildPathForFileNameMatch(normalizedPath);
            return string.Equals(resolved, fileName, StringComparison.OrdinalIgnoreCase)
                   || resolved.EndsWith("/" + fileName, StringComparison.OrdinalIgnoreCase);
        }
    }
}
