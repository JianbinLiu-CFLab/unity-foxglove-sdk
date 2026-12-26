// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.Terun
{
    public sealed partial class TerunDeclarationModelTests
    {
        [Fact]
        public void GeneratedMethodNameCollisionsReportStableTerunDiagnostic()
        {
            const string source = @"
using Terun;
using Unity.FoxgloveSDK.Components;
using static Terun.TerunFlow;
using static Terun.TerunPolicy;

namespace Demo
{
    public partial class TriggerCollisions
    {
        [Terun(""/phase184/publish-a"", Policy = Trigger)]
        private int _command;

        [Terun(""/phase184/publish-b"", Policy = Trigger)]
        private int command;

        [Terun(""/phase184/subscribe"", Mode = Subscribe, Policy = Trigger,
            Encoding = TerunEncoding.JSON)]
        private int _incoming;

        public bool Terun_Publish_command_2() => false;
        public bool Terun_PublishAll() => false;
        public bool Terun_Apply_incoming() => false;
        public bool Terun_ApplyAll() => false;
    }
}";
            var compilation = CreateCompilation(source);
            GeneratorDriver driver = CSharpGeneratorDriver.Create(new FoxgloveLogSourceGenerator());
            driver = driver.RunGeneratorsAndUpdateCompilation(
                compilation,
                out var output,
                out _);
            var messages = driver.GetRunResult().Diagnostics
                .Where(diagnostic => diagnostic.Id == "TERUN610")
                .Select(diagnostic => diagnostic.GetMessage())
                .ToArray();

            Assert.Contains(messages, message =>
                message.Contains("Terun_Publish_command_2", StringComparison.Ordinal));
            Assert.Contains(messages, message =>
                message.Contains("Terun_PublishAll", StringComparison.Ordinal));
            Assert.Contains(messages, message =>
                message.Contains("Terun_Apply_incoming", StringComparison.Ordinal));
            Assert.Contains(messages, message =>
                message.Contains("Terun_ApplyAll", StringComparison.Ordinal));
            Assert.DoesNotContain(output.GetDiagnostics(), diagnostic => diagnostic.Id == "CS0111");
        }

        [Fact]
        public void RoslynGeneratorPreservesAggregateInheritedWirePolicyAndFieldNumber()
        {
            var result = RunGenerator(@"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    [TerunMessage(""/phase175/aggregate"")]
    public partial class AggregateState
    {
        [TerunField(""count"", ProtobufFieldNumber = 23)]
        private int _count;
    }
}");
            var descriptor = result.Results
                .Single()
                .GeneratedSources
                .Single(source => source.HintName == "TerunGeneratedDescriptorInfo.g.cs")
                .SourceText
                .ToString();

            Assert.Contains("\\\"encoding\\\":\\\"inherit\\\"", descriptor, StringComparison.Ordinal);
            Assert.Contains(
                "\\\"protobuf\\\":{\\\"fieldNumber\\\":23",
                descriptor,
                StringComparison.Ordinal);
        }

        [Fact]
        public void RoslynGeneratorAcceptsNestedDtoForProtobufContract()
        {
            var result = RunGenerator(@"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    public sealed class VehicleTelemetry
    {
        public string Label;
        public Pose Pose;
    }

    public sealed class Pose
    {
        public float X;
        public float Y;
    }

    public partial class WireState
    {
        [Terun(""/phase175/dto"", Encoding = TerunEncoding.Protobuf)]
        private VehicleTelemetry _telemetry;
    }
}");

            Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Id == "TERUN006");
            Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        }

        [Fact]
        [Trait("Phase", "184-G")]
        public void WebSocketValidationAllowsJsonDtoAndEnumShapesButRejectsUnknownScalars()
        {
            var objectShape = TerunTypeShape.Object(
                "Demo.Payload",
                Array.Empty<TerunTypeField>());
            var enumShape = TerunTypeShape.Enum(
                "Demo.State",
                new[]
                {
                    new TerunEnumValue("UNSPECIFIED", 0),
                    new TerunEnumValue("READY", 1),
                });
            var members = new[]
            {
                new TerunGenerationMember(
                    "Demo", "JsonInputs", "_incomingPayload", "field", "Demo.Payload",
                    false, false, "", "/phase184/json/payload", 10f, "",
                    1, 0.1f, "UnitTest", 0, "",
                    mode: (int)TerunFlow.Subscribe,
                    encoding: TerunGenerationDescriptorConstants.JsonEncoding,
                    typeShape: objectShape),
                new TerunGenerationMember(
                    "Demo", "JsonInputs", "_incomingState", "field", "Demo.State",
                    true, false, "", "/phase184/json/state", 10f, "",
                    1, 0.1f, "UnitTest", 1, "",
                    mode: (int)TerunFlow.Subscribe,
                    encoding: TerunGenerationDescriptorConstants.JsonEncoding,
                    typeShape: enumShape),
                new TerunGenerationMember(
                    "Demo", "JsonInputs", "_incomingUnknown", "field", "Demo.CustomScalar",
                    true, false, "", "/phase184/json/unknown", 10f, "",
                    1, 0.1f, "UnitTest", 2, "",
                    mode: (int)TerunFlow.Subscribe,
                    encoding: TerunGenerationDescriptorConstants.JsonEncoding,
                    typeShape: TerunTypeShape.Canonical(
                        "demo.custom.scalar")),
            };

            var diagnostics = TerunGenerationModelValidator.Validate(
                TerunGenerationModel.FromMembers(members));

            Assert.DoesNotContain(
                diagnostics,
                diagnostic => diagnostic.Id == "TERUN006"
                              && diagnostic.MemberName == "_incomingPayload");
            Assert.DoesNotContain(
                diagnostics,
                diagnostic => diagnostic.Id == "TERUN006"
                              && diagnostic.MemberName == "_incomingState");
            Assert.Contains(
                diagnostics,
                diagnostic => diagnostic.Id == "TERUN006"
                              && diagnostic.MemberName == "_incomingUnknown");
        }

        [Fact]
        public void RoslynGeneratorEmitsRecursiveDtoAndCollectionProtobufInputs()
        {
            var result = RunGenerator(@"
using System.Collections.Generic;
using Terun;
using Unity.FoxgloveSDK.Components;
using UnityEngine;

namespace Demo
{
    public sealed class Pose
    {
        public Vector3 Position { get; set; }
    }

    public sealed class Telemetry
    {
        public Pose Pose { get; set; }
        public List<float> Samples { get; set; }
    }

    public partial class CommandInput
    {
        [Terun(""/phase175/telemetry_in"", Mode = TerunFlow.Subscribe, Encoding = TerunEncoding.Protobuf)]
        private Telemetry _incomingTelemetry;

        [Terun(""/phase175/samples_in"", Mode = TerunFlow.Subscribe, Encoding = TerunEncoding.Protobuf)]
        private float[] _incomingSamples;
    }
}");
            var generated = result.GeneratedTrees
                .Select(tree => tree.GetText().ToString())
                .Single(text => text.Contains("partial class CommandInput", StringComparison.Ordinal));

            Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
            Assert.Contains("__TryReadTerunProtobufObject", generated, StringComparison.Ordinal);
            Assert.Contains("TryReadRepeatedFloat", generated, StringComparison.Ordinal);
            Assert.Contains("__TryReadTerunProtobufCollection", generated, StringComparison.Ordinal);
            Assert.Contains("out global::Demo.Telemetry __value", generated, StringComparison.Ordinal);
        }

        [Fact]
        [Trait("Phase", "187-R2-E02-001")]
        public void RoslynGeneratorDiscoversTerunAttributeAliases()
        {
            var result = RunGenerator(@"
using Run = Terun.TerunAttribute;
using Service = Terun.TerunServiceAttribute;

namespace Phase187E02
{
    public partial class AliasHost
    {
        [Run(""/phase187/e02/alias"")]
        private int _value;

        [Service(""/phase187/e02/service-alias"", Type = ""Phase187E02.Service"", RequestSchemaName = ""Phase187E02.Request"", ResponseSchemaName = ""Phase187E02.Response"")]
        private int Invoke(int request) => request;
    }
}");

            var generated = result.Results
                .SelectMany(run => run.GeneratedSources)
                .Select(source => source.SourceText.ToString())
                .ToArray();
            Assert.Contains(generated, source => source.Contains("/phase187/e02/alias", StringComparison.Ordinal));
            Assert.Contains(generated, source => source.Contains("/phase187/e02/service-alias", StringComparison.Ordinal));
            Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Id == "CS8785");
        }

        [Fact]
        [Trait("Phase", "187-R4-C5")]
        public void RoslynGeneratorIgnoresLookalikeTerunAttributes()
        {
            var result = RunGenerator(@"
using System;

namespace MyCorp
{
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
    public sealed class TerunAttribute : Attribute
    {
        public TerunAttribute(string topic) { }
    }
}

namespace Phase187R4C5
{
    public partial class Host
    {
        [MyCorp.Terun(""/c5/lookalike"")]
        private int _value;
    }
}");

            Assert.DoesNotContain(
                result.Diagnostics,
                diagnostic => diagnostic.Id.StartsWith(
                    "TERUN",
                    StringComparison.Ordinal));
            Assert.DoesNotContain(
                result.Results
                    .SelectMany(run => run.GeneratedSources)
                    .Select(source => source.SourceText.ToString()),
                source => source.Contains("/c5/lookalike", StringComparison.Ordinal));
        }

        [Fact]
        [Trait("Phase", "187-R4-C5")]
        public void RoslynGeneratorDoesNotDiagnoseOrdinaryMultiDeclaratorAttributes()
        {
            var result = RunGenerator(@"
using System;

namespace UnityEngine
{
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class SerializeField : Attribute { }
}

namespace Phase187R4C5
{
    public partial class Host
    {
        [UnityEngine.SerializeField]
        private int _first, _second;
    }
}");

            Assert.DoesNotContain(
                result.Diagnostics,
                diagnostic => diagnostic.Id == "TERUN004");
            Assert.DoesNotContain(
                result.Results
                    .SelectMany(run => run.GeneratedSources)
                    .Select(source => source.SourceText.ToString()),
                source => source.Contains("_first", StringComparison.Ordinal)
                          || source.Contains("_second", StringComparison.Ordinal));
        }

        [Fact]
        [Trait("Phase", "187-R2-E02-002")]
        public void RoslynGeneratorRejectsCollidingTerunHostHintsBeforeAddSource()
        {
            var result = RunGenerator(@"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace A.B
{
    public partial class C
    {
        [Terun(""/phase187/e02/collision-one"")]
        private int _value;
    }
}

namespace A
{
    public partial class B_C
    {
        [Terun(""/phase187/e02/collision-two"")]
        private int _value;
    }
}");

            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == "TERUN623");
            Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Id == "CS8785");
        }

    }
}
