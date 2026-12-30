// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Behavioral tests for Terun Roslyn vs reflection generation-model equivalence and checked-in analyzer DLL semantic freshness.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Unity.FoxgloveSDK.Tests;
using Xunit;

using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Unity.FoxgloveSDK.UnitTests.TestHelpers.TerunGeneratorTestHarness;
namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    /// <summary>Covers cross-host Roslyn/reflection Terun model equivalence, golden emission parity, and checked-in analyzer DLL freshness.</summary>
    [Trait("Domain", "Terun")]
    public sealed class TerunAnalyzerEquivalenceTests
    {
        private const string FixtureRelativePath = "Packages/backends/dev.terun.foxglove/Tests/Unit/TestHelpers/Fixtures/TerunGenerationModelFixture.cs";
        private const string GoldenRelativePath = "Packages/backends/dev.terun.foxglove/Tests/Unit/TestHelpers/Fixtures/TerunGenerationModelFixture_Terun.golden.g.cs.txt";
        private const string AnalyzerDllRelativePath = "Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/analyzers/dotnet/cs/FoxgloveLogSourceGenerator.dll";
        private static readonly Lazy<MetadataReference[]> CachedReferences = new Lazy<MetadataReference[]>(CreateReferences);

        /// <summary>Roslyn generator source matches golden baseline, reflection model matches Roslyn descriptor and emitted code byte-for-byte, and canonical normalizer/comparer hold.</summary>
        [Fact]
        public void RoslynAndReflectionModelsMatchGoldenEmissionAndDescriptorSemantics()
        {
            var repoRoot = FindRepoRoot();
            var fixtureSource = File.ReadAllText(Path.Combine(repoRoot, FixtureRelativePath));
            var golden = File.ReadAllText(Path.Combine(repoRoot, GoldenRelativePath));

            var sourceGenerated = RunGenerator(new FoxgloveLogSourceGenerator(), fixtureSource, "TerunEquivalenceRoslyn");
            var roslynTerun = GeneratedTerunSource(sourceGenerated);
            var roslynDescriptor = ExtractDescriptorJson(sourceGenerated);
            Assert.Contains("Terun_PublishAll", roslynTerun, StringComparison.Ordinal);
            Assert.Equal(NormalizeNewlines(golden).TrimEnd(), NormalizeNewlines(roslynTerun).TrimEnd());
            Assert.DoesNotContain("new {", roslynTerun, StringComparison.Ordinal);
            Assert.Contains("new Dictionary<string, object>", roslynTerun, StringComparison.Ordinal);

            var reflectionModel = BuildReflectionModel(fixtureSource);
            var reflectionDescriptor = TerunGenerationDescriptorJsonWriter.Write(reflectionModel);
            Assert.True(JToken.DeepEquals(SemanticDescriptor(roslynDescriptor), SemanticDescriptor(reflectionDescriptor)));
            Assert.Contains(JObject.Parse(roslynDescriptor).Descendants().OfType<JProperty>(), p => p.Name == "hostKind" && string.Equals(p.Value.ToString(), "Roslyn", StringComparison.Ordinal));
            Assert.Contains(JObject.Parse(reflectionDescriptor).Descendants().OfType<JProperty>(), p => p.Name == "hostKind" && string.Equals(p.Value.ToString(), "Reflection", StringComparison.Ordinal));
            Assert.DoesNotContain(repoRoot, roslynDescriptor, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(repoRoot, reflectionDescriptor, StringComparison.OrdinalIgnoreCase);

            var roslynModel = TerunGenerationDescriptorJsonReader.Read(roslynDescriptor);
            var cmp = TerunGenerationDescriptorComparer.Compare(roslynModel, reflectionModel);
            Assert.True(cmp.IsSemanticEqual, string.Join("; ", cmp.SemanticDifferences));
            Assert.False(cmp.IsProvenanceEqual);
            Assert.Contains(cmp.ProvenanceDifferences, d => d.Contains("hostKind", StringComparison.Ordinal));

            var provLeft = new TerunGenerationModel(new[] { new TerunGenerationType("Demo", "A", new[] { new TerunGenerationMember("Demo", "A", "_value", "field", "float", true, false, string.Empty, "/a", 10f, string.Empty, (int)TerunPolicy.FixedRate, 0f, "Roslyn", 1, string.Empty) }) });
            var provRight = new TerunGenerationModel(new[] { new TerunGenerationType("Demo", "A", new[] { new TerunGenerationMember("Demo", "A", "_value", "field", "System.Single", true, false, string.Empty, "/a", 10f, string.Empty, (int)TerunPolicy.FixedRate, 0f, "Reflection", 9, string.Empty) }) });
            var provCmp = TerunGenerationDescriptorComparer.Compare(provLeft, provRight);
            Assert.True(provCmp.IsSemanticEqual);
            Assert.False(provCmp.IsProvenanceEqual);
            Assert.Contains(provCmp.ProvenanceDifferences, d => d.Contains("hostKind", StringComparison.Ordinal));
            Assert.Contains(provCmp.ProvenanceDifferences, d => d.Contains("rawTypeName", StringComparison.Ordinal));
            Assert.Contains(provCmp.ProvenanceDifferences, d => d.Contains("rawMemberOrder", StringComparison.Ordinal));
            Assert.True(ContainsTopicWithEmission(roslynModel, "/debug/list", "System.Collections.Generic.List<float>"));
            Assert.True(ContainsTopicWithEmission(reflectionModel, "/debug/list", "System.Collections.Generic.List<float>"));
            Assert.True(ContainsTopicWithEmission(roslynModel, "/debug/array", "float[]"));
            Assert.True(ContainsTopicWithEmission(roslynModel, "/debug/nullable", "int?"));
            Assert.True(ContainsTopicWithEmission(roslynModel, "/debug/vector", "UnityEngine.Vector3"));

            var reflectionType = reflectionModel.Types.Single(t => t.ClassName == "TerunGenerationModelFixture");
            var reflectionEmitted = FoxgloveSourceEmitter.EmitClass(reflectionType);
            Assert.Equal(NormalizeNewlines(roslynTerun).TrimEnd(), NormalizeNewlines(reflectionEmitted).TrimEnd());

            Assert.Equal("float32", TerunCanonicalTypeNormalizer.NormalizeTypeName("float"));
            Assert.Equal("float32", TerunCanonicalTypeNormalizer.NormalizeTypeName("System.Single"));
            Assert.Equal("int32", TerunCanonicalTypeNormalizer.NormalizeTypeName("System.Nullable`1[[System.Int32, mscorlib]]"));
            Assert.Equal("unity.vector3.float32", TerunCanonicalTypeNormalizer.NormalizeTypeName("UnityEngine.Vector3"));

            var emptyJson = TerunGenerationDescriptorJsonWriter.Write(new TerunGenerationModel(Array.Empty<TerunGenerationType>()));
            Assert.Equal(emptyJson, TerunGenerationDescriptorJsonWriter.Write(TerunGenerationDescriptorJsonReader.Read(emptyJson)));

            const string legacyV1 = "{\"descriptorVersion\":1,\"generatorVersion\":\"1.0.0\",\"types\":[{\"namespace\":\"Demo\",\"className\":\"Legacy\",\"members\":[{\"memberName\":\"_value\",\"memberKind\":\"field\",\"rawTypeName\":\"System.Single\",\"emissionTypeName\":\"float\",\"canonicalType\":\"float32\",\"topic\":\"/legacy\",\"encoding\":\"json\"}]}]}";
            var legacyErr = Assert.Throws<InvalidOperationException>(() => TerunGenerationDescriptorJsonReader.Read(legacyV1));
            Assert.Contains("Unsupported Terun generation descriptor version pair: 1/1.0.0.", legacyErr.Message, StringComparison.Ordinal);

            var diagModel = new TerunGenerationModel(new[]
            {
                new TerunGenerationType("Demo", "ListDiagnostics", new[]
                {
                    new TerunGenerationMember("Demo", "ListDiagnostics", "_list", "field", "System.Collections.Generic.List`1[[System.Single, mscorlib]]", "System.Collections.Generic.List<float>", false, true, "System.Single", "/debug/list", 10f, string.Empty, (int)TerunPolicy.FixedRate, 0f, "Reflection", 1, string.Empty),
                    new TerunGenerationMember("Demo", "ListDiagnostics", "_dict", "field", "System.Collections.Generic.Dictionary`2[[System.String, mscorlib],[System.Single, mscorlib]]", "System.Collections.Generic.Dictionary<string, float>", false, false, string.Empty, "/debug/dict", 10f, string.Empty, (int)TerunPolicy.FixedRate, 0f, "Reflection", 2, string.Empty),
                    new TerunGenerationMember("Demo", "ListDiagnostics", "_nullable", "field", "System.Nullable`1[[System.Int32, mscorlib]]", "int?", true, false, "System.Int32", "/debug/nullable", 10f, string.Empty, (int)TerunPolicy.FixedRate, 0f, "Reflection", 3, string.Empty)
                })
            });
            var diagnostics = TerunGenerationModelValidator.Validate(diagModel);
            Assert.DoesNotContain(diagnostics, d => d.Id == "TERUN007" && d.MemberName == "_list");
            Assert.Contains(diagnostics, d => d.Id == "TERUN007" && d.MemberName == "_dict");
            Assert.DoesNotContain(diagnostics, d => d.Id == "TERUN007" && d.MemberName == "_nullable");
        }

        /// <summary>Checked-in Unity analyzer DLL matches current generator source output and preserves required metadata/artifacts.</summary>
        [Fact]
        public void CheckedInAnalyzerDllMatchesSourceGeneratorSemantics()
        {
            var repoRoot = FindRepoRoot();
            var fixtureSource = File.ReadAllText(Path.Combine(repoRoot, FixtureRelativePath));
            var dllPath = Path.Combine(repoRoot, AnalyzerDllRelativePath);
            var metaPath = dllPath + ".meta";

            Assert.True(File.Exists(dllPath));
            Assert.True(File.Exists(metaPath));
            var dllBytes = File.ReadAllBytes(dllPath);
            Assert.True(BytesContainText(dllBytes, "TERUN006"));
            Assert.True(BytesContainText(dllBytes, "TerunGeneratedDescriptorInfo"));
            Assert.True(BytesContainText(dllBytes, "EmissionTypeName"));
            Assert.True(BytesContainText(dllBytes, "RawObservedTypeName"));
            Assert.Contains(File.ReadAllLines(metaPath), line => line.Contains("RoslynAnalyzer", StringComparison.Ordinal));

            var sourceGenerated = RunGenerator(new FoxgloveLogSourceGenerator(), fixtureSource, "TerunFreshnessSource");
            var checkedInGenerated = RunGenerator(LoadGeneratorFromDll(dllPath), fixtureSource, "TerunFreshnessDll");
            Assert.Equal(
                GeneratedSourceText(sourceGenerated, "TerunGeneratedDescriptorInfo.g.cs"),
                GeneratedSourceText(checkedInGenerated, "TerunGeneratedDescriptorInfo.g.cs"));
            Assert.Equal(GeneratedTerunSource(sourceGenerated), GeneratedTerunSource(checkedInGenerated));
        }

        private static IReadOnlyList<GeneratedSourceResult> RunGenerator(IIncrementalGenerator generator, string source, string assemblyName)
        {
            var compilation = CreateCompilation(source, assemblyName);
            GeneratorDriver driver = CSharpGeneratorDriver.Create(new ISourceGenerator[] { generator.AsSourceGenerator() }, parseOptions: FixtureParseOptions());
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out var diagnostics);
            var errors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
            Assert.Empty(errors);
            return driver.GetRunResult().Results.SelectMany(r => r.GeneratedSources).ToList();
        }

        private static IIncrementalGenerator LoadGeneratorFromDll(string dllPath)
        {
            var assembly = Assembly.Load(File.ReadAllBytes(Path.GetFullPath(dllPath)));
            var type = assembly.GetType("Unity.FoxgloveSDK.SourceGenerators.FoxgloveLogSourceGenerator");
            Assert.NotNull(type);
            return (IIncrementalGenerator)Activator.CreateInstance(type);
        }

        private static TerunGenerationModel BuildReflectionModel(string source)
        {
            var compilation = CreateCompilation(source, "TerunEquivalenceReflection");
            var outputPath = Path.Combine(Path.GetTempPath(), "u2f-w4c2-refl-" + Guid.NewGuid().ToString("N") + ".dll");
            try
            {
                using (var stream = File.Create(outputPath))
                {
                    var emit = compilation.Emit(stream);
                    Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
                }
                var assembly = Assembly.Load(File.ReadAllBytes(outputPath));
                var type = assembly.GetType("Unity.FoxgloveSDK.Tests.Fixtures.TerunGenerationModelFixture");
                Assert.NotNull(type);
                var members = new List<TerunReflectionGenerationMember>();
                var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                foreach (var field in type.GetFields(flags))
                    AddReflectionMembers(type, field, "field", field.FieldType, field.MetadataToken, members);
                foreach (var prop in type.GetProperties(flags))
                    AddReflectionMembers(type, prop, "property", prop.PropertyType, prop.MetadataToken, members);
                return TerunReflectionGenerationModelLowerer.Lower(members);
            }
            finally
            {
                try { if (File.Exists(outputPath)) File.Delete(outputPath); } catch { }
            }
        }

        private static void AddReflectionMembers(Type declaringType, MemberInfo member, string memberKind, Type memberType, int rawOrder, List<TerunReflectionGenerationMember> members)
        {
            foreach (var attr in CustomAttributeData.GetCustomAttributes(member).Where(d => d.AttributeType.FullName == typeof(TerunAttribute).FullName))
            {
                var topic = (string)attr.ConstructorArguments[0].Value;
                var hz = -1f; var schemaName = string.Empty; var policy = (int)TerunPolicy.FixedRate; var tolerance = 0f;
                var presence = TerunNamedArgumentPresence.None;
                foreach (var arg in attr.NamedArguments)
                {
                    switch (arg.MemberName)
                    {
                        case "Hz": hz = Convert.ToSingle(arg.TypedValue.Value); presence |= TerunNamedArgumentPresence.Hz; break;
                        case "SchemaName": schemaName = (string)arg.TypedValue.Value ?? string.Empty; presence |= TerunNamedArgumentPresence.SchemaName; break;
                        case "Policy": policy = Convert.ToInt32(arg.TypedValue.Value); presence |= TerunNamedArgumentPresence.Policy; break;
                        case "Tolerance": tolerance = Convert.ToSingle(arg.TypedValue.Value); presence |= TerunNamedArgumentPresence.Tolerance; break;
                    }
                }
                var isArray = TryGetArrayElementType(memberType, out var elementType);
                members.Add(new TerunReflectionGenerationMember(
                    declaringType.Namespace ?? string.Empty, declaringType.Name, member.Name, memberKind,
                    memberType.FullName ?? memberType.Name, TerunEmissionTypeNameFormatter.FromReflectionType(memberType),
                    isValueType: memberType.IsValueType, isArray: isArray,
                    elementTypeName: elementType == null ? string.Empty : elementType.FullName ?? elementType.Name,
                    topic: topic, schemaName: schemaName, hz: hz, policy: policy, tolerance: tolerance,
                    rawMemberOrder: rawOrder, conditionalSymbols: "TERUN_FIXTURE_EXTRA",
                    typeShape: TerunReflectionTypeShapeBuilder.Build(memberType), namedArgumentPresence: presence));
            }
        }

        private static bool TryGetArrayElementType(Type type, out Type elementType)
        {
            if (type.IsArray && type.GetArrayRank() == 1) { elementType = type.GetElementType(); return elementType != null; }
            if (type.IsGenericType)
            {
                var def = type.GetGenericTypeDefinition();
                if (def == typeof(List<>) || def == typeof(IReadOnlyList<>)) { elementType = type.GetGenericArguments()[0]; return true; }
            }
            elementType = null;
            return false;
        }

        private static bool ContainsTopicWithEmission(TerunGenerationModel model, string topic, string emission)
            => model.Types.SelectMany(t => t.Members).Any(m => m.Topic == topic && m.EmissionTypeName == emission);

        private static string ExtractDescriptorJson(IReadOnlyList<GeneratedSourceResult> sources)
        {
            var match = Regex.Match(GeneratedSourceText(sources, "TerunGeneratedDescriptorInfo.g.cs"), "DescriptorJson = \"(?<json>.*)\";");
            Assert.True(match.Success);
            return Regex.Unescape(match.Groups["json"].Value);
        }

        private static string GeneratedSourceText(IReadOnlyList<GeneratedSourceResult> sources, string hintName)
            => sources.Single(s => s.HintName == hintName).SourceText.ToString();

        private static string GeneratedTerunSource(IReadOnlyList<GeneratedSourceResult> sources)
            => sources.Single(s => s.HintName.EndsWith("_Terun.g.cs", StringComparison.Ordinal)).SourceText.ToString();

        private static JToken SemanticDescriptor(string json)
        {
            var token = JToken.Parse(json);
            foreach (var prop in ((JContainer)token).DescendantsAndSelf().OfType<JProperty>().ToList())
            {
                if (prop.Name == "hostKind" || prop.Name == "rawTypeName" || prop.Name == "rawMemberOrder" || prop.Name == "conditionalSymbols")
                    prop.Remove();
            }
            return token;
        }

        private static CSharpCompilation CreateCompilation(string source, string name)
            => CSharpCompilation.Create(name, new[] { CSharpSyntaxTree.ParseText(source, FixtureParseOptions()) }, CachedReferences.Value, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        private static CSharpParseOptions FixtureParseOptions()
            => CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9).WithPreprocessorSymbols("TERUN_FIXTURE_EXTRA");

        private static MetadataReference[] CreateReferences()
        {
            var trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator).Select(p => (MetadataReference)MetadataReference.CreateFromFile(p));
            return trusted.Concat(new MetadataReference[] { MetadataReference.CreateFromFile(typeof(TerunAttribute).Assembly.Location) }).ToArray();
        }

        private static bool BytesContainText(byte[] bytes, string text)
            => bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(text)) >= 0 || bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(text)) >= 0;

        private static string NormalizeNewlines(string value) => value.Replace("\r\n", "\n").Replace("\r", "\n");

        private static string FindRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (Directory.Exists(Path.Combine(dir, ".git")) || File.Exists(Path.Combine(dir, ".git")))
                    return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }
            throw new DirectoryNotFoundException("Repository root not found.");
        }

        [Fact]
        public void ReflectionAndRoslynLowerersProduceEquivalentGenerationModelsAndFailFastOnUnsupportedPayloads()
        {
            const string source = @"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace Demo.Plan229B.Equiv
{
    public partial class TelemetryProbe
    {
        [Terun(""/p229b/equiv/speed"", Hz = 20f)]
        public float Speed;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";

            var roslynRun = RunGeneratorOnSource(source, "Plan229BEquiv.cs");
            Assert.DoesNotContain(roslynRun.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
            var roslynDescriptor = ParseDescriptorJsonFromRun(roslynRun);
            var roslynMember = roslynDescriptor["types"].Single()["members"].Single();

            var reflectionModel = TerunReflectionGenerationModelLowerer.Lower(new[]
            {
                new TerunReflectionGenerationMember(
                    ns: "Demo.Plan229B.Equiv",
                    className: "TelemetryProbe",
                    memberName: "Speed",
                    memberKind: "field",
                    rawTypeName: "System.Single",
                    isValueType: true,
                    isArray: false,
                    elementTypeName: "",
                    topic: "/p229b/equiv/speed",
                    schemaName: "",
                    hz: 20f,
                    policy: (int)TerunPolicy.FixedRate,
                    tolerance: 0f,
                    rawMemberOrder: 0,
                    conditionalSymbols: "",
                    namedArgumentPresence: TerunNamedArgumentPresence.Hz)
            });

            var reflectionMember = reflectionModel.Types.Single().Members.Single();
            Assert.Equal(roslynMember.Value<string>("topic"), reflectionMember.Topic);
            Assert.Equal(roslynMember.Value<string>("memberName"), reflectionMember.MemberName);
            Assert.Equal(roslynMember.Value<string>("canonicalType"), reflectionMember.CanonicalType);
            Assert.Equal(roslynMember.Value<float>("hz"), reflectionMember.Hz);
            Assert.Empty(TerunGenerationModelValidator.Validate(reflectionModel));

            // Verify both Roslyn and reflection/validator hosts fail fast with Error on unsupported custom payload.
            const string unsupportedSource = @"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace Demo.Plan229B.Unsupported
{
    public sealed class CyclicNode { public CyclicNode Next; }
    public partial class UnsupportedHost
    {
        [Terun(""/p229b/bad"")]
        public CyclicNode Payload;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";

            var unsupportedRun = RunGeneratorOnSource(unsupportedSource, "Plan229BUnsupported.cs");
            Assert.Contains(unsupportedRun.Diagnostics, d => d.Id == "TERUN006" && d.Severity == DiagnosticSeverity.Error);

            var badModel = BuildValidationModel(BuildValidationMember("Payload", "Demo.Plan229B.Unsupported.CyclicNode", "unknown"));
            Assert.Contains(TerunGenerationModelValidator.Validate(badModel), d => d.Id == "TERUN006" && d.Severity == "Error");

            // 115F-D2: confirm FoxgloveLogSourceGenerator has no legacy EmitClass(spc, grp.ToArray()) invocation in Roslyn AST.
            var repoRoot = LocateTerunRepoRoot();
            var genDir = Path.Combine(repoRoot, "Packages", "backends", "dev.terun.foxglove", "Editor", "SourceGenerators", "src");
            foreach (var csFile in Directory.GetFiles(genDir, "FoxgloveLogSourceGenerator*.cs", SearchOption.TopDirectoryOnly))
            {
                var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(csFile));
                var legacyEmitCalls = tree.GetRoot()
                    .DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Where(inv => inv.Expression.ToString().EndsWith("EmitClass", StringComparison.Ordinal)
                                  && inv.ArgumentList.Arguments.Count == 2
                                  && inv.ArgumentList.Arguments[1].ToString().Contains("ToArray", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(legacyEmitCalls);
            }
        }
    }
}
