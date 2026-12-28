// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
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
    public sealed class RuntimeValidationSurfaceAndRegistryWiringContractsTests
    {
        private static readonly string P45RvRepoRoot = P45RvFindRepoRoot();

        [Fact]
        public void TerunServiceDtoTypeShapeAndCiSafeRunnerContractsHold()
        {
            var genCsproj = XDocument.Load(P45RvPath(
                "Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/FoxgloveLogSourceGenerator.csproj"));
            Assert.Contains(
                genCsproj.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => ((string)e.Attribute("Include") ?? string.Empty).Contains("TerunServiceDtoValidation", StringComparison.Ordinal));

            var reflVal = P45RvParse("Packages/dev.unity2foxglove.sdk/Editor/Terun/TerunServiceDtoReflectionValidator.cs");
            Assert.Contains(
                reflVal.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "validatedTypes");

            var typeShape = P45RvParse("Packages/dev.unity2foxglove.sdk/Editor/Shared/TerunDescriptor/TerunTypeShape.cs");
            Assert.Contains(
                typeShape.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.Identifier.ValueText == "TerunTypeShape");

            var programTrees = P45RvParseWithPartials("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Program.cs");
            Assert.Contains(
                programTrees.SelectMany(t => t.DescendantNodes().OfType<LiteralExpressionSyntax>()),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == "--all-ci-safe");
            Assert.Contains(
                programTrees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>()),
                m => m.Identifier.ValueText == "RunAllCiSafeValidations");

            var registryTrees = P45RvParseWithPartials("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Assert.Contains(
                registryTrees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>()),
                m => m.Identifier.ValueText == "CiSafeValidations");
            P45RvAssertCiEntry(registryTrees[0], "--phase164-55", "Phase164_55Validation.Validate", expectNotDefault: true);

            var csproj = XDocument.Load(P45RvPath("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            var compiled = csproj.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include") ?? string.Empty)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var expected in new[]
            {
                "TerunServiceDtoSerializationAnalyzerValidation.cs",
                "Phase164_55Validation.cs",
                "TerunWireHardeningValidation.cs",
                "TerunServiceDtoGraphWalkerConvergenceValidation.cs",
                "ValidationRegistryDescriptiveNamesValidation.cs"
            })
            {
                Assert.Contains(expected, compiled);
            }
        }

        [Fact]
        public void RuntimeValidationProjectCompileAndRegistryWiringContractsHold()
        {
            var csproj = XDocument.Load(P45RvPath("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            var compiled = csproj.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include") ?? string.Empty)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var expected in new[]
            {
                "Phase105Validation.cs",
                "Phase107Validation.cs",
                "Phase115BValidation.cs",
                "Phase115HValidation.cs",
                "Phase116Validation.cs",
                "Phase139BValidation.cs",
                "Phase143Validation.cs",
                "Phase163_49Validation.cs",
                "Phase163_50Validation.cs",
                "Phase163_51Validation.cs",
                "Phase163_52Validation.cs",
                "Phase163_54Validation.cs",
                "Phase163_55Validation.cs",
                "Phase164_28Validation.cs",
                "Phase164_33Validation.cs"
            })
            {
                Assert.Contains(expected, compiled);
            }

            var registryTree = P45RvParse("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            P45RvAssertCiEntry(registryTree, "--phase115b", "Phase115BValidation.Validate", expectNotDefault: false);
            P45RvAssertCiEntry(registryTree, "--phase163-49", "Phase163_49Validation.Validate", expectNotDefault: false);
            P45RvAssertCiEntry(registryTree, "--phase163-50", "Phase163_50Validation.Validate", expectNotDefault: false);
            P45RvAssertCiEntry(registryTree, "--phase163-51", "Phase163_51Validation.Validate", expectNotDefault: false);
            P45RvAssertCiEntry(registryTree, "--phase163-52", "Phase163_52Validation.Validate", expectNotDefault: false);
            P45RvAssertCiEntry(registryTree, "--phase163-54", "Phase163_54Validation.Validate", expectNotDefault: true);
            P45RvAssertCiEntry(registryTree, "--phase163-55", "Phase163_55Validation.Validate", expectNotDefault: true);
        }

        private static void P45RvAssertCiEntry(
            CompilationUnitSyntax registryTree,
            string flag,
            string targetMethod,
            bool expectNotDefault)
        {
            Assert.Contains(
                registryTree.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Ci"
                    && i.ArgumentList.Arguments.Any(a => a.Expression is LiteralExpressionSyntax l
                        && l.IsKind(SyntaxKind.StringLiteralExpression)
                        && l.Token.ValueText == flag)
                    && i.ArgumentList.Arguments.Any(a => a.Expression.ToString() == targetMethod)
                    && (!expectNotDefault || i.ArgumentList.Arguments.Any(a =>
                        a.NameColon?.Name.Identifier.ValueText == "includeInDefault"
                        && a.Expression.IsKind(SyntaxKind.FalseLiteralExpression))));
        }

        private static string P45RvPath(string relativePath)
            => Path.Combine(P45RvRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static CompilationUnitSyntax P45RvParse(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(P45RvPath(relativePath))).GetCompilationUnitRoot();

        private static List<CompilationUnitSyntax> P45RvParseWithPartials(string relativePath)
        {
            var full = P45RvPath(relativePath);
            var list = new List<CompilationUnitSyntax>
            {
                CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetCompilationUnitRoot()
            };
            var dir = Path.GetDirectoryName(full);
            var stem = Path.GetFileNameWithoutExtension(full);
            if (dir != null)
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.Ordinal))
                    list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(sibling)).GetCompilationUnitRoot());
                var decomposed = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposed))
                {
                    foreach (var part in Directory.GetFiles(decomposed, "*.cs", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
                        list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(part)).GetCompilationUnitRoot());
                }
            }
            return list;
        }

        private static string P45RvFindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
