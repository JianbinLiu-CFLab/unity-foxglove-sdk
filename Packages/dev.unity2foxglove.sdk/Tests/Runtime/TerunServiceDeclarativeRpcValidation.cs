// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Validates the declarative TerunService RPC runtime surface.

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

namespace Unity.FoxgloveSDK.Tests
{
    public static class TerunServiceDeclarativeRpcValidation
    {
        private static readonly Lazy<MetadataReference[]> CachedReferences = new Lazy<MetadataReference[]>(CreateReferences);
        private static int _passCount;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 141B Tests ---");
            _passCount = 0;

            VerifyAttributeSurface();
            VerifyRuntimeDescriptorSurface();
            VerifyRoslynGeneratorEmitsDirectServiceWrappers();
            VerifyValidationWiring();
            VerifyPlayerFallbackGenerationPath();
            VerifyFullDemoUsesDeclarativeService();

            Console.WriteLine("Phase 141B: " + _passCount + " checks passed.\n");
        }

        private static void VerifyAttributeSurface()
        {
            var attr = new TerunServiceAttribute("/phase141b/reset");
            Check(attr.Name == "/phase141b/reset", "141B-1: TerunServiceAttribute stores service name");
            Check(attr.Type == string.Empty, "141B-2: Type defaults to empty string");
            Check(attr.Description == string.Empty, "141B-3: Description defaults to empty string");
            Check(attr.RequestSchemaName == string.Empty, "141B-4: RequestSchemaName defaults to empty string");
            Check(attr.ResponseSchemaName == string.Empty, "141B-5: ResponseSchemaName defaults to empty string");

            var usage = (AttributeUsageAttribute)Attribute.GetCustomAttribute(
                typeof(TerunServiceAttribute),
                typeof(AttributeUsageAttribute));
            Check(usage != null && usage.ValidOn == AttributeTargets.Method,
                "141B-6: TerunServiceAttribute targets methods");
            Check(usage != null && !usage.AllowMultiple && !usage.Inherited,
                "141B-7: TerunServiceAttribute is explicit and non-inherited");
        }

        private static void VerifyRuntimeDescriptorSurface()
        {
            JToken Handler(JToken request) => new JObject { ["ok"] = true };
            var descriptor = new FoxgloveGeneratedServiceDescriptor(
                "/phase141b/reset",
                "Phase141B.Reset",
                "Reset test service.",
                "Phase141B.Reset.Request",
                "Phase141B.Reset.Response",
                Handler);

            Check(descriptor.Name == "/phase141b/reset", "141B-8: generated descriptor carries name");
            Check(descriptor.Type == "Phase141B.Reset", "141B-9: generated descriptor carries type");
            Check(descriptor.Description == "Reset test service.", "141B-10: generated descriptor carries description");
            Check(descriptor.RequestSchemaName.EndsWith(".Request", StringComparison.Ordinal),
                "141B-11: generated descriptor carries request schema name");
            Check(descriptor.ResponseSchemaName.EndsWith(".Response", StringComparison.Ordinal),
                "141B-12: generated descriptor carries response schema name");
            Check((bool)descriptor.Handler(new JObject())["ok"], "141B-13: generated descriptor carries handler delegate");

            var source = new Phase141BServiceSource(descriptor);
            Check(source.FoxgloveServices.Count == 1, "141B-14: IFoxgloveServiceSource exposes descriptors");
        }

