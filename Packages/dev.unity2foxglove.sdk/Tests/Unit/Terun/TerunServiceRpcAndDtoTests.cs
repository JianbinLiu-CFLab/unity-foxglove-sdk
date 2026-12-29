// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Behavioral tests for TerunService declarative RPC, DTO serialization analyzer, schema preview parity, and DTO graph walker convergence.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    /// <summary>Covers TerunService attributes, descriptors, Roslyn wrapper emission, DTO diagnostics/policy matrix, schema preview parity, and graph walker convergence.</summary>
    [Trait("Domain", "Terun")]
    public sealed class TerunServiceRpcAndDtoTests
    {
        private static readonly Lazy<MetadataReference[]> CachedReferences = new Lazy<MetadataReference[]>(CreateReferences);

        /// <summary>TerunServiceAttribute, descriptor surface, direct Roslyn wrapper emission, nested dot names, and TERUNSERVICE001..006 diagnostics hold.</summary>
        [Fact]
        public void DeclarativeRpcSurfaceWrapperEmissionAndDiagnosticsHold()
        {
            var attr = new TerunServiceAttribute("/test/reset");
            Assert.Equal("/test/reset", attr.Name);
            Assert.Equal(string.Empty, attr.Type);
            Assert.Equal(string.Empty, attr.Description);
            Assert.Equal(string.Empty, attr.RequestSchemaName);
            Assert.Equal(string.Empty, attr.ResponseSchemaName);
            var usage = (AttributeUsageAttribute)Attribute.GetCustomAttribute(typeof(TerunServiceAttribute), typeof(AttributeUsageAttribute));
            Assert.NotNull(usage);
            Assert.Equal(AttributeTargets.Method, usage.ValidOn);
            Assert.False(usage.AllowMultiple);
            Assert.False(usage.Inherited);

            var descriptor = new FoxgloveGeneratedServiceDescriptor("/test/reset", "Svc.Reset", "Reset.", "Svc.Reset.Req", "Svc.Reset.Res", _ => new JObject { ["ok"] = true });
            Assert.Equal("/test/reset", descriptor.Name);
            Assert.Equal("Svc.Reset", descriptor.Type);
            Assert.Equal("Reset.", descriptor.Description);
            Assert.EndsWith(".Req", descriptor.RequestSchemaName, StringComparison.Ordinal);
            Assert.EndsWith(".Res", descriptor.ResponseSchemaName, StringComparison.Ordinal);
            Assert.True((bool)descriptor.Handler(new JObject())["ok"]);
            Assert.Single(new SingleServiceSource(descriptor).FoxgloveServices);

            var generated = GeneratedServiceSource(RunGenerator(ServiceFixtureSource()));
            Assert.Contains("global::Unity.FoxgloveSDK.Components.IFoxgloveServiceSource", generated, StringComparison.Ordinal);
            Assert.Contains("new global::Unity.FoxgloveSDK.Components.FoxgloveGeneratedServiceDescriptor(\"/test/reset\"", generated, StringComparison.Ordinal);
            Assert.Contains("var request = requestToken == null", generated, StringComparison.Ordinal);
            Assert.Contains("requestToken.ToObject<global::Svc141B.Request>()", generated, StringComparison.Ordinal);
            Assert.Contains("var response = ResetPose(request);", generated, StringComparison.Ordinal);
            Assert.DoesNotContain("MethodInfo.Invoke", generated, StringComparison.Ordinal);
            Assert.Contains("\"Svc141B.ServiceFixture.NestedRequest\"", generated, StringComparison.Ordinal);
            Assert.Contains("\"Svc141B.ServiceFixture.NestedResponse\"", generated, StringComparison.Ordinal);
            Assert.DoesNotContain("Svc141B.ServiceFixture+Nested", generated, StringComparison.Ordinal);
            Assert.Contains("default(global::Svc141B.ServiceFixture.NestedRequest)", generated, StringComparison.Ordinal);
            Assert.Contains("requestToken.ToObject<global::Svc141B.ServiceFixture.NestedRequest>()", generated, StringComparison.Ordinal);

            var diags = RunGenerator(InvalidServiceFixtureSource()).Diagnostics;
            foreach (var id in new[] { "TERUNSERVICE001", "TERUNSERVICE002", "TERUNSERVICE003", "TERUNSERVICE004", "TERUNSERVICE005" })
                Assert.Contains(diags, d => d.Id == id);
            Assert.Contains(diags, d => d.Id == "TERUNSERVICE006" && d.Severity == DiagnosticSeverity.Warning);

            Assert.Single(RunGenerator(NonPartialStaticServiceFixtureSource()).Diagnostics.Where(d => d.Id == "TERUNSERVICE002"));
        }

        /// <summary>DTO analyzer accepts valid shapes, rejects Unity/delegate/object/non-string Dict/recursive/inherited/Task shapes with paths, warns on get-only/ignored, and matches reflection policy matrix.</summary>
        [Fact]
        public void DtoSerializationAnalyzerAndPolicyMatrixMatchReflection()
        {
            var validResult = RunGenerator(ValidDtoFixtureSource());
            var validDiags = validResult.Diagnostics.Where(d => d.Id.StartsWith("TERUNSERVICE", StringComparison.Ordinal)).ToArray();
            Assert.Single(validDiags);
            Assert.Equal("TERUNSERVICE006", validDiags[0].Id);
            var validSrc = GeneratedServiceSource(validResult);
            Assert.Contains("requestToken.ToObject<global::Svc141C.ValidRequest>()", validSrc, StringComparison.Ordinal);
            Assert.Contains("var response = Valid(request);", validSrc, StringComparison.Ordinal);

            var invalidDiags = RunGenerator(InvalidDtoFixtureSource()).Diagnostics.Where(d => d.Id.StartsWith("TERUNSERVICE", StringComparison.Ordinal)).ToArray();
            AssertHasDiagnostic(invalidDiags, "TERUNSERVICE003", "Request.transform", "UnityEngine.Transform");
            AssertHasDiagnostic(invalidDiags, "TERUNSERVICE004", "Response.owner", "UnityEngine.MonoBehaviour");
            AssertHasDiagnostic(invalidDiags, "TERUNSERVICE003", "Request.callback", "System.Action");
            AssertHasDiagnostic(invalidDiags, "TERUNSERVICE003", "Request.payload", "object");
            AssertHasDiagnostic(invalidDiags, "TERUNSERVICE003", "Request.lookup", "Dictionary<int");
            AssertHasDiagnostic(invalidDiags, "TERUNSERVICE008", "Request.next.parent", "RecursiveNode");
            AssertHasDiagnostic(invalidDiags, "TERUNSERVICE003", "Request.inheritedObject", "UnityEngine.GameObject");
            AssertHasDiagnostic(invalidDiags, "TERUNSERVICE003", "Request.delayed", "Task<int>");

            var warnDiags = RunGenerator(WarningDtoFixtureSource()).Diagnostics.Where(d => d.Id.StartsWith("TERUNSERVICE", StringComparison.Ordinal)).ToArray();
            Assert.Contains(warnDiags, d => d.Id == "TERUNSERVICE007" && d.GetMessage().Contains("Request.readOnly", StringComparison.Ordinal));
            Assert.Contains(warnDiags, d => d.Id == "TERUNSERVICE007" && d.GetMessage().Contains("Request.ignored", StringComparison.Ordinal));
            Assert.DoesNotContain(warnDiags, d => d.Severity == DiagnosticSeverity.Error);

            Assert.True(TerunServiceDtoTypeNames.IsTaskLike("System.Threading.Tasks.Task"));
            Assert.True(TerunServiceDtoTypeNames.IsTaskLike("System.Threading.Tasks.Task<System.Int32>"));
            Assert.True(TerunServiceDtoTypeNames.IsTaskLike("System.Threading.Tasks.Task`1[[System.Int32, System.Private.CoreLib]]"));

            var policyDiags = RunGenerator(PolicyMatrixFixtureSource()).Diagnostics.Where(d => d.Id.StartsWith("TERUNSERVICE", StringComparison.Ordinal)).ToArray();
            Assert.False(HasDiagnostic(policyDiags, "TERUNSERVICE003", "hashSet", "HashSet"));
            Assert.False(HasDiagnostic(policyDiags, "TERUNSERVICE003", "collection", "ICollection"));
            Assert.False(HasDiagnostic(policyDiags, "TERUNSERVICE004", "readOnlyNumbers", "IReadOnlyCollection"));
            Assert.False(policyDiags.Any(d => d.Id == "TERUNSERVICE007" && d.GetMessage().Contains("Response.readOnlyScalar", StringComparison.Ordinal)));
            Assert.False(HasDiagnostic(policyDiags, "TERUNSERVICE003", "queue", "Queue"));
            Assert.False(HasDiagnostic(policyDiags, "TERUNSERVICE003", "stack", "Stack"));
            AssertHasDiagnostic(policyDiags, "TERUNSERVICE003", "Request.sequence", "IEnumerable");
            AssertHasDiagnostic(policyDiags, "TERUNSERVICE007", "Request.readOnlyScalar", "string");
            Assert.False(HasDiagnostic(policyDiags, "TERUNSERVICE007", "Request.tags", "List"));
            AssertHasDiagnostic(policyDiags, "TERUNSERVICE007", "Request.readOnlyList", "IReadOnlyList");
            AssertHasDiagnostic(policyDiags, "TERUNSERVICE007", "Request.readonlyValue", "int");
            Assert.Contains(policyDiags, d => d.Id == "TERUNSERVICE009" && d.GetMessage().Contains("Request.next", StringComparison.Ordinal));

            Assert.Empty(TerunServiceDtoReflectionValidator.Validate(typeof(ReflectionAcceptedRequest), TerunServiceDtoSide.Request, "/test/reflection-ok"));
            var reflBad = TerunServiceDtoReflectionValidator.Validate(typeof(ReflectionRejectedRequest), TerunServiceDtoSide.Request, "/test/reflection-bad");
            Assert.Contains(reflBad, d => d.Id == "TERUNSERVICE003" && d.Path.Contains("sequence", StringComparison.Ordinal));
            Assert.Contains(reflBad, d => d.Id == "TERUNSERVICE007" && d.Path.Contains("readOnlyScalar", StringComparison.Ordinal));
            Assert.Contains(reflBad, d => d.Id == "TERUNSERVICE007" && d.Path.Contains("readOnlyList", StringComparison.Ordinal));
            Assert.All(reflBad, d => { Assert.Equal("/test/reflection-bad", d.ServiceName); Assert.Contains("/test/reflection-bad", d.Target, StringComparison.Ordinal); });
            Assert.True(TerunServiceDtoTypeNames.IsListContract("System.Collections.Generic.List<T>"));
            Assert.False(TerunServiceDtoTypeNames.IsMutableCollectionContract("System.Collections.Generic.IReadOnlyList<T>"));
            Assert.True(TerunServiceDtoTypeNames.IsListContract("System.Collections.Generic.IReadOnlyList<T>", TerunServiceDtoRules.ResponseSide));
            Assert.True(TerunServiceDtoTypeNames.IsDictionaryContract(typeof(Dictionary<,>).FullName));
            Assert.Single(TerunServiceDtoReflectionValidator.Validate(typeof(SharedWarningRefs), TerunServiceDtoSide.Request, "/test/warn-memo").Where(d => d.Id == "TERUNSERVICE007"));
            Assert.DoesNotContain(TerunServiceDtoReflectionValidator.Validate(typeof(ReflectionResponse), TerunServiceDtoSide.Response, "/test/resp"), d => d.Id == "TERUNSERVICE007" && d.Path.Contains("readOnlyScalar", StringComparison.Ordinal));
        }

        /// <summary>Generated service descriptors carry valid JSON schema previews matching reflection output, JsonProperty names, numeric enums, and excluding private/internal members.</summary>
        [Fact]
        public void ServiceSchemaPreviewsMatchReflectionShapeAndHonorJsonProperty()
        {
            Assert.NotNull(typeof(FoxgloveGeneratedServiceDescriptor).GetProperty("RequestSchema"));
            Assert.NotNull(typeof(FoxgloveGeneratedServiceDescriptor).GetProperty("ResponseSchema"));

            var schemaGen = RunGenerator(SchemaFixtureSource());
            var schemaSrc = GeneratedServiceSource(schemaGen);
            Assert.DoesNotContain("new global::Unity.FoxgloveSDK.Components.FoxgloveGeneratedServiceDescriptor($\"", schemaSrc, StringComparison.Ordinal);
            Assert.DoesNotContain("new global::Unity.FoxgloveSDK.Components.FoxgloveGeneratedServiceDescriptor(@\"", schemaSrc, StringComparison.Ordinal);
            var literals = ExtractDescriptorStringLiterals(schemaSrc, "/test/schema");
            Assert.True(literals.Length >= 7);
            var reqObj = JObject.Parse(literals[literals.Length - 2]);
            var resObj = JObject.Parse(literals[literals.Length - 1]);
            Assert.Equal("object", (string)reqObj["type"]);
            Assert.NotNull(reqObj["properties"]?["enabled"]);
            Assert.NotNull(reqObj["properties"]?["count"]);
            Assert.Equal("object", (string)resObj["type"]);
            Assert.NotNull(resObj["properties"]?["status"]);

            var parityGen = RunGenerator(SchemaParityFixtureSource());
            Assert.Contains(parityGen.Diagnostics, d => d.Id == "TERUNSERVICE007");
            var parityLiterals = ExtractDescriptorStringLiterals(GeneratedServiceSource(parityGen), "/test/schema_parity");
            var roslynReq = JObject.Parse(parityLiterals[parityLiterals.Length - 2]);
            var roslynRes = JObject.Parse(parityLiterals[parityLiterals.Length - 1]);
            var reflReq = JObject.Parse(TerunServiceSchemaEmitter.Emit(TerunServiceSchemaReflectionBuilder.Build(typeof(SchemaParityRequest), TerunServiceDtoRules.RequestSide)));
            var reflRes = JObject.Parse(TerunServiceSchemaEmitter.Emit(TerunServiceSchemaReflectionBuilder.Build(typeof(SchemaParityResponse), TerunServiceDtoRules.ResponseSide)));
            Assert.True(JToken.DeepEquals(roslynReq, reflReq));
            Assert.True(JToken.DeepEquals(roslynRes, reflRes));
            Assert.Equal("integer", roslynReq["properties"]?["user_id"]?["type"]?.Value<string>());
            Assert.Null(roslynReq["properties"]?["UserId"]);
            Assert.Null(roslynReq["properties"]?["Secret"]);
            Assert.Null(roslynReq["properties"]?["InternalNote"]);
            Assert.Equal("integer", roslynReq["properties"]?["Mode"]?["type"]?.Value<string>());
            Assert.Equal("integer", roslynRes["properties"]?["Mode"]?["type"]?.Value<string>());
            Assert.NotNull(roslynReq["properties"]?["ReadOnlyScalar"]);
        }

        /// <summary>DTO graph walker avoids shallow depth-memo hiding, honors derived hidden members and private JSON-name shadows, and blocks multi-dimensional arrays in Roslyn and reflection.</summary>
        [Fact]
        public void GraphWalkerConvergenceHandlesDepthMemoHiddenMembersShadowsAndMultiDimArrays()
        {
            var depthDiags = RunGenerator(DepthMemoFixtureSource()).Diagnostics.Where(d => d.Id.StartsWith("TERUNSERVICE", StringComparison.Ordinal)).ToArray();
            Assert.Contains(depthDiags, d => d.Id == TerunServiceDtoRules.DepthDiagnosticId && d.GetMessage().Contains("Request.Deep", StringComparison.Ordinal));
            Assert.Contains(TerunServiceDtoReflectionValidator.Validate(typeof(DepthMemoRequest), TerunServiceDtoSide.Request, "/test/depth"), d => d.Id == TerunServiceDtoRules.DepthDiagnosticId && d.Path.StartsWith("Request.Deep", StringComparison.Ordinal));

            var hiddenResult = RunGenerator(HiddenMemberFixtureSource());
            Assert.DoesNotContain(hiddenResult.Diagnostics.Where(d => d.Id.StartsWith("TERUNSERVICE", StringComparison.Ordinal)), d => d.Severity == DiagnosticSeverity.Error);
            var hiddenLiterals = ExtractDescriptorStringLiterals(GeneratedServiceSource(hiddenResult), "/test/hidden");
            var hiddenRoslyn = JObject.Parse(hiddenLiterals[hiddenLiterals.Length - 2]);
            var hiddenRefl = JObject.Parse(TerunServiceSchemaEmitter.Emit(TerunServiceSchemaReflectionBuilder.Build(typeof(HiddenMemberRequest), TerunServiceDtoRules.RequestSide)));
            Assert.True(JToken.DeepEquals(hiddenRoslyn, hiddenRefl));
            var hiddenProps = (JObject)hiddenRoslyn["properties"]?["Item"]?["properties"];
            Assert.Equal("integer", hiddenProps?["Value"]?["type"]?.Value<string>());
            Assert.Equal("integer", hiddenProps?["alias"]?["type"]?.Value<string>());
            Assert.Single(hiddenProps.Properties().Where(p => p.Name == "alias"));
            Assert.DoesNotContain(TerunServiceDtoReflectionValidator.Validate(typeof(HiddenMemberRequest), TerunServiceDtoSide.Request, "/test/hidden"), d => !d.IsWarning);

            var shadowResult = RunGenerator(PrivateShadowFixtureSource());
            Assert.DoesNotContain(shadowResult.Diagnostics.Where(d => d.Id.StartsWith("TERUNSERVICE", StringComparison.Ordinal)), d => d.Severity == DiagnosticSeverity.Error);
            var shadowLiterals = ExtractDescriptorStringLiterals(GeneratedServiceSource(shadowResult), "/test/private-shadow");
            var shadowRoslyn = JObject.Parse(shadowLiterals[shadowLiterals.Length - 2]);
            var shadowRefl = JObject.Parse(TerunServiceSchemaEmitter.Emit(TerunServiceSchemaReflectionBuilder.Build(typeof(PrivateShadowRequest), TerunServiceDtoRules.RequestSide)));
            Assert.True(JToken.DeepEquals(shadowRoslyn, shadowRefl));
            var shadowProps = (JObject)shadowRoslyn["properties"]?["Item"]?["properties"];
            Assert.Equal("integer", shadowProps?["shared"]?["type"]?.Value<string>());
            Assert.Single(shadowProps.Properties().Where(p => p.Name == "shared"));

            var multiDimResult = RunGenerator(MultiDimFixtureSource());
            Assert.Contains(multiDimResult.Diagnostics, d => d.Id == "TERUNSERVICE003" && d.GetMessage().Contains("Request.Grid", StringComparison.Ordinal));
            Assert.DoesNotContain(multiDimResult.Results.SelectMany(r => r.GeneratedSources), s => s.HintName.EndsWith("_TerunService.g.cs", StringComparison.Ordinal));
            Assert.Contains(TerunServiceDtoReflectionValidator.Validate(typeof(MultiDimRequest), TerunServiceDtoSide.Request, "/test/multidim"), d => d.Id == "TERUNSERVICE003" && d.Path.Contains("Grid", StringComparison.Ordinal));
        }

        private static void AssertHasDiagnostic(IEnumerable<Diagnostic> diags, string id, string path, string type)
            => Assert.True(HasDiagnostic(diags, id, path, type), $"Expected {id} containing '{path}' and '{type}'.");

        private static bool HasDiagnostic(IEnumerable<Diagnostic> diags, string id, string path, string type)
            => diags.Any(d => d.Id == id && d.GetMessage().Contains(path, StringComparison.Ordinal) && d.GetMessage().Contains(type, StringComparison.Ordinal));

        private static GeneratorDriverRunResult RunGenerator(string source)
        {
            var tree = CSharpSyntaxTree.ParseText(source + " namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute {} }", CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9));
            var compilation = CSharpCompilation.Create("TerunSvcTest", new[] { tree }, CachedReferences.Value, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            GeneratorDriver driver = CSharpGeneratorDriver.Create(new ISourceGenerator[] { new FoxgloveLogSourceGenerator().AsSourceGenerator() }, parseOptions: CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9));
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var generatorDiagnostics);
            var unexpectedErrors = outputCompilation.GetDiagnostics()
                .Concat(generatorDiagnostics)
                .Where(d => d.Severity == DiagnosticSeverity.Error && !d.Id.StartsWith("TERUNSERVICE", StringComparison.Ordinal))
                .ToArray();
            Assert.True(
                unexpectedErrors.Length == 0,
                "Unexpected TerunService fixture compilation or generator errors:" + Environment.NewLine
                + string.Join(Environment.NewLine, unexpectedErrors.Select(d => d.ToString())));
            return driver.GetRunResult();
        }

        private static string GeneratedServiceSource(GeneratorDriverRunResult result)
            => result.Results.SelectMany(r => r.GeneratedSources).Single(s => s.HintName.EndsWith("_TerunService.g.cs", StringComparison.Ordinal)).SourceText.ToString();

        private static MetadataReference[] CreateReferences()
            => ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator).Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
                .Concat(new[] { MetadataReference.CreateFromFile(typeof(TerunServiceAttribute).Assembly.Location), MetadataReference.CreateFromFile(typeof(JToken).Assembly.Location) }).ToArray();

        private static string[] ExtractDescriptorStringLiterals(string generated, string serviceName)
        {
            var serviceIdx = generated.IndexOf(serviceName, StringComparison.Ordinal);
            var start = generated.LastIndexOf("new global::Unity.FoxgloveSDK.Components.FoxgloveGeneratedServiceDescriptor", serviceIdx, StringComparison.Ordinal);
            var open = generated.IndexOf('(', start);
            var depth = 0; var inStr = false; var esc = false; var end = -1;
            for (var i = open; i < generated.Length; i++)
            {
                var ch = generated[i];
                if (inStr) { if (esc) { esc = false; continue; } if (ch == '\\') { esc = true; continue; } if (ch == '"') inStr = false; continue; }
                if (ch == '"') { inStr = true; continue; }
                if (ch == '(') depth++;
                else if (ch == ')' && --depth == 0) { end = i; break; }
            }
            var slice = generated.Substring(start, end - start);
            var values = new List<string>();
            for (var i = 0; i < slice.Length;)
            {
                if (slice[i] != '"') { i++; continue; }
                var s = i++; var e = false;
                while (i < slice.Length) { var ch = slice[i++]; if (e) { e = false; continue; } if (ch == '\\') { e = true; continue; } if (ch == '"') break; }
                values.Add(JToken.Parse(slice.Substring(s, i - s)).Value<string>());
            }
            return values.ToArray();
        }

        private sealed class SingleServiceSource : IFoxgloveServiceSource
        {
            public SingleServiceSource(FoxgloveGeneratedServiceDescriptor descriptor) => FoxgloveServices = new[] { descriptor };
            public IReadOnlyList<FoxgloveGeneratedServiceDescriptor> FoxgloveServices { get; }
        }

        private sealed class ReflectionAcceptedRequest { public HashSet<string> H { get; set; } public ICollection<float> C { get; set; } public Queue<string> Q { get; set; } public Stack<string> S { get; set; } public List<string> Tags { get; } = new List<string>(); }
        private sealed class ReflectionRejectedRequest { public IEnumerable<int> sequence { get; set; } public string readOnlyScalar { get; } = "v"; public IReadOnlyList<string> readOnlyList { get; } = Array.Empty<string>(); }
        private sealed class SharedWarningDto { public string readOnlyScalar { get; } = "v"; }
        private sealed class SharedWarningRefs { public SharedWarningDto A { get; set; } public SharedWarningDto B { get; set; } }
        private sealed class ReflectionResponse { public string readOnlyScalar { get; } = "v"; }
        private enum SchemaParityMode { Idle = 0, Run = 1 }
        private sealed class SchemaParityRequest { [JsonProperty("user_id")] public int UserId { get; set; } private string Secret { get; set; } internal string InternalNote { get; set; } public SchemaParityMode Mode { get; set; } public string ReadOnlyScalar { get; } = "readonly"; }
        private sealed class SchemaParityResponse { [JsonProperty("status_text")] public string StatusText { get; set; } public SchemaParityMode Mode { get; set; } }
        private sealed class Leaf { public int Value { get; set; } }
        private sealed class DepthMemoRequest { public Leaf Shallow { get; set; } public D0 Deep { get; set; } }
        private sealed class D0 { public D1 N { get; set; } } private sealed class D1 { public D2 N { get; set; } } private sealed class D2 { public D3 N { get; set; } } private sealed class D3 { public D4 N { get; set; } }
        private sealed class D4 { public D5 N { get; set; } } private sealed class D5 { public D6 N { get; set; } } private sealed class D6 { public D7 N { get; set; } } private sealed class D7 { public D8 N { get; set; } }
        private sealed class D8 { public D9 N { get; set; } } private sealed class D9 { public D10 N { get; set; } } private sealed class D10 { public D11 N { get; set; } } private sealed class D11 { public D12 N { get; set; } }
        private sealed class D12 { public D13 N { get; set; } } private sealed class D13 { public D14 N { get; set; } } private sealed class D14 { public D15 N { get; set; } } private sealed class D15 { public D16 N { get; set; } }
        private sealed class D16 { public D17 N { get; set; } } private sealed class D17 { public D18 N { get; set; } } private sealed class D18 { public D19 N { get; set; } } private sealed class D19 { public D20 N { get; set; } }
        private sealed class D20 { public D21 N { get; set; } } private sealed class D21 { public D22 N { get; set; } } private sealed class D22 { public D23 N { get; set; } } private sealed class D23 { public D24 N { get; set; } }
        private sealed class D24 { public D25 N { get; set; } } private sealed class D25 { public D26 N { get; set; } } private sealed class D26 { public D27 N { get; set; } } private sealed class D27 { public D28 N { get; set; } }
        private sealed class D28 { public D29 N { get; set; } } private sealed class D29 { public D30 N { get; set; } } private sealed class D30 { public D31 N { get; set; } } private sealed class D31 { public D32 N { get; set; } }
        private sealed class D32 { public D33 N { get; set; } } private sealed class D33 { public Leaf Leaf { get; set; } }
        private class HiddenBase { public object Value { get; set; } [JsonProperty("alias")] public object BaseAlias { get; set; } }
        private sealed class HiddenDerived : HiddenBase { public new int Value { get; set; } [JsonProperty("alias")] public int DerivedAlias { get; set; } }
        private sealed class HiddenMemberRequest { public HiddenDerived Item { get; set; } }
        private class PrivateShadowBase { [JsonProperty("shared")] public int BaseValue { get; set; } }
        private sealed class PrivateShadowDerived : PrivateShadowBase { [JsonProperty("shared")] private string PrivateValue { get; set; } }
        private sealed class PrivateShadowRequest { public PrivateShadowDerived Item { get; set; } }
        private sealed class MultiDimRequest { public int[,] Grid { get; set; } }

        private static string ServiceFixtureSource() => @"using Terun; using Unity.FoxgloveSDK.Components; namespace Svc141B { public sealed class Request { public int Value { get; set; } } public sealed class Response { public bool Ok { get; set; } } public partial class ServiceFixture { public sealed class NestedRequest { public int Id { get; set; } } public sealed class NestedResponse { public string Status { get; set; } } [TerunService(""/test/reset"", Type = ""Svc141B.Reset"", RequestSchemaName = ""Svc141B.Request"", ResponseSchemaName = ""Svc141B.Response"")] private Response ResetPose(Request request) => new Response { Ok = request != null }; [TerunService(""/test/nested"")] private NestedResponse Nested(NestedRequest request) => new NestedResponse { Status = ""ok"" }; } }";
        private static string InvalidServiceFixtureSource() => @"using System.Threading.Tasks; using Terun; namespace SvcBad { public sealed class Request {} public sealed class Response {} public partial class Invalid { [TerunService(""relative"")] private Response A(Request r) => new Response(); [TerunService(""/t/static"")] private static Response B(Request r) => new Response(); [TerunService(""/t/req"")] private Response C(Task r) => new Response(); [TerunService(""/t/res"")] private Task D(Request r) => null; [TerunService(""/t/dup"")] private Response E(Request r) => new Response(); [TerunService(""/t/dup"")] private Response F(Request r) => new Response(); } }";
        private static string NonPartialStaticServiceFixtureSource() => @"using Terun; namespace SvcNP { public sealed class Request {} public sealed class Response {} public class NonPartial { [TerunService(""/t/np"", Type = ""T"", RequestSchemaName = ""R"", ResponseSchemaName = ""S"")] private static Response Go(Request r) => new Response(); } }";
        private static string ValidDtoFixtureSource() => @"using System; using System.Collections.Generic; using Terun; namespace Svc141C { public enum Mode { Idle, Run } public sealed class Nested { public double X { get; set; } } public sealed class ValidRequest { public string Name { get; set; } public Mode Mode; public DateTime Ts { get; set; } public Guid Id { get; set; } public TimeSpan D { get; set; } public Nested N { get; set; } public List<Nested> H { get; set; } public Dictionary<string, Nested> M { get; set; } public int[] C { get; set; } } public sealed class ValidResponse { public bool Ok { get; set; } } public partial class Svc { [TerunService(""/t/valid"")] private ValidResponse Valid(ValidRequest request) => new ValidResponse { Ok = request != null }; } }";
        private static string InvalidDtoFixtureSource() => @"using System; using System.Collections.Generic; using Terun; namespace UnityEngine { public class Object {} public class GameObject : Object {} public class Component : Object {} public class MonoBehaviour : Component {} public class Transform : Component {} } namespace SvcInv { public sealed class R1 { public UnityEngine.Transform transform { get; set; } } public sealed class S1 { public UnityEngine.MonoBehaviour owner { get; set; } } public sealed class R2 { public Action callback { get; set; } } public sealed class R3 { public object payload { get; set; } } public sealed class R4 { public Dictionary<int, string> lookup { get; set; } } public class Base { public UnityEngine.GameObject inheritedObject { get; set; } } public sealed class R5 : Base {} public sealed class R6 { public System.Threading.Tasks.Task<int> delayed { get; set; } } public sealed class RecursiveNode { public RecursiveChild next { get; set; } } public sealed class RecursiveChild { public RecursiveNode parent { get; set; } } public sealed class Ok {} public partial class S { [TerunService(""/t/1"")] private Ok M1(R1 r) => new Ok(); [TerunService(""/t/2"")] private S1 M2(Ok r) => new S1(); [TerunService(""/t/3"")] private Ok M3(R2 r) => new Ok(); [TerunService(""/t/4"")] private Ok M4(R3 r) => new Ok(); [TerunService(""/t/5"")] private Ok M5(R4 r) => new Ok(); [TerunService(""/t/6"")] private Ok M6(R5 r) => new Ok(); [TerunService(""/t/7"")] private Ok M7(R6 r) => new Ok(); [TerunService(""/t/8"")] private Ok M8(RecursiveNode r) => new Ok(); } }";
        private static string WarningDtoFixtureSource() => @"using Newtonsoft.Json; using Terun; namespace SvcWarn { public sealed class Req { public string readOnly { get { return ""v""; } } [JsonIgnore] public string ignored { get; set; } } public sealed class Res {} public partial class S { [TerunService(""/t/w"")] private Res W(Req r) => new Res(); } }";
        private static string PolicyMatrixFixtureSource()
        {
            var nodes = string.Concat(Enumerable.Range(0, 34).Select(i => i == 33 ? "public sealed class D33 { public string value { get; set; } }" : $"public sealed class D{i} {{ public D{i + 1} next {{ get; set; }} }}"));
            return @"using System.Collections.Generic; using Terun; namespace SvcPol { public sealed class CollectionRequest { public HashSet<string> hashSet { get; set; } public ICollection<float> collection { get; set; } public Queue<string> queue { get; set; } public Stack<string> stack { get; set; } public List<string> tags { get; } = new List<string>(); public IReadOnlyList<string> readOnlyList { get { return tags; } } public string readOnlyScalar { get { return ""v""; } } public readonly int readonlyValue; } public sealed class InterfaceOnlyRequest { public IEnumerable<int> sequence { get; set; } } public sealed class CollectionResponse { public IReadOnlyCollection<double> readOnlyNumbers { get; set; } public string readOnlyScalar { get { return ""v""; } } } " + nodes + @" public sealed class Ok {} public partial class S { [TerunService(""/t/p1"")] private CollectionResponse P1(CollectionRequest r) => new CollectionResponse(); [TerunService(""/t/p2"")] private Ok P2(InterfaceOnlyRequest r) => new Ok(); [TerunService(""/t/p3"")] private Ok P3(D0 r) => new Ok(); } }";
        }
        private static string SchemaFixtureSource() => @"using System.Collections.Generic; using Terun; namespace SvcSchema { public sealed class SchemaRequest { public bool enabled { get; set; } public int count { get; set; } public List<string> labels { get; set; } } public sealed class SchemaResponse { public string status { get; set; } public Dictionary<string, float> metrics { get; set; } } public partial class F { [TerunService(""/test/schema"", Type = ""SvcSchema.F"")] private SchemaResponse Check(SchemaRequest request) => new SchemaResponse(); } }";
        private static string SchemaParityFixtureSource() => @"using Newtonsoft.Json; using Terun; namespace SvcParity { public enum Mode { Idle = 0, Run = 1 } public sealed class SchemaParityRequest { [JsonProperty(""user_id"")] public int UserId { get; set; } private string Secret { get; set; } internal string InternalNote { get; set; } public Mode Mode { get; set; } public string ReadOnlyScalar { get; } = ""readonly""; } public sealed class SchemaParityResponse { [JsonProperty(""status_text"")] public string StatusText { get; set; } public Mode Mode { get; set; } } public partial class F { [TerunService(""/test/schema_parity"", Type = ""SvcParity.F"", RequestSchemaName = ""R"", ResponseSchemaName = ""S"")] private SchemaParityResponse Check(SchemaParityRequest r) => new SchemaParityResponse(); } }";
        private static string DepthMemoFixtureSource()
        {
            var nodes = string.Concat(Enumerable.Range(0, 34).Select(i => i == 33 ? "public sealed class D33 { public Leaf Leaf { get; set; } }" : $"public sealed class D{i} {{ public D{i + 1} Next {{ get; set; }} }}"));
            return @"using Terun; namespace SvcDepth { public sealed class Leaf { public int Value { get; set; } } public sealed class Req { public Leaf Shallow { get; set; } public D0 Deep { get; set; } } " + nodes + @" public partial class F { [TerunService(""/test/depth"", Type = ""T"", RequestSchemaName = ""R"", ResponseSchemaName = ""S"")] private void Check(Req r) {} } }";
        }
        private static string HiddenMemberFixtureSource() => @"using Newtonsoft.Json; using Terun; namespace SvcHidden { public class B { public object Value { get; set; } [JsonProperty(""alias"")] public object BaseAlias { get; set; } } public class D : B { public new int Value { get; set; } [JsonProperty(""alias"")] public int DerivedAlias { get; set; } } public sealed class Req { public D Item { get; set; } } public partial class F { [TerunService(""/test/hidden"", Type = ""T"", RequestSchemaName = ""R"", ResponseSchemaName = ""S"")] private void Check(Req r) {} } }";
        private static string PrivateShadowFixtureSource() => @"using Newtonsoft.Json; using Terun; namespace SvcShadow { public class B { [JsonProperty(""shared"")] public int BaseValue { get; set; } } public sealed class D : B { [JsonProperty(""shared"")] private string PrivateValue { get; set; } } public sealed class Req { public D Item { get; set; } } public partial class F { [TerunService(""/test/private-shadow"", Type = ""T"", RequestSchemaName = ""R"", ResponseSchemaName = ""S"")] private void Check(Req r) {} } }";
        private static string MultiDimFixtureSource() => @"using Terun; namespace SvcMD { public sealed class Req { public int[,] Grid { get; set; } } public partial class F { [TerunService(""/test/multidim"", Type = ""T"", RequestSchemaName = ""R"", ResponseSchemaName = ""S"")] private void Check(Req r) {} } }";
    }
}
