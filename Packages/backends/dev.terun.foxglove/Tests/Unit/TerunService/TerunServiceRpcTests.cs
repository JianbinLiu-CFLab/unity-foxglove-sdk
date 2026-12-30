// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.TerunService
{
    [Trait("Domain", "TerunService")]
    public sealed class TerunServiceRpcTests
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

        private sealed class SingleServiceSource : IFoxgloveServiceSource
        {
            public SingleServiceSource(FoxgloveGeneratedServiceDescriptor descriptor) => FoxgloveServices = new[] { descriptor };
            public IReadOnlyList<FoxgloveGeneratedServiceDescriptor> FoxgloveServices { get; }
        }

        private static string ServiceFixtureSource() => @"using Terun; using Unity.FoxgloveSDK.Components; namespace Svc141B { public sealed class Request { public int Value { get; set; } } public sealed class Response { public bool Ok { get; set; } } public partial class ServiceFixture { public sealed class NestedRequest { public int Id { get; set; } } public sealed class NestedResponse { public string Status { get; set; } } [TerunService(""/test/reset"", Type = ""Svc141B.Reset"", RequestSchemaName = ""Svc141B.Request"", ResponseSchemaName = ""Svc141B.Response"")] private Response ResetPose(Request request) => new Response { Ok = request != null }; [TerunService(""/test/nested"")] private NestedResponse Nested(NestedRequest request) => new NestedResponse { Status = ""ok"" }; } }";
        private static string InvalidServiceFixtureSource() => @"using System.Threading.Tasks; using Terun; namespace SvcBad { public sealed class Request {} public sealed class Response {} public partial class Invalid { [TerunService(""relative"")] private Response A(Request r) => new Response(); [TerunService(""/t/static"")] private static Response B(Request r) => new Response(); [TerunService(""/t/req"")] private Response C(Task r) => new Response(); [TerunService(""/t/res"")] private Task D(Request r) => null; [TerunService(""/t/dup"")] private Response E(Request r) => new Response(); [TerunService(""/t/dup"")] private Response F(Request r) => new Response(); } }";
        private static string NonPartialStaticServiceFixtureSource() => @"using Terun; namespace SvcNP { public sealed class Request {} public sealed class Response {} public class NonPartial { [TerunService(""/t/np"", Type = ""T"", RequestSchemaName = ""R"", ResponseSchemaName = ""S"")] private static Response Go(Request r) => new Response(); } }";
    }
}
