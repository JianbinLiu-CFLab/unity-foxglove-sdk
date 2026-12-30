// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Purpose: Lock all independently installable analyzer sets and emitter parity.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Unity2Foxglove.Ros2Bridge.Editor;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    public sealed class TerunAnalyzerCompositionContractTests
    {
        private const string Namespace =
            "AnalyzerCompositionFixtures";
        private const string ClassName = "CompositionHost";
        private const string CoreHint =
            "AnalyzerCompositionFixtures_CompositionHost_Terun.g.cs";
        private const string R2fuHint =
            "AnalyzerCompositionFixtures_CompositionHost_"
            + "unity2foxglove_r2fu_typed_ros2_Terun.g.cs";
        private const string BridgeHint =
            "AnalyzerCompositionFixtures_CompositionHost_"
            + "unity2foxglove_ros2bridge_typed_cdr_Terun.g.cs";

        private const string FixtureSource = @"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace UnityEngine.Scripting
{
    [global::System.AttributeUsage(global::System.AttributeTargets.All)]
    public sealed class PreserveAttribute : global::System.Attribute
    {
    }
}
#if COMPOSITION_R2FU
namespace Terun.CustomRos2Typesupport
{
    public static class TerunRos2CustomTypesupportMetadata
    {
        public const int InterfaceRevision = 1;
        public const string InterfaceDigest = ""composition-digest"";
        public const string BaseRuntimePackageId = ""composition-runtime"";
    }
}
#endif
namespace AnalyzerCompositionFixtures
{
    public partial class CompositionHost
    {
        [Terun(""/phase186/composition/core"")]
        private int _core;

#if COMPOSITION_R2FU
        [Terun(""/phase186/composition/r2fu"",
            Mode = TerunFlow.PublishAndSubscribe,
            PublishTransportIds = new[] { ""unity2foxglove.r2fu"" },
            SubscribeTransportId = ""unity2foxglove.r2fu"")]
        private global::Terun.Samples.SampleCustomState _r2fu =
            new global::Terun.Samples.SampleCustomState();
#endif

        [Terun(""/phase186/composition/bridge"",
            Mode = TerunFlow.PublishAndSubscribe,
            PublishTransportIds = new[] { ""unity2foxglove.ros2bridge"" },
            SubscribeTransportId = ""unity2foxglove.ros2bridge"")]
        private global::Terun.Samples.SampleCustomState _bridge =
            new global::Terun.Samples.SampleCustomState();
    }
}";

        public static IEnumerable<object[]> AnalyzerSets()
        {
            yield return new object[]
            {
                "SDK-only",
                TerunAnalyzerTestComposition.CoreOnly(),
                new[] { CoreHint },
                false,
                false,
            };
            yield return new object[]
            {
                "R2FU-only",
                WithCore(
                    TerunAnalyzerTestComposition.R2fuOnly()),
                new[] { CoreHint, R2fuHint },
                true,
                false,
            };
            yield return new object[]
            {
                "Bridge-only",
                WithCore(
                    TerunAnalyzerTestComposition.BridgeOnly()),
                new[] { CoreHint, BridgeHint },
                false,
                true,
            };
            yield return new object[]
            {
                "all-installed",
                TerunAnalyzerTestComposition.AllProviders(),
                new[] { CoreHint, R2fuHint, BridgeHint },
                true,
                true,
            };
        }

        [Theory]
        [MemberData(nameof(AnalyzerSets))]
        public void IndependentAnalyzerSetsEmitOnlyOwnedUniqueHints(
            string name,
            ISourceGenerator[] generators,
            string[] expectedHints,
            bool includeR2fu,
            bool includeBridge)
        {
            var execution = Run(
                generators,
                includeR2fu,
                includeBridge);
            var result = execution.RunResult;
            var generated = Sources(result);
            var ownedHints = generated.Keys
                .Where(hint =>
                    string.Equals(hint, CoreHint, StringComparison.Ordinal)
                    || string.Equals(hint, R2fuHint, StringComparison.Ordinal)
                    || string.Equals(hint, BridgeHint, StringComparison.Ordinal))
                .OrderBy(hint => hint, StringComparer.Ordinal)
                .ToArray();

            Assert.Equal(
                expectedHints.OrderBy(
                    hint => hint,
                    StringComparer.Ordinal),
                ownedHints);
            Assert.Equal(
                generated.Count,
                generated.Keys
                    .Distinct(StringComparer.Ordinal)
                    .Count());
            Assert.All(
                result.Results,
                generatorResult =>
                    Assert.Null(generatorResult.Exception));
            Assert.Empty(
                result.Diagnostics.Where(diagnostic =>
                    diagnostic.Severity
                    == DiagnosticSeverity.Error));
            Assert.DoesNotContain(
                execution.GeneratorDiagnostics,
                diagnostic =>
                    diagnostic.Severity
                    == DiagnosticSeverity.Error);
            Assert.DoesNotContain(
                execution.OutputCompilation.GetDiagnostics(),
                diagnostic =>
                    diagnostic.Severity
                    == DiagnosticSeverity.Error);
            Assert.False(
                string.IsNullOrWhiteSpace(name));
        }

        [Fact]
        public void PhysicalAndRoslynProviderEmittersStayEquivalent()
        {
            var generated = Sources(
                Run(
                    TerunAnalyzerTestComposition
                        .AllProviders(),
                    includeR2fu: true,
                    includeBridge: true)
                    .RunResult);
            var type = PhysicalType();

            Assert.Equal(
                TerunR2fuSourceEmitter.Emit(type),
                generated[R2fuHint]);
            Assert.Equal(
                TerunBridgeSourceEmitter
                    .EmitBridgeContribution(type),
                generated[BridgeHint]);
            Assert.Contains(
                "ITerunBridgeGeneratedSubscribeSource",
                generated[BridgeHint],
                StringComparison.Ordinal);
            Assert.Contains(
                "terun_interfaces_v1/msg/"
                + "SampleCustomStateE57FAE86F8FEEnvelope",
                generated[BridgeHint],
                StringComparison.Ordinal);
            Assert.Contains(
                "464ef4aa9e0d21a5464d79344cdf45a5bca72c7f8706b5059aad47fae8dc8ecf",
                generated[BridgeHint],
                StringComparison.Ordinal);
            Assert.Contains(
                "writer.WriteUInt16((ushort)",
                generated[BridgeHint],
                StringComparison.Ordinal);
            Assert.Contains(
                "reader.ReadUInt16()",
                generated[BridgeHint],
                StringComparison.Ordinal);
        }

        [Fact]
        public void BothHostsDiagnoseExplicitMultiMemberNativePublish()
        {
            const string topic = "/phase223/group";
            const string provider = "unity2foxglove.r2fu";
            var dto = typeof(global::Terun.Samples.SampleCustomState);
            var members = new[] { "Left", "Right" }.Select(name => new TerunGenerationMember(
                Namespace, ClassName, name, "field", dto.FullName, false, false, string.Empty,
                topic, -1f, string.Empty, 1, 0f, "field", 0, string.Empty,
                mode: 1, typeShape: TerunReflectionTypeShapeBuilder.Build(dto),
                namedArgumentPresence: TerunNamedArgumentPresence.PublishTransportIds,
                publishTransportIds: new[] { provider })).ToArray();
            var type = Assert.Single(TerunGenerationModel.FromMembers(members).Types);
            string declarations = string.Join(Environment.NewLine, members.Select(member =>
                $"[Terun(\"{topic}\", PublishTransportIds = new[] {{ \"{provider}\" }})] public global::{dto.FullName} {member.MemberName};"));
            var source = $"using Terun; using Unity.FoxgloveSDK.Components; namespace {Namespace} {{ public partial class {ClassName} {{ {declarations} }} }}";
            var execution = Run(TerunAnalyzerTestComposition.R2fuOnly(), true, false, source);
            var diagnostic = Assert.Single(execution.GeneratorDiagnostics, value => value.Id == "FOXR2F012");
            Assert.True(diagnostic.Location.IsInSource);
            Assert.Contains(topic, diagnostic.GetMessage());
            var error = Assert.Throws<InvalidOperationException>(() => TerunR2fuSourceEmitter.Emit(type));
            Assert.Contains("FOXR2F012", error.Message);
            Assert.Contains(diagnostic.GetMessage(), error.Message);
        }

        [Theory]
        [InlineData("global::System.IO.MemoryStream", "System.IO.MemoryStream")]
        [InlineData("DerivedTask", "AnalyzerCompositionFixtures.DerivedTask")]
        public void RoslynHostRejectsStreamAndTaskDerivedDtoMembers(string declaredType, string reportedType)
        {
            var source = "namespace AnalyzerCompositionFixtures { "
                + "public class DerivedTask : global::System.Threading.Tasks.Task { public DerivedTask() : base(() => { }) { } } "
                + "public class PayloadDto { public " + declaredType + " Payload = new " + declaredType + "(); } "
                + "public partial class CompositionHost { "
                + "[global::Terun.Terun(\"/phase235/dto\", PublishTransportIds = new[] { \"unity2foxglove.r2fu\" })] "
                + "private PayloadDto _value = new PayloadDto(); } }";
            var execution = Run(TerunAnalyzerTestComposition.R2fuOnly(), true, false, source);

            var diagnostic = Assert.Single(execution.GeneratorDiagnostics, value => value.Id == "FOXR2F009");
            Assert.Contains(reportedType, diagnostic.GetMessage(), StringComparison.Ordinal);
        }

        private static AnalyzerExecution Run(
            ISourceGenerator[] generators,
            bool includeR2fu,
            bool includeBridge,
            string source = FixtureSource)
        {
            var preprocessorSymbols =
                includeR2fu
                    ? new[]
                    {
                        "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                        "TERUN_CUSTOM_ROS2_INTERFACES",
                        "COMPOSITION_R2FU",
                    }
                    : Array.Empty<string>();
            var parseOptions = new CSharpParseOptions(
                LanguageVersion.CSharp9,
                preprocessorSymbols: preprocessorSymbols);
            var compilation = CSharpCompilation.Create(
                "phase186_analyzer_composition_contract",
                new[]
                {
                    CSharpSyntaxTree.ParseText(
                        source,
                        parseOptions),
                },
                PlatformReferences(
                    includeR2fu,
                    includeBridge),
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary));
            GeneratorDriver driver =
                CSharpGeneratorDriver.Create(
                    generators,
                    parseOptions: parseOptions);
            driver = driver.RunGeneratorsAndUpdateCompilation(
                compilation,
                out var outputCompilation,
                out var generatorDiagnostics);
            return new AnalyzerExecution(
                driver.GetRunResult(),
                outputCompilation,
                generatorDiagnostics);
        }

        private static ISourceGenerator[] WithCore(
            ISourceGenerator[] providerGenerators)
            => TerunAnalyzerTestComposition.CoreOnly()
                .Concat(providerGenerators)
                .ToArray();

        private static Dictionary<string, string> Sources(
            GeneratorDriverRunResult result)
            => result.Results
                .SelectMany(item => item.GeneratedSources)
                .ToDictionary(
                    item => item.HintName,
                    item => item.SourceText.ToString(),
                    StringComparer.Ordinal);

        private static MetadataReference[] PlatformReferences(
            bool includeR2fu,
            bool includeBridge)
        {
            var trusted = (string)AppContext.GetData(
                "TRUSTED_PLATFORM_ASSEMBLIES");
            var references = trusted
                .Split(Path.PathSeparator)
                .Where(path =>
                    !string.IsNullOrWhiteSpace(path))
                .Concat(
                    new[]
                    {
                        typeof(TerunAttribute).Assembly.Location,
                    });
            if (includeR2fu)
            {
                references = references.Concat(
                    new[]
                    {
                        typeof(
                            Unity2Foxglove.Ros2ForUnity.Native
                                .TerunRos2TransportProvider)
                            .Assembly.Location,
                        typeof(
                            terun_interfaces_v1.msg
                                .SampleCustomStateE57FAE86F8FEEnvelope)
                            .Assembly.Location,
                    });
            }
            if (includeBridge)
            {
                references = references.Concat(
                    new[]
                    {
                        typeof(
                            Unity2Foxglove.Ros2Bridge
                                .Ros2BridgeFrame)
                            .Assembly.Location,
                    });
            }

            return references
                .Distinct(
                    StringComparer.OrdinalIgnoreCase)
                .Select(
                    path => MetadataReference
                        .CreateFromFile(path))
                .ToArray();
        }

        private sealed class AnalyzerExecution
        {
            internal AnalyzerExecution(
                GeneratorDriverRunResult runResult,
                Compilation outputCompilation,
                IEnumerable<Diagnostic> generatorDiagnostics)
            {
                RunResult = runResult;
                OutputCompilation = outputCompilation;
                GeneratorDiagnostics =
                    generatorDiagnostics.ToArray();
            }

            internal GeneratorDriverRunResult RunResult { get; }
            internal Compilation OutputCompilation { get; }
            internal Diagnostic[] GeneratorDiagnostics { get; }
        }

        private static TerunGenerationType PhysicalType()
        {
            var r2fuType = typeof(global::Terun.Samples.SampleCustomState);
            var bridgeType = r2fuType;
            var members = new[]
            {
                new TerunGenerationMember(
                    Namespace,
                    ClassName,
                    "_core",
                    "field",
                    typeof(int).FullName,
                    isValueType: true,
                    isArray: false,
                    elementTypeName: string.Empty,
                    topic:
                        "/phase186/composition/core",
                    hz: -1f,
                    schemaName: string.Empty,
                    policy: 1,
                    tolerance: 0f,
                    hostKind: "field",
                    rawMemberOrder: 0,
                    conditionalSymbols: string.Empty,
                    typeShape:
                        TerunReflectionTypeShapeBuilder
                            .Build(typeof(int))),
                new TerunGenerationMember(
                    Namespace,
                    ClassName,
                    "_r2fu",
                    "field",
                    r2fuType.FullName,
                    isValueType: false,
                    isArray: false,
                    elementTypeName: string.Empty,
                    topic:
                        "/phase186/composition/r2fu",
                    hz: -1f,
                    schemaName: string.Empty,
                    policy: 1,
                    tolerance: 0f,
                    hostKind: "field",
                    rawMemberOrder: 1,
                    conditionalSymbols: string.Empty,
                    mode: 3,
                    typeShape:
                        TerunReflectionTypeShapeBuilder
                            .Build(r2fuType),
                    generatesWebSocketCodec: false,
                    namedArgumentPresence:
                        TerunNamedArgumentPresence.Mode
                        | TerunNamedArgumentPresence
                            .PublishTransportIds
                        | TerunNamedArgumentPresence
                            .SubscribeTransportId,
                    publishTransportIds: new[]
                    {
                        "unity2foxglove.r2fu",
                    },
                    subscribeTransportId:
                        "unity2foxglove.r2fu"),
                new TerunGenerationMember(
                    Namespace,
                    ClassName,
                    "_bridge",
                    "field",
                    bridgeType.FullName,
                    isValueType: false,
                    isArray: false,
                    elementTypeName: string.Empty,
                    topic:
                        "/phase186/composition/bridge",
                    hz: -1f,
                    schemaName: string.Empty,
                    policy: 1,
                    tolerance: 0f,
                    hostKind: "field",
                    rawMemberOrder: 2,
                    conditionalSymbols: string.Empty,
                    mode: 3,
                    typeShape:
                        TerunReflectionTypeShapeBuilder
                            .Build(bridgeType),
                    generatesWebSocketCodec: false,
                    namedArgumentPresence:
                        TerunNamedArgumentPresence.Mode
                        | TerunNamedArgumentPresence
                            .PublishTransportIds
                        | TerunNamedArgumentPresence
                            .SubscribeTransportId,
                    publishTransportIds: new[]
                    {
                        "unity2foxglove.ros2bridge",
                    },
                    subscribeTransportId:
                        "unity2foxglove.ros2bridge"),
            };
            return Assert.Single(
                TerunGenerationModel
                    .FromMembers(members)
                    .Types);
        }
    }
}