        private static void VerifyRoslynGeneratorEmitsDirectServiceWrappers()
        {
            var generated = GeneratedTerunServiceSource(RunGenerator(ServiceFixtureSource()));
            Check(generated.Contains("global::Unity.FoxgloveSDK.Components.IFoxgloveServiceSource", StringComparison.Ordinal),
                "141B-22: Roslyn generator emits IFoxgloveServiceSource implementation");
            Check(generated.Contains("new global::Unity.FoxgloveSDK.Components.FoxgloveGeneratedServiceDescriptor(\"/phase141b/reset\"", StringComparison.Ordinal),
                "141B-23: Roslyn generator emits service descriptor");
            Check(generated.Contains("var request = requestToken == null", StringComparison.Ordinal)
                  && generated.Contains("requestToken.ToObject<global::Phase141B.Request>()", StringComparison.Ordinal),
                "141B-24: Roslyn generator deserializes request DTO from JToken");
            Check(generated.Contains("var response = ResetPose(request);", StringComparison.Ordinal),
                "141B-25: Roslyn generator calls the annotated method directly");
            Check(!generated.Contains("MethodInfo.Invoke", StringComparison.Ordinal),
                "141B-26: Roslyn generated service wrapper avoids runtime reflection invocation");
            Check(generated.Contains("\"Phase141B.ServiceFixture.NestedRequest\"", StringComparison.Ordinal)
                  && generated.Contains("\"Phase141B.ServiceFixture.NestedResponse\"", StringComparison.Ordinal)
                  && !generated.Contains("Phase141B.ServiceFixture+Nested", StringComparison.Ordinal),
                "141B-26a: default nested DTO schema names match Roslyn dot notation");
            Check(generated.Contains("default(global::Phase141B.ServiceFixture.NestedRequest)", StringComparison.Ordinal)
                  && generated.Contains("requestToken.ToObject<global::Phase141B.ServiceFixture.NestedRequest>()", StringComparison.Ordinal),
                "141B-26b: generated DTO references are globally qualified");

            var diagnostics = RunGenerator(InvalidServiceFixtureSource()).Diagnostics;
            Check(diagnostics.Any(diagnostic => diagnostic.Id == "TERUNSERVICE001"),
                "141B-27: Roslyn generator reports invalid service names");
            Check(diagnostics.Any(diagnostic => diagnostic.Id == "TERUNSERVICE002"),
                "141B-28: Roslyn generator reports unsupported service signatures");
            Check(diagnostics.Any(diagnostic => diagnostic.Id == "TERUNSERVICE003"),
                "141B-29: Roslyn generator reports unsupported request DTOs");
            Check(diagnostics.Any(diagnostic => diagnostic.Id == "TERUNSERVICE004"),
                "141B-30: Roslyn generator reports unsupported response DTOs");
            Check(diagnostics.Any(diagnostic => diagnostic.Id == "TERUNSERVICE005"),
                "141B-31: Roslyn generator reports duplicate service names");
            Check(diagnostics.Any(diagnostic => diagnostic.Id == "TERUNSERVICE006" && diagnostic.Severity == DiagnosticSeverity.Warning),
                "141B-32: Roslyn generator warns when schema metadata defaults are used");

            Check(RunGenerator(NonPartialStaticServiceFixtureSource()).Diagnostics.Count(diagnostic => diagnostic.Id == "TERUNSERVICE002") == 1,
                "141B-32a: non-partial static TerunService reports one unsupported-signature diagnostic");
        }

