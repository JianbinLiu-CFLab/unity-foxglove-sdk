// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Validates TerunService DTO serialization analyzer diagnostics.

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
    public static partial class TerunServiceDtoSerializationAnalyzerValidation
    {
        private static readonly Lazy<MetadataReference[]> CachedReferences = new Lazy<MetadataReference[]>(CreateReferences);

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 141C Tests ---");
            var run = new ValidationRun();

            VerifyValidDtoShapesStillGenerate(run);
            VerifyUnsupportedDtoDiagnostics(run);
            VerifyWarningDtoDiagnostics(run);
            VerifySharedDtoTypeRules(run);
            VerifyPhase141DPolicyMatrix(run);
            VerifyValidationWiringAndReleaseMetadata(run);

            Console.WriteLine("Phase 141C: " + run.PassCount + " checks passed.\n");
        }

        private static void VerifyValidDtoShapesStillGenerate(ValidationRun run)
        {
            var result = RunGenerator(ValidDtoFixtureSource());
            var diagnostics = result.Diagnostics
                .Where(diagnostic => diagnostic.Id.StartsWith("TERUNSERVICE", StringComparison.Ordinal))
                .ToArray();
            run.Check(diagnostics.Length == 1 && diagnostics[0].Id == "TERUNSERVICE006",
                "141C-1: valid DTO fixture only reports default schema metadata warning");

            var generated = GeneratedTerunServiceSource(result);
            run.Check(generated.Contains("new global::Unity.FoxgloveSDK.Components.FoxgloveGeneratedServiceDescriptor(\"/phase141c/valid\"", StringComparison.Ordinal),
                "141C-2: valid DTO service still emits a descriptor");
            run.Check(generated.Contains("requestToken.ToObject<global::Phase141C.ValidRequest>()", StringComparison.Ordinal),
                "141C-3: valid DTO request still emits direct JToken deserialization");
            run.Check(generated.Contains("var response = Valid(request);", StringComparison.Ordinal)
                  && !generated.Contains("MethodInfo.Invoke", StringComparison.Ordinal),
                "141C-4: valid DTO service still emits direct method invocation");
        }

        private static void VerifyUnsupportedDtoDiagnostics(ValidationRun run)
        {
            var diagnostics = RunGenerator(InvalidDtoFixtureSource()).Diagnostics
                .Where(diagnostic => diagnostic.Id.StartsWith("TERUNSERVICE", StringComparison.Ordinal))
                .ToArray();

            run.Check(HasDiagnostic(diagnostics, "TERUNSERVICE003", "Request.transform", "UnityEngine.Transform"),
                "141C-5: request DTO rejects nested Unity Transform members with path");
            run.Check(HasDiagnostic(diagnostics, "TERUNSERVICE004", "Response.owner", "UnityEngine.MonoBehaviour"),
                "141C-6: response DTO rejects nested MonoBehaviour members with path");
            run.Check(HasDiagnostic(diagnostics, "TERUNSERVICE003", "Request.callback", "System.Action"),
                "141C-7: request DTO rejects delegate members with path");
            run.Check(HasDiagnostic(diagnostics, "TERUNSERVICE003", "Request.payload", "object"),
                "141C-8: request DTO rejects object members with path");
            run.Check(HasDiagnostic(diagnostics, "TERUNSERVICE003", "Request.lookup", "Dictionary<int"),
                "141C-9: request DTO rejects dictionaries with non-string keys");
            run.Check(HasDiagnostic(diagnostics, "TERUNSERVICE008", "Request.next.parent", "RecursiveNode"),
                "141C-10: recursive DTO graphs report TERUNSERVICE008 with nested path");
            run.Check(HasDiagnostic(diagnostics, "TERUNSERVICE003", "Request.inheritedObject", "UnityEngine.GameObject"),
                "141C-10a: request DTO rejects inherited Unity object members with path");
            run.Check(HasDiagnostic(diagnostics, "TERUNSERVICE003", "Request.delayed", "Task<int>"),
                "141C-10b: request DTO rejects task-like members with path");
        }

        private static void VerifyWarningDtoDiagnostics(ValidationRun run)
        {
            var diagnostics = RunGenerator(WarningDtoFixtureSource()).Diagnostics
                .Where(diagnostic => diagnostic.Id.StartsWith("TERUNSERVICE", StringComparison.Ordinal))
                .ToArray();

            run.Check(diagnostics.Any(diagnostic => diagnostic.Id == "TERUNSERVICE007"
                                                && diagnostic.GetMessage().Contains("Request.readOnly", StringComparison.Ordinal)),
                "141C-11: get-only request properties produce TERUNSERVICE007 warning");
            run.Check(diagnostics.Any(diagnostic => diagnostic.Id == "TERUNSERVICE007"
                                                && diagnostic.GetMessage().Contains("Request.ignored", StringComparison.Ordinal)),
                "141C-12: ignored DTO members produce TERUNSERVICE007 warning");
            run.Check(diagnostics.All(diagnostic => diagnostic.Severity != DiagnosticSeverity.Error),
                "141C-13: warning-only DTO fixture still emits no service-blocking errors");
        }

        private static void VerifySharedDtoTypeRules(ValidationRun run)
        {
            run.Check(Unity.FoxgloveSDK.Editor.TerunServiceDtoTypeNames.IsTaskLike("System.Threading.Tasks.Task"),
                "141C-13a: shared DTO rules reject non-generic Task");
            run.Check(Unity.FoxgloveSDK.Editor.TerunServiceDtoTypeNames.IsTaskLike("System.Threading.Tasks.Task<System.Int32>"),
                "141C-13b: shared DTO rules reject Roslyn generic Task display names");
            run.Check(Unity.FoxgloveSDK.Editor.TerunServiceDtoTypeNames.IsTaskLike("System.Threading.Tasks.Task`1[[System.Int32, System.Private.CoreLib]]"),
                "141C-13c: shared DTO rules reject reflection generic Task display names");
        }

        private static void VerifyPhase141DPolicyMatrix(ValidationRun run)
        {
            var diagnostics = RunGenerator(Phase141DPolicyMatrixFixtureSource()).Diagnostics
                .Where(diagnostic => diagnostic.Id.StartsWith("TERUNSERVICE", StringComparison.Ordinal))
                .ToArray();

            run.Check(!HasDiagnostic(diagnostics, "TERUNSERVICE003", "hashSet", "HashSet"),
                "141D-1: Roslyn accepts HashSet<T> request DTO members");
            run.Check(!HasDiagnostic(diagnostics, "TERUNSERVICE003", "collection", "ICollection"),
                "141D-2: Roslyn accepts ICollection<T> request DTO members");
            run.Check(!HasDiagnostic(diagnostics, "TERUNSERVICE004", "readOnlyNumbers", "IReadOnlyCollection"),
                "141D-3: Roslyn accepts IReadOnlyCollection<T> response DTO members");
            run.Check(!diagnostics.Any(diagnostic => diagnostic.Id == "TERUNSERVICE007"
                                                  && diagnostic.GetMessage().Contains("Response.readOnlyScalar", StringComparison.Ordinal)),
                "187-032A: Roslyn accepts serializable get-only response properties without request-only warnings");
            run.Check(!HasDiagnostic(diagnostics, "TERUNSERVICE003", "queue", "Queue"),
                "141D-3a: Roslyn accepts Queue<T> request DTO members");
            run.Check(!HasDiagnostic(diagnostics, "TERUNSERVICE003", "stack", "Stack"),
                "141D-3b: Roslyn accepts Stack<T> request DTO members");
            run.Check(HasDiagnostic(diagnostics, "TERUNSERVICE003", "Request.sequence", "IEnumerable"),
                "141D-4: Roslyn rejects interface-only IEnumerable<T> request DTO members");
            run.Check(HasDiagnostic(diagnostics, "TERUNSERVICE007", "Request.readOnlyScalar", "string"),
                "141D-5: Roslyn warns for get-only scalar DTO properties");
            run.Check(!HasDiagnostic(diagnostics, "TERUNSERVICE007", "Request.tags", "List"),
                "141D-6: Roslyn does not warn for get-only mutable collection DTO properties");
            run.Check(HasDiagnostic(diagnostics, "TERUNSERVICE007", "Request.readOnlyList", "IReadOnlyList"),
                "141D-7: Roslyn warns for get-only IReadOnlyList DTO properties");
            run.Check(HasDiagnostic(diagnostics, "TERUNSERVICE007", "Request.readonlyValue", "int"),
                "141D-8: Roslyn warns for public readonly DTO fields");
            run.Check(diagnostics.Any(diagnostic => diagnostic.Id == "TERUNSERVICE009"
                                                && diagnostic.GetMessage().Contains("Request.next", StringComparison.Ordinal)),
                "141D-9: Roslyn reports deep non-recursive DTO graphs as TERUNSERVICE009 warning");

            var reflectionOk = Unity.FoxgloveSDK.Editor.TerunServiceDtoReflectionValidator.Validate(
                typeof(Phase141DReflectionAcceptedRequest),
                Unity.FoxgloveSDK.Editor.TerunServiceDtoSide.Request,
                "/phase141d/reflection-ok");
            run.Check(reflectionOk.Count == 0,
                "141D-9: reflection validator accepts collection DTO matrix shapes");

            var reflectionBad = Unity.FoxgloveSDK.Editor.TerunServiceDtoReflectionValidator.Validate(
                typeof(Phase141DReflectionRejectedRequest),
                Unity.FoxgloveSDK.Editor.TerunServiceDtoSide.Request,
                "/phase141d/reflection-bad");
            run.Check(reflectionBad.Any(diagnostic => diagnostic.Id == "TERUNSERVICE003"
                                                  && diagnostic.Path.Contains("sequence", StringComparison.Ordinal)),
                "141D-10: reflection validator rejects interface-only IEnumerable<T> request members");
            run.Check(reflectionBad.Any(diagnostic => diagnostic.Id == "TERUNSERVICE007"
                                                  && diagnostic.Path.Contains("readOnlyScalar", StringComparison.Ordinal)),
                "141D-11: reflection validator reports structured warning diagnostics");
            run.Check(reflectionBad.Any(diagnostic => diagnostic.Id == "TERUNSERVICE007"
                                                  && diagnostic.Path.Contains("readOnlyList", StringComparison.Ordinal)),
                "141D-11a: reflection validator warns for get-only IReadOnlyList request DTO properties");
            run.Check(reflectionBad.All(diagnostic => diagnostic.ServiceName == "/phase141d/reflection-bad"
                                                   && diagnostic.Target.Contains("/phase141d/reflection-bad", StringComparison.Ordinal)),
                "141D-11b: reflection validator preserves service name on returned diagnostics");
            run.Check(Unity.FoxgloveSDK.Editor.TerunServiceDtoTypeNames.IsListContract("System.Collections.Generic.List<T>")
                  && Unity.FoxgloveSDK.Editor.TerunServiceDtoTypeNames.IsListContract(typeof(List<>).FullName)
                  && !Unity.FoxgloveSDK.Editor.TerunServiceDtoTypeNames.IsListContract("System.Collections.Generic.IReadOnlyList<T>")
                  && !Unity.FoxgloveSDK.Editor.TerunServiceDtoTypeNames.IsMutableCollectionContract("System.Collections.Generic.IReadOnlyList<T>")
                  && Unity.FoxgloveSDK.Editor.TerunServiceDtoTypeNames.IsListContract("System.Collections.Generic.IReadOnlyList<T>", Unity.FoxgloveSDK.Editor.TerunServiceDtoRules.ResponseSide)
                  && Unity.FoxgloveSDK.Editor.TerunServiceDtoTypeNames.IsDictionaryContract("System.Collections.Generic.Dictionary<TKey, TValue>")
                  && Unity.FoxgloveSDK.Editor.TerunServiceDtoTypeNames.IsDictionaryContract(typeof(Dictionary<,>).FullName),
                "141D-11c: DTO type-name helpers separate mutable request collections from response-only lists");

            var reflectionWarningMemo = Unity.FoxgloveSDK.Editor.TerunServiceDtoReflectionValidator.Validate(
                typeof(Phase141DSharedWarningReferences),
                Unity.FoxgloveSDK.Editor.TerunServiceDtoSide.Request,
                "/phase141d/reflection-warning-memo");
            run.Check(reflectionWarningMemo.Count(diagnostic => diagnostic.Id == "TERUNSERVICE007") == 1,
                "141D-11d: reflection validator memoizes warning-only shared DTO types");

            var reflectionResponse = Unity.FoxgloveSDK.Editor.TerunServiceDtoReflectionValidator.Validate(
                typeof(Phase187ReflectionResponse),
                Unity.FoxgloveSDK.Editor.TerunServiceDtoSide.Response,
                "/phase187/reflection-response");
            run.Check(!reflectionResponse.Any(diagnostic => diagnostic.Id == "TERUNSERVICE007"
                                                         && diagnostic.Path.Contains("readOnlyScalar", StringComparison.Ordinal)),
                "187-032B: reflection accepts serializable get-only response properties without request-only warnings");
        }

        private static void VerifyValidationWiringAndReleaseMetadata(ValidationRun run)
        {
            // 141C-14, 141C-17, and 141C-19 migrated to RuntimeValidationSurfaceAndRegistryWiringContractsTests.
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            var releases = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/AnalyzerReleases.Shipped.md");

            run.Check(registry.Contains("--phase141c", StringComparison.Ordinal)
                  && registry.Contains("TerunServiceDtoSerializationAnalyzerValidation.Validate", StringComparison.Ordinal),
                "141C-15: validation registry wires --phase141c");
            run.Check(releases.Contains("TERUNSERVICE007", StringComparison.Ordinal)
                  && releases.Contains("TERUNSERVICE008", StringComparison.Ordinal),
                "141C-16: analyzer release metadata lists DTO warning and cycle diagnostics");
            run.Check(releases.Contains("TERUNSERVICE009", StringComparison.Ordinal),
                "141D-12: analyzer release metadata lists DTO depth-limit diagnostic");
        }

        private static bool HasDiagnostic(IEnumerable<Diagnostic> diagnostics, string id, string pathFragment, string typeFragment)
        {
            return diagnostics.Any(diagnostic =>
            {
                var message = diagnostic.GetMessage();
                return diagnostic.Id == id
                       && message.Contains(pathFragment, StringComparison.Ordinal)
                       && message.Contains(typeFragment, StringComparison.Ordinal);
            });
        }

        private static GeneratorDriverRunResult RunGenerator(string source)
        {
            var syntaxTree = CSharpSyntaxTree.ParseText(
                source + UnityScriptingStubSource(),
                CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9));
            var compilation = CSharpCompilation.Create(
                "Phase141CTerunServiceDtoFixture",
                new[] { syntaxTree },
                References(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            GeneratorDriver driver = CSharpGeneratorDriver.Create(
                new ISourceGenerator[] { new FoxgloveLogSourceGenerator().AsSourceGenerator() },
                parseOptions: CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp9));
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var generatorDiagnostics);
            var errors = outputCompilation.GetDiagnostics()
                .Concat(generatorDiagnostics)
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error
                                     && !diagnostic.Id.StartsWith("TERUNSERVICE", StringComparison.Ordinal))
                .ToArray();
            if (errors.Length != 0)
            {
                var formatted = string.Join(Environment.NewLine, errors.Select(diagnostic => diagnostic.ToString()));
                throw new InvalidOperationException("Phase141C fixture compilation or generator errors:" + Environment.NewLine + formatted);
            }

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
                throw new InvalidOperationException("TRUSTED_PLATFORM_ASSEMBLIES host data is required for Phase141C Roslyn reference resolution.");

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

        private static string UnityScriptingStubSource()
            => @"
