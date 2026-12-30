// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Schemas.MsgPack;
using Unity.FoxgloveSDK.SourceGenerators;
using UnityEngine;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.Terun
{
    public sealed partial class TerunMessagePackInboundTests
    {
        [Theory]
        [InlineData("char")]
        [InlineData("decimal")]
        [InlineData("object")]
        [InlineData("System.DateTime")]
        [InlineData("System.DateTimeOffset")]
        [InlineData("System.Guid")]
        [InlineData("System.TimeSpan")]
        [Trait("Phase", "185-F")]
        public void ExplicitUnsupportedScalarShapesFailClosedForBothDirections(
            string typeName)
        {
            foreach (var flow in new[] { "Publish", "Subscribe" })
            {
                var driver = RunGenerator(
                    PrimitiveReceiverSource(
                        typeName,
                        "ExplicitScalar" + flow,
                        ", Encoding = TerunEncoding.MessagePack",
                        flow),
                    out var output,
                    out var generatorDiagnostics);
                var allDiagnostics = generatorDiagnostics
                    .Concat(driver.GetRunResult().Diagnostics)
                    .Concat(output.GetDiagnostics())
                    .ToArray();
                var generated = GeneratedText(driver);

                Assert.Contains(
                    allDiagnostics,
                    diagnostic => diagnostic.Id == "TERUN616");
                Assert.DoesNotContain(
                    allDiagnostics,
                    diagnostic => diagnostic.Id == "CS8785");
                Assert.DoesNotContain(
                    "__TryReadTerunMessagePackValue_",
                    generated,
                    StringComparison.Ordinal);
                Assert.DoesNotContain(
                    "__BuildTerunMessagePack_",
                    generated,
                    StringComparison.Ordinal);
                Assert.DoesNotContain(
                    "IFoxgloveTransactionalInputSource",
                    generated,
                    StringComparison.Ordinal);
            }
        }

        [Fact]
        [Trait("Phase", "185-F")]
        public void ExplicitUnsupportedCollectionReportsTerun616WithoutFallback()
        {
            var driver = RunGenerator(@"
using System.Collections.Generic;
using Terun;
using Unity.FoxgloveSDK.Components;

namespace UnityEngine.Scripting
{
    [System.AttributeUsage(System.AttributeTargets.All)]
    public sealed class PreserveAttribute : System.Attribute { }
}

namespace Demo
{
    public partial class UnsupportedCollectionReceiver
    {
        [Terun(""/phase185f/unsupported-collection"",
            Mode = TerunFlow.Subscribe,
            Encoding = TerunEncoding.MessagePack)]
        public HashSet<int> Values;
    }
}",
                out var output,
                out var generatorDiagnostics);
            var allDiagnostics = generatorDiagnostics
                .Concat(driver.GetRunResult().Diagnostics)
                .Concat(output.GetDiagnostics())
                .ToArray();
            var generated = GeneratedText(driver);

            Assert.Contains(
                allDiagnostics,
                diagnostic => diagnostic.Id == "TERUN616");
            Assert.DoesNotContain(
                allDiagnostics,
                diagnostic => diagnostic.Id == "CS8785");
            Assert.DoesNotContain(
                "__TryReadTerunMessagePackValue_",
                generated,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "IFoxgloveTransactionalInputSource",
                generated,
                StringComparison.Ordinal);
        }

        [Fact]
        [Trait("Phase", "185-F")]
        public void DuplicateNestedJsonNamesEmitNoMessagePackCodec()
        {
            var driver = RunGenerator(@"
using Newtonsoft.Json;
using Terun;
using Unity.FoxgloveSDK.Components;

namespace UnityEngine.Scripting
{
    [System.AttributeUsage(System.AttributeTargets.All)]
    public sealed class PreserveAttribute : System.Attribute { }
}

namespace Demo
{
    public sealed class DuplicatePayload
    {
        [JsonProperty(""same"")] public int First;
        [JsonProperty(""same"")] public int Second;
    }

    public partial class DuplicatePayloadDuplex
    {
        [Terun(""/phase185f/duplicate-json"",
            Mode = TerunFlow.PublishAndSubscribe,
            Encoding = TerunEncoding.MessagePack)]
        public DuplicatePayload Value;
    }
}",
                out var output,
                out var generatorDiagnostics);
            var allDiagnostics = generatorDiagnostics
                .Concat(driver.GetRunResult().Diagnostics)
                .Concat(output.GetDiagnostics())
                .ToArray();
            var generated = GeneratedText(driver);

            Assert.Contains(
                allDiagnostics,
                diagnostic => diagnostic.Id == "TERUN616");
            Assert.DoesNotContain(
                allDiagnostics,
                diagnostic => diagnostic.Id == "CS8785");
            Assert.DoesNotContain(
                "__BuildTerunMessagePack_",
                generated,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "__TryReadTerunMessagePackValue_",
                generated,
                StringComparison.Ordinal);
        }

        [Fact]
        [Trait("Phase", "185-F")]
        public void NonGenericValueTupleEmitsNoMessagePackCodec()
        {
            var driver = RunGenerator(@"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace UnityEngine.Scripting
{
    [System.AttributeUsage(System.AttributeTargets.All)]
    public sealed class PreserveAttribute : System.Attribute { }
}

namespace Demo
{
    public partial class TupleDuplex
    {
        [Terun(""/phase185f/value-tuple"",
            Mode = TerunFlow.PublishAndSubscribe,
            Encoding = TerunEncoding.MessagePack)]
        public System.ValueTuple Value;
    }
}",
                out var output,
                out var generatorDiagnostics);
            var allDiagnostics = generatorDiagnostics
                .Concat(driver.GetRunResult().Diagnostics)
                .Concat(output.GetDiagnostics())
                .ToArray();
            var generated = GeneratedText(driver);

            Assert.Contains(
                allDiagnostics,
                diagnostic => diagnostic.Id == "TERUN616");
            Assert.DoesNotContain(
                allDiagnostics,
                diagnostic => diagnostic.Id == "CS8785");
            Assert.DoesNotContain(
                "__BuildTerunMessagePack_",
                generated,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "__TryReadTerunMessagePackValue_",
                generated,
                StringComparison.Ordinal);
        }

        [Fact]
        [Trait("Phase", "185-C")]
        public void GeneratedSourceDeclaresDistinctTransactionalSurface()
        {
            var member = new FoxgloveSourceEmitter.TopicMember(
                "Value",
                "System.Int32",
                "/phase185/source",
                10f,
                string.Empty,
                policy: 1,
                tolerance: 0f,
                mode: 2,
                canonicalType: "int32",
                encoding: TerunGenerationDescriptorConstants.MessagePackEncoding,
                typeShape: TerunTypeShape.Canonical("int32"),
                subscribeTransportId: FoxgloveWebSocketTransport.Id,
                namedArgumentPresence:
                    TerunNamedArgumentPresence.SubscribeTransportId
                    | TerunNamedArgumentPresence.Encoding);

            var generated = FoxgloveSourceEmitter.EmitClass(
                "Demo",
                "MessagePackSource",
                new[] { member });

            Assert.Contains(
                "IFoxgloveTransactionalInputSource",
                generated,
                StringComparison.Ordinal);
            Assert.Contains(
                "FoxgloveInput_TransactionCount",
                generated,
                StringComparison.Ordinal);
            Assert.Contains(
                "FoxgloveInput_TryStageTransaction",
                generated,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "FoxgloveInput_TryStage(transactionIndex",
                generated,
                StringComparison.Ordinal);
        }

        [Fact]
        [Trait("Phase", "185-C")]
        public void InheritedLegacyCanonicalShapeKeepsExistingInputWithoutTransaction()
        {
            var member = new FoxgloveSourceEmitter.TopicMember(
                "Position",
                "UnityEngine.Vector3",
                "/phase185/legacy-vector",
                10f,
                string.Empty,
                policy: 1,
                tolerance: 0f,
                mode: 2,
                canonicalType: "unity.vector3.float32",
                encoding:
                    TerunGenerationDescriptorConstants.InheritEncoding,
                typeShape:
                    TerunTypeShape.Canonical("unity.vector3.float32"),
                subscribeTransportId:
                    FoxgloveWebSocketTransport.Id);

            var generated = FoxgloveSourceEmitter.EmitClass(
                "Demo",
                "LegacyVectorReceiver",
                new[] { member });

            Assert.Contains(
                "IFoxgloveInputSource",
                generated,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "IFoxgloveTransactionalInputSource",
                generated,
                StringComparison.Ordinal);
            Assert.Contains(
                "FoxgloveInput_TryStage",
                generated,
                StringComparison.Ordinal);
        }

        [Fact]
        [Trait("Phase", "185-C")]
        public void MixedLegacyAndMessagePackTriggerInputsCompileWithDistinctIndexes()
        {
            var compilation = CSharpCompilation.Create(
                "Phase185MessagePackTrigger_" + Guid.NewGuid().ToString("N"),
                new[]
                {
                    CSharpSyntaxTree.ParseText(@"
using Terun;
using Unity.FoxgloveSDK.Components;
using static Terun.TerunFlow;

namespace UnityEngine.Scripting
{
    [System.AttributeUsage(System.AttributeTargets.All)]
    public sealed class PreserveAttribute : System.Attribute { }
}

namespace Demo
{
    public partial class TriggerReceiver
    {
        [Terun(""/phase185/a-messagepack"", Mode = Subscribe,
            Encoding = TerunEncoding.MessagePack,
            Policy = TerunPolicy.Trigger)]
        public int MessagePackValue;

        [Terun(""/phase185/b-json"", Mode = Subscribe,
            Encoding = TerunEncoding.JSON,
            Policy = TerunPolicy.Trigger)]
        public int JsonValue;
    }
}")
                },
                DynamicCompilationReferences(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            GeneratorDriver driver =
                CSharpGeneratorDriver.Create(new FoxgloveLogSourceGenerator());
            driver.RunGeneratorsAndUpdateCompilation(
                compilation,
                out var output,
                out _);
            using var image = new MemoryStream();
            var emit = output.Emit(image);

            Assert.True(
                emit.Success,
                "Generated mixed trigger consumer failed to compile: "
                + string.Join(
                    "; ",
                    emit.Diagnostics.Select(diagnostic => diagnostic.ToString())));
        }

    }
}
