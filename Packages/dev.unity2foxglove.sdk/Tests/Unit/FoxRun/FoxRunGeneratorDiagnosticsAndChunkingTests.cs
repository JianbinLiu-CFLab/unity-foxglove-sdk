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

            var validRun = RunFoxRunRoslynGenerator(validSource, "ValidOnlyIfHost.cs");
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

            var missingRun = RunFoxRunRoslynGenerator(missingMemberSource, "MissingOnlyIfHost.cs");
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

            var nonBoolRun = RunFoxRunRoslynGenerator(nonBoolSource, "NonBoolOnlyIfHost.cs");
            var nonBoolDiag = Assert.Single(nonBoolRun.Diagnostics, d => d.Id == "FOXRUN016");
            Assert.Equal(DiagnosticSeverity.Error, nonBoolDiag.Severity);
        }

        [Fact]
        public void DescriptorCarrierChunksLargeJsonBelowLimitAndPreservesSmallReadonlyShape()
        {
            const string smallJson = "{\"descriptorVersion\":5,\"topics\":[\"/plan228/small\"]}";
            var smallSource = FoxRunDescriptorCarrierEmitter.DescriptorCarrierSource(smallJson);
            Assert.DoesNotContain("DescriptorJsonPart", smallSource, StringComparison.Ordinal);
            Assert.Equal(smallJson, CompileAndReadDescriptorCarrierJson(smallSource, "SmallDescriptorCarrierProbe"));

            var largePayload = new string('a', 65000);
            var largeJson = "{\"descriptorVersion\":5,\"blob\":\"" + largePayload + "\"}";
            var largeSource = FoxRunDescriptorCarrierEmitter.DescriptorCarrierSource(largeJson);
            Assert.Contains("DescriptorJsonPart0", largeSource, StringComparison.Ordinal);
            Assert.Contains("DescriptorJsonPart1", largeSource, StringComparison.Ordinal);
            Assert.Equal(largeJson, CompileAndReadDescriptorCarrierJson(largeSource, "LargeDescriptorCarrierProbe"));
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

            var validRun = RunFoxRunRoslynGenerator(validAggregateSource, "ValidAggregate.cs");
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
            var missingAttrRun = RunFoxRunRoslynGenerator(fieldWithoutMessageSource, "MissingMsgAttr.cs");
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
            var mixedRun = RunFoxRunRoslynGenerator(mixedAggregateSource, "MixedAgg.cs");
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
            var arrayRun = RunFoxRunRoslynGenerator(arrayAggregateSource, "ArrayAgg.cs");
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
            var duplicateRun = RunFoxRunRoslynGenerator(duplicateJsonNameSource, "DupAgg.cs");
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

            var run = RunFoxRunRoslynGenerator(multiNamespaceSource, "MultiNs.cs");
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

            const string nestedShapeSource = @"
using Unity.FoxgloveSDK.Components;
namespace Demo.NestedShape
{
    public sealed class SupportedNestedPayload
    {
        public int Count;
    }

    public sealed class UnsupportedCyclicPayload
    {
        public UnsupportedCyclicPayload Self;
    }

    public partial class SupportedNestedHost
    {
        [FoxRun(""/plan228/nested_supported"")]
        public SupportedNestedPayload Supported;
    }

    public partial class UnsupportedNestedHost
    {
        [FoxRun(""/plan228/nested_unsupported"")]
        public UnsupportedCyclicPayload Unsupported;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";

            var nestedRun = RunFoxRunRoslynGenerator(nestedShapeSource, "NestedShape.cs");
            Assert.Contains(nestedRun.Diagnostics, d => d.Id == "FOXRUN006" && d.Severity == DiagnosticSeverity.Error);
            var nestedDescriptor = ParseGeneratedDescriptorJson(nestedRun);
            var supportedMember = nestedDescriptor["types"]
                .SelectMany(t => t["members"])
                .Single(m => m.Value<string>("memberName") == "Supported");
            Assert.Equal("Object", supportedMember["typeShape"].Value<string>("kind"));
        }

        private static GeneratorDriverRunResult RunFoxRunRoslynGenerator(string source, string filePath)
        {
            var tree = CSharpSyntaxTree.ParseText(source, path: filePath);
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator)
                .Append(typeof(FoxRunAttribute).Assembly.Location)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(path => MetadataReference.CreateFromFile(path));

            var compilation = CSharpCompilation.Create(
                "Plan228GeneratorProbe",
                new[] { tree },
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            var inputErrors = compilation.GetDiagnostics()
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .ToArray();
            Assert.Empty(inputErrors);

            GeneratorDriver driver = CSharpGeneratorDriver.Create(new FoxgloveLogSourceGenerator());
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out _);
            return driver.GetRunResult();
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