namespace UnityEngine.Scripting
{
    public sealed class PreserveAttribute : System.Attribute {}
}
";

        private static string ValidDtoFixtureSource()
            => @"
using System;
using System.Collections.Generic;
using Terun;
using Unity.FoxgloveSDK.Components;

namespace UnityEngine
{
    public class Object {}
    public class GameObject : Object {}
    public class Component : Object {}
    public class MonoBehaviour : Component {}
    public class Transform : Component {}
}

namespace Phase141C
{
    public enum Mode { Idle, Run }

    public sealed class NestedPose
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double? Z { get; set; }
    }

    public sealed class ValidRequest
    {
        public string Name { get; set; }
        public Mode Mode;
        public DateTime Timestamp { get; set; }
        public Guid CorrelationId { get; set; }
        public TimeSpan Duration { get; set; }
        public NestedPose Pose { get; set; }
        public List<NestedPose> History { get; set; }
        public List<int> Samples { get; set; }
        public Dictionary<string, NestedPose> NamedPoses { get; set; }
        public int[] Counts { get; set; }
    }

    public sealed class ValidResponse
    {
        public bool Ok { get; set; }
        public Dictionary<string, string> Metadata { get; set; }
    }

    public partial class ValidServices
    {
        [TerunService(""/phase141c/valid"")]
        private ValidResponse Valid(ValidRequest request)
        {
            return new ValidResponse { Ok = request != null };
        }
    }
}
";
    }
}
