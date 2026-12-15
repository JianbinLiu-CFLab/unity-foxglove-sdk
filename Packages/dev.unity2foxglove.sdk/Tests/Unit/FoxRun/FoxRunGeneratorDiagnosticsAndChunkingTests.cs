// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/FoxRun
// Purpose: Behavioral tests for FoxRun Roslyn generator diagnostics, descriptor carrier chunking, aggregate messages, and namespace naming.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.FoxRun
{
    [Trait("Domain", "FoxRun")]
    public sealed class FoxRunGeneratorDiagnosticsAndChunkingTests
    {
        [Fact]
        public void RoslynGeneratorValidatesOnlyIfConditionMemberAndRequiresBool()
        {
            const string validSource = @"
using Unity.FoxgloveSDK.Components;
namespace Demo.OnlyIfValid
{
    public partial class ValidOnlyIfHost
    {
        private bool _activeField;
        private bool ActiveProp => _activeField;
        private bool CheckActive() => _activeField;

        [FoxRun(""/plan228/onlyif/field"", OnlyIf = nameof(_activeField))]
        public float FromField;

        [FoxRun(""/plan228/onlyif/prop"", OnlyIf = nameof(ActiveProp))]
        public float FromProp;

        [FoxRun(""/plan228/onlyif/method"", OnlyIf = nameof(CheckActive))]
        public float FromMethod;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";

            var validRun = RunFoxRunRoslynGenerator(validSource, "ValidOnlyIfHost.cs", verifyOutputCompiles: true);
            Assert.DoesNotContain(validRun.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
            Assert.Contains(validRun.GeneratedTrees, t => t.FilePath.EndsWith("Demo_OnlyIfValid_ValidOnlyIfHost_FoxRun.g.cs", StringComparison.Ordinal));

            const string missingMemberSource = @"
using Unity.FoxgloveSDK.Components;
namespace Demo.OnlyIfInvalid
{
    public partial class MissingOnlyIfHost
    {
        [FoxRun(""/plan228/onlyif/missing"", OnlyIf = ""DoesNotExist"")]
        public float Speed;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";

            var missingRun = RunFoxRunRoslynGenerator(missingMemberSource, "MissingOnlyIfHost.cs", verifyOutputCompiles: false);
            var missingDiag = Assert.Single(missingRun.Diagnostics, d => d.Id == "FOXRUN015");
            Assert.Equal(DiagnosticSeverity.Error, missingDiag.Severity);

            const string nonBoolSource = @"
using Unity.FoxgloveSDK.Components;
namespace Demo.OnlyIfInvalid
{
    public partial class NonBoolOnlyIfHost
    {
        private int _notBool = 1;

        [FoxRun(""/plan228/onlyif/nonbool"", OnlyIf = nameof(_notBool))]
        public float Speed;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";

            var nonBoolRun = RunFoxRunRoslynGenerator(nonBoolSource, "NonBoolOnlyIfHost.cs", verifyOutputCompiles: false);
            var nonBoolDiag = Assert.Single(nonBoolRun.Diagnostics, d => d.Id == "FOXRUN016");
            Assert.Equal(DiagnosticSeverity.Error, nonBoolDiag.Severity);
        }

        [Fact]
        public void DescriptorCarrierChunksLargeJsonBelowLimitAndPreservesSmallReadonlyShape()
        {
            const int chunkSwitchThreshold = 60000;
            const int maxChunkEscapedLength = 16000;

            const string smallJson = "{\"descriptorVersion\":5,\"topics\":[\"/plan228/small\"]}";
            var smallSource = FoxRunDescriptorCarrierEmitter.DescriptorCarrierSource(smallJson);
            Assert.Empty(ExtractDescriptorChunkLiteralTokens(smallSource));
            Assert.Equal(smallJson, CompileAndReadDescriptorCarrierJson(smallSource, "SmallDescriptorCarrierProbe"));

            var exactThresholdJson = new string('a', chunkSwitchThreshold);
            Assert.Equal(chunkSwitchThreshold, FoxRunDescriptorCarrierEmitter.EscapeStringLiteral(exactThresholdJson).Length);
            var exactThresholdSource = FoxRunDescriptorCarrierEmitter.DescriptorCarrierSource(exactThresholdJson);
            Assert.Empty(ExtractDescriptorChunkLiteralTokens(exactThresholdSource));
            Assert.Equal(exactThresholdJson, CompileAndReadDescriptorCarrierJson(exactThresholdSource, "ExactThresholdDescriptorCarrierProbe"));

            var overThresholdJson = new string('a', chunkSwitchThreshold + 1);
            var overThresholdSource = FoxRunDescriptorCarrierEmitter.DescriptorCarrierSource(overThresholdJson);
            var overThresholdChunks = ExtractDescriptorChunkLiteralTokens(overThresholdSource);
            Assert.Equal(4, overThresholdChunks.Count);
            Assert.All(overThresholdChunks, literal =>
            {
                var escapedLength = literal.Token.Text.Length - 2;
                Assert.InRange(escapedLength, 1, maxChunkEscapedLength);
                Assert.InRange(literal.Token.ValueText.Length, 1, maxChunkEscapedLength);
            });
            Assert.Equal(overThresholdJson, CompileAndReadDescriptorCarrierJson(overThresholdSource, "OverThresholdDescriptorCarrierProbe"));

            // Place escapes, CJK characters, and UTF-16 surrogate-pair emoji right across 16,000-char chunk boundaries.
            var escapedBoundaryJson =
                "{\"note\":\""
                + new string('b', 15986) + "\\\"line1\nline2\\path"
                + new string('c', 15975) + "\u65e5\u672c\u8a9e\U0001F680\u0001"
                + new string('d', 30000)
                + "\"}";
            Assert.True(FoxRunDescriptorCarrierEmitter.EscapeStringLiteral(escapedBoundaryJson).Length > chunkSwitchThreshold);
            var complexSource = FoxRunDescriptorCarrierEmitter.DescriptorCarrierSource(escapedBoundaryJson);
            var complexChunks = ExtractDescriptorChunkLiteralTokens(complexSource);
            Assert.True(complexChunks.Count >= 4);
            Assert.All(complexChunks, literal =>
            {
                var escapedLength = literal.Token.Text.Length - 2;
                Assert.InRange(escapedLength, 1, maxChunkEscapedLength);
                Assert.InRange(literal.Token.ValueText.Length, 1, maxChunkEscapedLength);
            });
            Assert.Equal(escapedBoundaryJson, CompileAndReadDescriptorCarrierJson(complexSource, "ComplexUnicodeDescriptorCarrierProbe"));
        }

        [Fact]
        public void SharedDiagnosticMapCoversValidatorErrorIdsAndFallsBackWithoutThrowingOnUnknownIds()
        {
            Assert.Equal("FOXRUN008", Diags.Shared("FOXRUN008").Id);
            Assert.Equal(DiagnosticSeverity.Error, Diags.Shared("FOXRUN008").DefaultSeverity);
            Assert.Equal("FOXRUN011", Diags.Shared("FOXRUN011").Id);
            Assert.Equal("FOXRUN012", Diags.Shared("FOXRUN012").Id);
            Assert.Equal("FOXRUN013", Diags.Shared("FOXRUN013").Id);
            Assert.Equal("FOXRUN014", Diags.Shared("FOXRUN014").Id);
            Assert.Equal(DiagnosticSeverity.Error, Diags.Shared("FOXRUN014").DefaultSeverity);

            var unknownShared = Diags.Shared("FOXRUN999");
            Assert.Equal("FOXRUN000", unknownShared.Id);
            Assert.Equal(DiagnosticSeverity.Error, unknownShared.DefaultSeverity);
            Assert.Contains("FOXRUN999", unknownShared.MessageFormat.ToString(), StringComparison.Ordinal);

            var unknownMember = Diags.Member("FOXRUN998");
            Assert.Equal("FOXRUN000", unknownMember.Id);
            Assert.Equal(DiagnosticSeverity.Error, unknownMember.DefaultSeverity);

            var unknownService = Diags.Service("FOXSERVICE999");
            Assert.Equal("FOXSERVICE000", unknownService.Id);
            Assert.Equal(DiagnosticSeverity.Error, unknownService.DefaultSeverity);
            Assert.Contains("FOXSERVICE999", unknownService.MessageFormat.ToString(), StringComparison.Ordinal);
        }

        [Fact]
        public void RoslynGeneratorEmitsAggregateMessagesAndReportsInvalidAggregateDiagnostics()
        {
            const string validAggregateSource = @"
using Unity.FoxgloveSDK.Components;
namespace Demo.AggregateValid
{
    [FoxRunMessage(""/plan228/aggregate"", Hz = 20f)]
    public partial class TelemetryPacket
    {
        [FoxRunField(""x_val"")]
        public float X;

        [FoxRunField]
        public int Count;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";

            var validRun = RunFoxRunRoslynGenerator(validAggregateSource, "ValidAggregate.cs", verifyOutputCompiles: true);
            Assert.DoesNotContain(validRun.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
            var descriptor = ParseGeneratedDescriptorJson(validRun);
            var typeToken = Assert.Single(descriptor["types"]);
            var members = (JArray)typeToken["members"];
            Assert.Equal(2, members.Count);
            Assert.All(members, m => Assert.True(m.Value<bool>("isAggregateMember")));
            Assert.All(members, m => Assert.Equal("Demo.AggregateValid.TelemetryPacket", m.Value<string>("schemaName")));

            const string fieldWithoutMessageSource = @"
using Unity.FoxgloveSDK.Components;
namespace Demo.AggregateErrors
{
    public partial class MissingMessageAttrHost
    {
        [FoxRunField]
        public float Orphan;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";
            var missingAttrRun = RunFoxRunRoslynGenerator(fieldWithoutMessageSource, "MissingMsgAttr.cs", verifyOutputCompiles: false);
            Assert.Contains(missingAttrRun.Diagnostics, d => d.Id == "FOXRUN018" && d.Severity == DiagnosticSeverity.Error);

            const string mixedAggregateSource = @"
using Unity.FoxgloveSDK.Components;
namespace Demo.AggregateErrors
{
    [FoxRunMessage(""/plan228/mixed_agg"")]
    public partial class MixedAggregateHost
    {
        [FoxRunField]
        public float AggField;

        [FoxRun(""/plan228/mixed_agg"")]
        public float DirectField;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";
            var mixedRun = RunFoxRunRoslynGenerator(mixedAggregateSource, "MixedAgg.cs", verifyOutputCompiles: false);
            Assert.Contains(mixedRun.Diagnostics, d => d.Id == "FOXRUN019" && d.Severity == DiagnosticSeverity.Error);

            const string arrayAggregateSource = @"
using Unity.FoxgloveSDK.Components;
namespace Demo.AggregateErrors
{
    [FoxRunMessage(""/plan228/array_agg"")]
    public partial class ArrayAggregateHost
    {
        [FoxRunField]
        public float[] Samples;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";
            var arrayRun = RunFoxRunRoslynGenerator(arrayAggregateSource, "ArrayAgg.cs", verifyOutputCompiles: false);
            Assert.Contains(arrayRun.Diagnostics, d => d.Id == "FOXRUN020" && d.Severity == DiagnosticSeverity.Error);

            const string duplicateJsonNameSource = @"
using Unity.FoxgloveSDK.Components;
namespace Demo.AggregateErrors
{
    [FoxRunMessage(""/plan228/dup_agg"")]
    public partial class DuplicateJsonAggregateHost
    {
        [FoxRunField(""same"")]
        public float First;

        [FoxRunField(""same"")]
        public float Second;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";
            var duplicateRun = RunFoxRunRoslynGenerator(duplicateJsonNameSource, "DupAgg.cs", verifyOutputCompiles: false);
            Assert.Contains(duplicateRun.Diagnostics, d => d.Id == "FOXRUN022" && d.Severity == DiagnosticSeverity.Error);
        }

        [Fact]
        public void RoslynGeneratorPreservesNamespaceNamesHzToleranceMixedPolicyAndUnsupportedNestedTypeErrors()
        {
            const string multiNamespaceSource = @"
using Unity.FoxgloveSDK.Components;
namespace Alpha.Sim
{
    public partial class Telemetry
    {
        [FoxRun(""/plan228/omitted_hz"")]
        public float OmittedHz;

        [FoxRun(""/plan228/explicit_hz"", Hz = 25f, Policy = FoxRunPolicy.Change, Tolerance = 2)]
        public float ExplicitHzIntTolerance;

        [FoxRun(""/plan228/mixed_policy"", Policy = FoxRunPolicy.FixedRate, Hz = 10f)]
        public int FirstMixed;

        [FoxRun(""/plan228/mixed_policy"", Policy = FoxRunPolicy.Change, Hz = 5f)]
        public int SecondMixed;
    }
}
namespace Beta.Sim
{
    public partial class Telemetry
    {
        [FoxRun(""/plan228/beta"")]
        public int BetaValue;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";

            var run = RunFoxRunRoslynGenerator(multiNamespaceSource, "MultiNs.cs", verifyOutputCompiles: true);
            Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
            Assert.Contains(run.Diagnostics, d => d.Id == "FOXRUN005" && d.Severity == DiagnosticSeverity.Warning);

            var generatedFiles = run.GeneratedTrees.Select(t => Path.GetFileName(t.FilePath)).ToArray();
            Assert.Contains("Alpha_Sim_Telemetry_FoxRun.g.cs", generatedFiles);
            Assert.Contains("Beta_Sim_Telemetry_FoxRun.g.cs", generatedFiles);

            var descriptor = ParseGeneratedDescriptorJson(run);
            var alphaType = descriptor["types"].Single(t => t.Value<string>("namespace") == "Alpha.Sim");
            var omittedMember = alphaType["members"].Single(m => m.Value<string>("memberName") == "OmittedHz");
            var explicitMember = alphaType["members"].Single(m => m.Value<string>("memberName") == "ExplicitHzIntTolerance");
            Assert.Equal("Roslyn", omittedMember.Value<string>("hostKind"));
            Assert.False(omittedMember["normalizedSchedule"].Value<bool>("hasExplicitHz"));
            Assert.True(explicitMember["normalizedSchedule"].Value<bool>("hasExplicitHz"));
            Assert.Equal(25f, explicitMember.Value<float>("hz"));
            Assert.Equal(2f, explicitMember.Value<float>("tolerance"));

            const string supportedNestedSource = @"
using Unity.FoxgloveSDK.Components;
namespace Demo.NestedShape
{
    public sealed class SupportedNestedPayload
    {
        public int Count;
    }

    public partial class SupportedNestedHost
    {
        [FoxRun(""/plan228/nested_supported"")]
        public SupportedNestedPayload Supported;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";

            var supportedNestedRun = RunFoxRunRoslynGenerator(supportedNestedSource, "SupportedNestedShape.cs", verifyOutputCompiles: true);
            Assert.DoesNotContain(supportedNestedRun.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
            var nestedDescriptor = ParseGeneratedDescriptorJson(supportedNestedRun);
            var supportedMember = nestedDescriptor["types"]
                .SelectMany(t => t["members"])
                .Single(m => m.Value<string>("memberName") == "Supported");
            Assert.Equal("Object", supportedMember["typeShape"].Value<string>("kind"));

            const string unsupportedCyclicSource = @"
using Unity.FoxgloveSDK.Components;
namespace Demo.NestedShapeInvalid
{
    public sealed class UnsupportedCyclicPayload
    {
        public UnsupportedCyclicPayload Self;
    }

    public partial class UnsupportedNestedHost
    {
        [FoxRun(""/plan228/nested_unsupported"")]
        public UnsupportedCyclicPayload Unsupported;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";

            var unsupportedNestedRun = RunFoxRunRoslynGenerator(unsupportedCyclicSource, "UnsupportedNestedShape.cs", verifyOutputCompiles: false);
            Assert.Contains(unsupportedNestedRun.Diagnostics, d => d.Id == "FOXRUN006" && d.Severity == DiagnosticSeverity.Error);
        }

        private static GeneratorDriverRunResult RunFoxRunRoslynGenerator(string source, string filePath, bool verifyOutputCompiles)
        {
            var trees = verifyOutputCompiles
                ? new[]
                {
                    CSharpSyntaxTree.ParseText(source, path: filePath),
                    CSharpSyntaxTree.ParseText(GeneratedPublishCompileSurface, path: "GeneratedPublishCompileSurface.g.cs")
                }
                : new[] { CSharpSyntaxTree.ParseText(source, path: filePath) };
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator)
                .Append(typeof(FoxRunAttribute).Assembly.Location)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(path => MetadataReference.CreateFromFile(path));

            var compilation = CSharpCompilation.Create(
                "Plan228GeneratorProbe",
                trees,
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            var inputErrors = compilation.GetDiagnostics()
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .ToArray();
            Assert.Empty(inputErrors);

            GeneratorDriver driver = CSharpGeneratorDriver.Create(new FoxgloveLogSourceGenerator());
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out _);
            if (verifyOutputCompiles)
            {
                var outputErrors = outputCompilation.GetDiagnostics()
                    .Where(d => d.Severity == DiagnosticSeverity.Error)
                    .ToArray();
                Assert.Empty(outputErrors);
                using var emittedImage = new MemoryStream();
                var emitResult = outputCompilation.Emit(emittedImage);
                Assert.True(emitResult.Success, string.Join(Environment.NewLine, emitResult.Diagnostics));
            }
            return driver.GetRunResult();
        }

        private const string GeneratedPublishCompileSurface = @"
using System;
using System.Collections.Generic;
namespace UnityEngine
{
    public static class Debug
    {
        public static void LogWarning(object message) { }
        public static void LogException(Exception exception) { }
    }
}
namespace Unity.FoxgloveSDK.Components
{
    public sealed class FoxgloveManager
    {
        public bool SuppressLivePublishersForReplay { get; set; }
        public FoxRunEncoding ResolveFoxRunEncoding(FoxRunEncoding declaredEncoding, FoxRunFlow flow) => declaredEncoding;
        public void PublishJson<T>(string topic, string schemaName, T payload, ulong logTimeNs) { }
        public void PublishProto<T>(string topic, string schemaName, T payload, ulong logTimeNs) { }
        public void PublishFoxRunJsonBytes(string topic, string schemaName, byte[] payload, ulong logTimeNs) { }
        public void PublishFoxRunMessagePackBytes(string topic, byte[] payload, ulong logTimeNs) { }
        public bool TryPrepareFoxRunMessagePackRecording(string topic, out uint channelId, out string reason) { channelId = 0; reason = string.Empty; return false; }
        public bool TryPublishFoxRunMessagePackRecording(string topic, byte[] payload, ulong logTimeNs, out string reason) { reason = string.Empty; return false; }
        public FoxRunGeneratedTransportFanoutResult PublishGeneratedTransports(IFoxRunGeneratedTransportSource source, int topicIndex, string topic, IReadOnlyList<string> explicitTransportIds, ulong logTimeNs, string suppressedTransportId = """", ulong suppressedGeneration = 0) => default;
    }

    public interface IFoxgloveLogSource
    {
        int FoxgloveLog_TopicCount { get; }
        FoxgloveLogTopicInfo FoxgloveLog_GetTopic(int index);
        void FoxgloveLog_Publish(int topicIndex, FoxgloveManager manager, ulong nowNs);
    }

    public interface IFoxgloveTopicContractSource
    {
        string FoxgloveLog_Origin { get; }
        FoxTopicContract FoxgloveLog_GetContract(int index);
    }

    public interface IFoxgloveTopicBusSource
    {
        void FoxgloveLog_PublishToBus(int topicIndex, FoxTopicBus bus, ulong nowNs);
    }

    public interface IFoxgloveTopicBusDemandSource
    {
        bool FoxgloveLog_HasBusSubscribers(int topicIndex, FoxTopicBus bus);
    }

    public interface IFoxgloveTopicObserverSource
    {
        bool FoxgloveLog_HasObservers(int topicIndex, FoxTopicBus bus);
        void FoxgloveLog_PublishCapturedToObservers(int topicIndex, FoxTopicBus bus, ulong nowNs);
    }

    public interface IFoxgloveTopicSinkSource
    {
        void FoxgloveLog_PublishToSinks(int topicIndex, FoxTopicSinkRouter router, ulong nowNs);
    }

    public interface IFoxglovePublishCaptureSource
    {
        bool FoxgloveLog_BeginCapture(int topicIndex);
        void FoxgloveLog_EndCapture(int topicIndex);
    }

    public interface IFoxglovePublishRecordingSource
    {
        bool FoxgloveLog_IsRecordingReady(int topicIndex, FoxgloveManager manager, out string reason);
        bool FoxgloveLog_RecordCaptured(int topicIndex, FoxgloveManager manager, ulong nowNs, out string reason);
    }

    public interface IFoxglovePublishRecordingPolicySource
    {
        bool FoxgloveLog_ShouldRecord(int topicIndex);
        void FoxgloveLog_MarkRecorded(int topicIndex);
    }

    public interface IFoxRunWebSocketCaptureSource
    {
        void FoxgloveLog_SetWebSocketEncoding(int topicIndex, FoxRunEncoding encoding);
    }

    public interface IFoxglovePublishOriginSource
    {
        bool FoxgloveLog_CanPublishOrigin(int topicIndex, bool explicitTrigger);
    }

    public interface IFoxgloveLogPolicySource
    {
        bool FoxgloveLog_ShouldPublish(int topicIndex, double nowSeconds);
        void FoxgloveLog_MarkPublished(int topicIndex, double nowSeconds);
    }

    public interface IFoxgloveLogConditionSource
    {
        bool FoxgloveLog_CanPublish(int topicIndex);
    }
}";

        private static System.Collections.Generic.List<LiteralExpressionSyntax> ExtractDescriptorChunkLiteralTokens(string source)
        {
            var tree = CSharpSyntaxTree.ParseText(source, path: "DescriptorCarrierChunkProbe.g.cs");
            var parseErrors = tree.GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .ToArray();
            Assert.Empty(parseErrors);

            return tree.GetRoot()
                .DescendantNodes()
                .OfType<VariableDeclaratorSyntax>()
                .Where(declarator => declarator.Identifier.ValueText.StartsWith("DescriptorJsonPart", StringComparison.Ordinal))
                .Select(declarator => declarator.Initializer?.Value as LiteralExpressionSyntax)
                .Where(literal => literal != null && literal.IsKind(SyntaxKind.StringLiteralExpression))
                .ToList();
        }

        private static JObject ParseGeneratedDescriptorJson(GeneratorDriverRunResult runResult)
        {
            var carrierTree = Assert.Single(
                runResult.GeneratedTrees,
                tree => tree.FilePath.EndsWith("FoxRunGeneratedDescriptorInfo.g.cs", StringComparison.Ordinal));
            var json = CompileAndReadDescriptorCarrierJson(carrierTree.GetText().ToString(), "Plan228DescriptorProbe");
            return JObject.Parse(json);
        }

        private static string CompileAndReadDescriptorCarrierJson(string carrierSource, string assemblyName)
        {
            var tree = CSharpSyntaxTree.ParseText(carrierSource, path: "DescriptorCarrier.g.cs");
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(path => MetadataReference.CreateFromFile(path));

            var compilation = CSharpCompilation.Create(
                assemblyName + "_" + Guid.NewGuid().ToString("N"),
                new[] { tree },
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            using var image = new MemoryStream();
            var emit = compilation.Emit(image);
            Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));

            var assembly = Assembly.Load(image.ToArray());
            var carrierType = assembly.GetType(
                "Unity.FoxgloveSDK.Generated.FoxRunGeneratedDescriptorInfo",
                throwOnError: true);
            var field = carrierType.GetField("DescriptorJson", BindingFlags.Public | BindingFlags.Static);
            Assert.NotNull(field);
            Assert.True(field.IsInitOnly);
            return (string)field.GetValue(null);
        }
    }
}
