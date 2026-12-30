// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/TerunService
// Purpose: Deterministic DTO memoization and TerunService non-MonoBehaviour contract tests (Plan 229B WS-4).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.TerunService
{
    /// <summary>
    /// Verifies deterministic DTO graph memoization across both Reflection and Roslyn validators
    /// (zero timing dependency) and TerunServiceHub non-reflection dispatch contracts.
    /// </summary>
    [Trait("Domain", "TerunService")]
    public sealed class TerunServiceHubAndDtoMemoizationContractTests
    {
        public sealed class SharedWarningSubDto
        {
            public int WritableValue { get; set; }
            public int ReadOnlyFlag { get; }
        }

        public sealed class DuplicateSubDtoRequest
        {
            public SharedWarningSubDto First { get; set; }
            public SharedWarningSubDto Second { get; set; }
        }

        [Fact]
        public void ReflectionDtoValidatorMemoizesValidatedSubtypesAndEmitsSingleWarningForSharedSubDto()
        {
            var diagnostics = TerunServiceDtoReflectionValidator.Validate(
                typeof(DuplicateSubDtoRequest),
                TerunServiceDtoSide.Request,
                "/plan229b/memo_reflection");

            Assert.DoesNotContain(diagnostics, d => !d.IsWarning);
            var warning = Assert.Single(diagnostics);
            Assert.True(warning.IsWarning);
            Assert.Contains("First.ReadOnlyFlag", warning.Path, StringComparison.Ordinal);
        }

        [Fact]
        public void RoslynDtoValidatorMemoizesCleanValidatedSubtypesInDiamondDagAndShortCircuitsVisitedTypes()
        {
            const string source = @"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace Demo.Plan229B.ServiceMemo
{
    public sealed class CleanLeafDto { public int Value { get; set; } }
    public sealed class DiamondL5 { public CleanLeafDto A { get; set; } public CleanLeafDto B { get; set; } public CleanLeafDto C { get; set; } public CleanLeafDto D { get; set; } }
    public sealed class DiamondL4 { public DiamondL5 A { get; set; } public DiamondL5 B { get; set; } public DiamondL5 C { get; set; } public DiamondL5 D { get; set; } }
    public sealed class DiamondL3 { public DiamondL4 A { get; set; } public DiamondL4 B { get; set; } public DiamondL4 C { get; set; } public DiamondL4 D { get; set; } }
    public sealed class DiamondL2 { public DiamondL3 A { get; set; } public DiamondL3 B { get; set; } public DiamondL3 C { get; set; } public DiamondL3 D { get; set; } }
    public sealed class DiamondL1 { public DiamondL2 A { get; set; } public DiamondL2 B { get; set; } public DiamondL2 C { get; set; } public DiamondL2 D { get; set; } }
    public sealed class DiamondRootRequest { public DiamondL1 A { get; set; } public DiamondL1 B { get; set; } public DiamondL1 C { get; set; } public DiamondL1 D { get; set; } }

    public sealed class SharedWarnSubDto
    {
        public int WritableValue { get; set; }
        public int ReadOnlyFlag { get; }
    }

    public sealed class MemoResponse { public bool Ok { get; set; } }

    public partial class MemoServiceHost
    {
        [TerunService(""/plan229b/memo_roslyn"", Type = ""plan229b/Memo"", RequestSchemaName = ""plan229b.DiamondReq"", ResponseSchemaName = ""plan229b.MemoRes"")]
        public MemoResponse Handle(DiamondRootRequest request) => new MemoResponse { Ok = true };
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";

            var tree = CSharpSyntaxTree.ParseText(source, path: "Plan229BServiceMemo.cs");
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator)
                .Append(typeof(TerunServiceAttribute).Assembly.Location)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(path => MetadataReference.CreateFromFile(path));

            var compilation = CSharpCompilation.Create(
                "Plan229BServiceMemoProbe",
                new[] { tree },
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            // 1. Public generator run on a 6-level 4-way clean diamond DAG (4^6 = 4,096 paths if unmemoized).
            var generator = new FoxgloveLogSourceGenerator();
            GeneratorDriver driver = CSharpGeneratorDriver.Create(generator);
            driver = driver.RunGenerators(compilation);
            var result = driver.GetRunResult();

            Assert.DoesNotContain(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
            Assert.DoesNotContain(result.Diagnostics, d => d.Id.StartsWith("TERUNSERVICE", StringComparison.Ordinal));

            // 2. Direct deterministic memoization check on TerunServiceRoslynDtoValidator.ValidateServiceDtoType:
            // clean subtype populates validatedTypes, and pre-seeded validatedTypes short-circuits re-traversal.
            var validatorType = typeof(FoxgloveLogSourceGenerator).Assembly.GetType(
                "Unity.FoxgloveSDK.SourceGenerators.TerunServiceRoslynDtoValidator",
                throwOnError: true);
            var validateMethod = validatorType.GetMethod(
                "ValidateServiceDtoType",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(validateMethod);

            var cleanLeaf = compilation.GetTypeByMetadataName("Demo.Plan229B.ServiceMemo.CleanLeafDto");
            var warnSub = compilation.GetTypeByMetadataName("Demo.Plan229B.ServiceMemo.SharedWarnSubDto");
            Assert.NotNull(cleanLeaf);
            Assert.NotNull(warnSub);

            var validatedTypes = new HashSet<string>(StringComparer.Ordinal);
            var diagnostics = new List<TerunServiceDtoDiagnostic>();
            validateMethod.Invoke(null, new object[]
            {
                cleanLeaf,
                TerunServiceDtoRules.RequestSide,
                "Request",
                cleanLeaf,
                diagnostics,
                new HashSet<string>(StringComparer.Ordinal),
                validatedTypes,
                0
            });
            Assert.Empty(diagnostics);
            Assert.Contains(cleanLeaf.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), validatedTypes);

            var warnKey = warnSub.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            var seeded = new HashSet<string>(StringComparer.Ordinal) { warnKey };
            var skippedDiagnostics = new List<TerunServiceDtoDiagnostic>();
            validateMethod.Invoke(null, new object[]
            {
                warnSub,
                TerunServiceDtoRules.RequestSide,
                "Request",
                warnSub,
                skippedDiagnostics,
                new HashSet<string>(StringComparer.Ordinal),
                seeded,
                0
            });
            Assert.Empty(skippedDiagnostics);

            var unseededDiagnostics = new List<TerunServiceDtoDiagnostic>();
            validateMethod.Invoke(null, new object[]
            {
                warnSub,
                TerunServiceDtoRules.RequestSide,
                "Request",
                warnSub,
                unseededDiagnostics,
                new HashSet<string>(StringComparer.Ordinal),
                new HashSet<string>(StringComparer.Ordinal),
                0
            });
            Assert.Single(unseededDiagnostics, d => d.IsWarning && d.Path.Contains("ReadOnlyFlag", StringComparison.Ordinal));
        }

        [Fact]
        public void FoxgloveServiceHubSourcesDoNotUseMethodInfoReflectionInvoke()
        {
            var repoRoot = LocateTerunServiceRepoRoot();
            var terunServiceDir = Path.Combine(
                repoRoot, "Packages", "backends", "dev.terun.foxglove", "Runtime", "Components", "TerunService");
            var hubFiles = Directory.GetFiles(terunServiceDir, "FoxgloveServiceHub*.cs", SearchOption.AllDirectories);
            Assert.NotEmpty(hubFiles);

            foreach (var file in hubFiles)
            {
                var root = CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot();
                var reflectionInvokes = root.DescendantNodes()
                    .OfType<MemberAccessExpressionSyntax>()
                    .Where(m => m.Name.Identifier.ValueText == "Invoke"
                                && m.Expression.ToString().Contains("MethodInfo", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(reflectionInvokes);
            }
        }

        private static string LocateTerunServiceRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
