// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Terun generator tolerance preservation and nested object lowering test.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Text;
using System;
using Foxglove.Schemas;
using Foxglove;
using Google.Protobuf;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.SourceGenerators;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunNestedToleranceTests
    {
        [Fact]
                public void TerunGeneratorPreservesToleranceAndLowersNestedObjects()
                {
                    const string epsilonSource = @"
        using Terun;
        public partial class EpsilonProbe
        {
            [Terun(""/debug/epsilon/integer"", Policy = TerunPolicy.Change, Tolerance = 1)]
            public float integerLiteral;
            [Terun(""/debug/epsilon/float"", Policy = TerunPolicy.Change, Tolerance = 1f)]
            public float floatLiteral;
        }";
                    var epsilonSources = RunGenerator(epsilonSource, "EpsilonProbeAsm", out var epsilonDiagnostics);
                    Assert.DoesNotContain(epsilonDiagnostics, d => d.Severity == DiagnosticSeverity.Error);
                    var epsilonModel = ReadDescriptorModel(epsilonSources);
                    var epsilonMembers = epsilonModel.Types.SelectMany(t => t.Members).ToList();
                    Assert.Contains(epsilonMembers, m => m.Topic == "/debug/epsilon/integer" && Math.Abs(m.Tolerance - 1f) < 0.000001f);
                    Assert.Contains(epsilonMembers, m => m.Topic == "/debug/epsilon/float" && Math.Abs(m.Tolerance - 1f) < 0.000001f);

                    var invalidNested = new TerunGenerationModel(new[]
                    {
                        new TerunGenerationType("Demo", "NestedProbe", new[]
                        {
                            new TerunGenerationMember("Demo", "NestedProbe", "nestedPayload", "field", "Demo.NestedProbe.NestedPayload", "Demo.NestedProbe.NestedPayload", false, false, "", "/debug/nested", 10f, "", 0, 0f, "Roslyn", 1, "")
                        })
                    });
                    Assert.Contains(TerunGenerationModelValidator.Validate(invalidNested), d => d.Id == "TERUN006" && d.Severity == "Error");

                    const string nestedSource = @"
        using Terun;
        public partial class NestedProbe
        {
            public sealed class NestedPayload { public int count; }
            [Terun(""/debug/nested/object"")]
            public NestedPayload nestedPayload;
        }";
                    var nestedSources = RunGenerator(nestedSource, "NestedProbeAsm", out var nestedDiagnostics);
                    Assert.DoesNotContain(nestedDiagnostics, d => d.Severity == DiagnosticSeverity.Error);
                    var descriptorJson = ReadDescriptorJson(nestedSources);
                    Assert.Contains("\"typeShape\":{\"kind\":\"Object\"", descriptorJson, StringComparison.Ordinal);
                    Assert.Contains("\"memberName\":\"count\"", descriptorJson, StringComparison.Ordinal);
                    Assert.Contains("\"canonicalType\":\"int32\"", descriptorJson, StringComparison.Ordinal);
                }

        private static TerunGenerationModel ReadDescriptorModel(GeneratedSourceResult[] sources)
                    => Unity.FoxgloveSDK.Tests.TerunGenerationDescriptorJsonReader.Read(ReadDescriptorJson(sources));

        private static string ReadDescriptorJson(GeneratedSourceResult[] sources)
                {
                    var descriptor = sources.FirstOrDefault(s => s.HintName == "TerunGeneratedDescriptorInfo.g.cs");
                    var match = descriptor.HintName == null ? Match.Empty : Regex.Match(descriptor.SourceText.ToString(), "DescriptorJson = \"(?<json>.*)\";");
                    Assert.True(match.Success);
                    return Regex.Unescape(match.Groups["json"].Value);
                }

        private static GeneratedSourceResult[] RunGenerator(string source, string assemblyName, out Diagnostic[] diagnostics)
                {
                    var tpa = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string)
                        .Split(Path.PathSeparator)
                        .Select(p => MetadataReference.CreateFromFile(p))
                        .Concat(new[] { MetadataReference.CreateFromFile(typeof(TerunAttribute).Assembly.Location) })
                        .ToArray();
                    var compilation = CSharpCompilation.Create(
                        assemblyName,
                        new[] { CSharpSyntaxTree.ParseText(source, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9)) },
                        tpa,
                        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
                    GeneratorDriver driver = CSharpGeneratorDriver.Create(
                        new ISourceGenerator[] { new FoxgloveLogSourceGenerator().AsSourceGenerator() },
                        parseOptions: CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9));
                    driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out var diag);
                    diagnostics = diag.ToArray();
                    return driver.GetRunResult().Results.SelectMany(r => r.GeneratedSources).ToArray();
                }
    }
}