        private static void VerifyValidationWiring()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(registry.Contains("--phase141b", StringComparison.Ordinal)
                  && registry.Contains("TerunServiceDeclarativeRpcValidation.Validate", StringComparison.Ordinal),
                "141B-34: validation registry wires --phase141b");
        }

        private static void VerifyPlayerFallbackGenerationPath()
        {
            var serviceValidator = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Terun/TerunServiceValidator.cs");

            Check(!serviceValidator.Contains("ownersByServiceName", StringComparison.Ordinal),
                "141B-37b: build-time service fallback skips duplicate services without aborting all generation");
        }

        private static void VerifyFullDemoUsesDeclarativeService()
        {
            var sampleDemo = ReadRepoText("Packages/dev.unity2foxglove.sdk/Samples~/FullDemoVisualization/Scripts/FoxgloveDemoSetup.cs");
            var sceneDemo = ReadRepoText("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs");
            var readme = ReadRepoText("Packages/dev.unity2foxglove.sdk/Samples~/FullDemoVisualization/README.md");

            Check(!sampleDemo.Contains("_resetSvcId", StringComparison.Ordinal)
                  && !sampleDemo.Contains("RegisterService(new Unity.FoxgloveSDK.Protocol.ServiceDescriptor", StringComparison.Ordinal),
                "141B-40: Full Demo avoids duplicate manual reset service registration");
            Check(!sceneDemo.Contains("_resetSvcId", StringComparison.Ordinal)
                  && !sceneDemo.Contains("RegisterService(new Unity.FoxgloveSDK.Protocol.ServiceDescriptor", StringComparison.Ordinal),
                "141B-41: Unity project Full Demo scene script uses declarative TerunService");
            Check(readme.Contains("declarative `/cube/reset_pose`", StringComparison.Ordinal)
                  || readme.Contains("Declarative `/cube/reset_pose`", StringComparison.Ordinal),
                "141B-42: Full Demo README documents declarative reset service");
        }

        private static GeneratorDriverRunResult RunGenerator(string source)
        {
            var syntaxTree = CSharpSyntaxTree.ParseText(
                source,
                CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9));
            var compilation = CSharpCompilation.Create(
                "Phase141BTerunServiceFixture",
                new[] { syntaxTree },
                References(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            GeneratorDriver driver = CSharpGeneratorDriver.Create(
                new ISourceGenerator[] { new FoxgloveLogSourceGenerator().AsSourceGenerator() },
                parseOptions: CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9));
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out _);
            return driver.GetRunResult();
        }

        private static string GeneratedTerunServiceSource(GeneratorDriverRunResult result)
        {
            var generated = result.Results
                .SelectMany(item => item.GeneratedSources)
                .FirstOrDefault(item => item.HintName.EndsWith("_TerunService.g.cs", StringComparison.Ordinal));
            if (generated.HintName == null)
                throw new InvalidOperationException("Generated sources do not contain an expected *_TerunService.g.cs hint.");
            return generated.SourceText.ToString();
        }

        private static MetadataReference[] References()
            => CachedReferences.Value;

        private static MetadataReference[] CreateReferences()
        {
            var trustedPlatformAssemblies = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string;
            if (string.IsNullOrWhiteSpace(trustedPlatformAssemblies))
                throw new InvalidOperationException("TRUSTED_PLATFORM_ASSEMBLIES host data is required for Phase141B Roslyn reference resolution.");

            return trustedPlatformAssemblies
                .Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path))
                .Concat(new[]
                {
                    MetadataReference.CreateFromFile(typeof(TerunServiceAttribute).Assembly.Location),
                    MetadataReference.CreateFromFile(typeof(JToken).Assembly.Location)
                })
                .ToArray();
        }

        private static string ServiceFixtureSource()
            => @"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Phase141B
{
    public sealed class Request
    {
        public int Value { get; set; }
    }

    public sealed class Response
    {
        public bool Ok { get; set; }
    }

    public partial class ServiceFixture
    {
        public sealed class NestedRequest
        {
            public int Id { get; set; }
        }

        public sealed class NestedResponse
        {
            public string Status { get; set; }
        }

        [TerunService(""/phase141b/reset"", Type = ""Phase141B.Reset"", RequestSchemaName = ""Phase141B.Request"", ResponseSchemaName = ""Phase141B.Response"")]
        private Response ResetPose(Request request)
        {
            return new Response { Ok = request != null };
        }

        [TerunService(""/phase141b/nested"")]
        private NestedResponse Nested(NestedRequest request)
        {
            return new NestedResponse { Status = request == null ? ""missing"" : ""ok"" };
        }
    }
}
";

        private static string InvalidServiceFixtureSource()
            => @"
using System.Threading.Tasks;
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Phase141B
{
    public sealed class Request { }
    public sealed class Response { }

    public partial class InvalidServices
    {
        [TerunService(""relative"")]
        private Response InvalidName(Request request) => new Response();

        [TerunService(""/phase141b/static"")]
        private static Response StaticService(Request request) => new Response();

        [TerunService(""/phase141b/bad_request"")]
        private Response BadRequest(Task request) => new Response();

        [TerunService(""/phase141b/bad_response"")]
        private Task BadResponse(Request request) => null;

        [TerunService(""/phase141b/duplicate"")]
        private Response DuplicateA(Request request) => new Response();

        [TerunService(""/phase141b/duplicate"")]
        private Response DuplicateB(Request request) => new Response();
    }
}
";

        private static string NonPartialStaticServiceFixtureSource()
            => @"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Phase141B
{
    public sealed class Request { }
    public sealed class Response { }

    public class NonPartialStaticService
    {
        [TerunService(""/phase141b/nonpartial_static"", Type = ""Phase141B.NonPartialStatic"", RequestSchemaName = ""Phase141B.Request"", ResponseSchemaName = ""Phase141B.Response"")]
        private static Response StaticService(Request request) => new Response();
    }
}
";

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);

            Console.WriteLine("[PASS] " + label);
            _passCount++;
        }

        private static string ReadRepoText(string relativePath)
        {
            var path = RepoPath(relativePath);
            if (!File.Exists(path))
                throw new InvalidOperationException("[FAIL] 141B-source: required source file missing: " + relativePath);

            return File.ReadAllText(path);
        }

        private static string RepoPath(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (string.IsNullOrEmpty(root))
                throw new DirectoryNotFoundException("Could not find repository root for Phase141B validation.");
            return Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private sealed class Phase141BServiceSource : IFoxgloveServiceSource
        {
            public Phase141BServiceSource(FoxgloveGeneratedServiceDescriptor descriptor)
            {
                FoxgloveServices = new[] { descriptor };
            }

            public IReadOnlyList<FoxgloveGeneratedServiceDescriptor> FoxgloveServices { get; }
        }
    }
}
