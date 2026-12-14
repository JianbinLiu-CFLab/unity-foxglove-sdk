// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Unity.FoxgloveSDK.Schemas.MsgPack;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.FoxRun
{
    public sealed class FoxRunGenerationBoundaryTests
    {
        [Theory]
        [InlineData("Subscribe")]
        [InlineData("PublishAndSubscribe")]
        public void InitOnlyInboundPropertyReportsWritableTargetDiagnostic(string mode)
        {
            AssertHostDiagnostic(
                "[FoxRun(\"/value\", Mode = FoxRunFlow." + mode + ")] public int Value { get; init; }",
                "FOXRUN203");
        }

        [Theory]
        [InlineData("null!")]
        [InlineData("(FoxRunStream<int>)null")]
        public void ConstantNullStreamInitializerReportsDiagnostic(string expression)
        {
            AssertHostDiagnostic(
                "[FoxRun(\"/values\", Mode = FoxRunFlow.Subscribe)] public FoxRunStream<int> Values = " + expression + ";",
                "FOXRUN216");
        }

        [Theory]
        [InlineData("nint")]
        [InlineData("nuint")]
        public void NativeSizedIntegerCannotBeEmittedAsAnEmptyMap(string fieldType)
        {
            var runtimeType = fieldType == "nint" ? typeof(IntPtr) : typeof(UIntPtr);
            var reflectionError = Assert.Throws<InvalidOperationException>(() => FoxRunReflectionTypeShapeBuilder.Build(runtimeType));
            Assert.Contains("FOXRUN616", reflectionError.Message, StringComparison.Ordinal);
            AssertHostDiagnostic(
                "[FoxRun(\"/values\", Encoding = FoxRunEncoding.MessagePack)] public Payload Value; "
                + "public struct Payload { public " + fieldType + " Count; }",
                "FOXRUN616");
        }

        [Fact]
        public void GeneratedPrivateApplyHelperRejectsOnlyConflictingSignatures()
        {
            const string endpoint = "[FoxRun(\"/value\", Mode = FoxRunFlow.Subscribe)] public int Value; ";
            AssertHostDiagnostic(endpoint + "private void __FoxRunApplyInput_0(double time, float hz) { }", "FOXRUN610");
            var result = RunBoundaryGenerator(endpoint + "private void __FoxRunApplyInput_0(float time, double hz) { }", verifyEmit: true);
            Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
            Assert.Contains(result.GeneratedTrees, tree => tree.FilePath.EndsWith("FoxRun.g.cs", StringComparison.Ordinal));
        }

        [Fact]
        public void NonPartialHostDiagnosticPointsToItsSourceMember()
        {
            AssertHostDiagnostic("[FoxRun(\"/value\")] public int Value;", "FOXRUN001", modifiers: "");
        }

        [Fact]
        public void ReadableInitOnlyPublishPropertyStillGenerates()
        {
            var result = RunBoundaryGenerator("[FoxRun(\"/value\")] public int Value { get; init; }");
            Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
            Assert.Contains(result.GeneratedTrees, tree => tree.FilePath.EndsWith("FoxRun.g.cs", StringComparison.Ordinal));
        }

        [Fact]
        public void ReflectionConversionPreservesWirePolicyAndFieldNumber()
        {
            foreach (var encoding in new[] { (FoxRunEncoding)0, FoxRunEncoding.JSON, FoxRunEncoding.Protobuf })
            {
                var data = new FoxrunCodeGenerator.MemberData("Count", typeof(int), "field", "Demo",
                    "WireState", "/count", -1f, "", encoding: (int)encoding,
                    protobufFieldNumber: encoding == FoxRunEncoding.Protobuf ? 17 : 0);
                var manifest = data.ToManifestMember();
                var lowered = FoxRunReflectionGenerationModelLowerer.Lower(new[] { data.ToReflectionMember() });
                var descriptor = Assert.Single(Assert.Single(lowered.Types).Members);
                Assert.Equal(-1f, descriptor.DeclaredHz);
                Assert.Equal(10f, descriptor.Hz);
                Assert.Equal((int)encoding, manifest.Encoding);
                Assert.Equal(encoding == 0 ? "inherit" : encoding == FoxRunEncoding.JSON ? "json" : "protobuf",
                    descriptor.Encoding);
                if (encoding == FoxRunEncoding.Protobuf)
                {
                    Assert.Equal(17, manifest.ProtobufMetadata.FieldNumber);
                    Assert.Equal(17, descriptor.ProtobufMetadata.FieldNumber);
                }
            }
        }

        [Fact]
        public void CollectionMemberRequiresTypeIdentity()
        {
            foreach (var name in new[] { "int[]", "System.Collections.Generic.IList<int>" })
            {
                var error = Assert.Throws<ArgumentException>(() =>
                    new FoxrunCodeGenerator.MemberData("Values", name, "/values", 1f, ""));
                Assert.Equal("rawType", error.ParamName);
                Assert.Contains("Type-based constructor", error.Message, StringComparison.Ordinal);
            }
            var member = new FoxrunCodeGenerator.MemberData("Values", typeof(IList<int>), "field",
                "Demo", "Collection", "/values", 1f, "");
            Assert.True(member.IsArray);
            Assert.Equal("System.Int32", member.ElementTypeName);
        }

        [Fact]
        public void SchemaWriterRejectsNonFiniteRates()
        {
            foreach (var rate in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                var contract = new FoxRunManifestContract("Demo.InputPort", "/bad", "Demo.InputPort",
                    "json", "contract", "binding", "policy",
                    new[] { new FoxRunManifestField("value", "value", "field", "System.Single", true, false) },
                    new FoxRunManifestPolicy("", rate, 0f));
                var type = new FoxRunManifestType("Demo.InputPort", new[] { contract });
                var invalid = new FoxRunCanonicalManifest(1, "package", new FoxRunManifestGenerator("generator", 1),
                    new FoxRunManifestSections(new FoxRunManifestFoxRunSection("foxhash", new[] { type })), "globalhash");
                var error = Assert.Throws<ArgumentOutOfRangeException>(() => FoxRunSchemaInfoWriter.GenerateSource(invalid));
                Assert.Contains("FoxRun policy float values must be finite.", error.Message, StringComparison.Ordinal);
            }
        }

        [FoxRunMessage("/aggregate")]
        private sealed class GenerationAggregateProbe
        {
            [FoxRunField("value")]
            public int Value = 1;
        }

        [Fact]
        public void ReflectionScannerIdentifiesAggregateFields()
        {
            var scan = typeof(FoxrunCodeGenerator).GetMethod("ScanType", BindingFlags.Static | BindingFlags.NonPublic);
            var scanned = Assert.IsType<List<FoxrunCodeGenerator.MemberData>>(
                scan.Invoke(null, new object[] { typeof(GenerationAggregateProbe) }));
            Assert.True(Assert.Single(scanned).IsAggregateMember);
        }

        [Fact]
        public void SignedZeroToleranceProducesIdenticalManifestAndHash()
        {
            var literal = TypeExprEmitter.FloatLiteral(0.12345679f);
            Assert.Equal("0.123456791f", literal);
            var constants = CompileBoundaryHost("public const float Limit = " + literal + ";");
            Assert.Equal(0.12345679f, constants.GetType().GetField("Limit").GetValue(null));
            var precise = FoxRunManifestJsonWriter.WriteCanonical(BuildBoundaryManifest(0.12345679f));
            Assert.Contains("\"tolerance\":0.123456791", precise, StringComparison.Ordinal);
            var positive = BuildBoundaryManifest(0f);
            var negative = BuildBoundaryManifest(BitConverter.Int32BitsToSingle(int.MinValue));
            Assert.Equal(positive.GlobalManifestHash, negative.GlobalManifestHash);
            Assert.Equal(FoxRunManifestJsonWriter.WriteCanonical(positive), FoxRunManifestJsonWriter.WriteCanonical(negative));
        }

        [Theory]
        [InlineData("inherit", 0)]
        [InlineData("json", 2)]
        [InlineData("protobuf", 1)]
        [InlineData("msgpack", 3)]
        public void KnownGenerationEncodingsRetainTheirManifestValue(string encoding, int expected)
            => Assert.Equal(expected, FoxRunManifestMember.FromGenerationMember(BoundaryMember(0f, encoding)).Encoding);

        [Fact]
        public void UnknownExplicitEncodingFailsAtManifestConversion()
            => Assert.Throws<InvalidOperationException>(
                () => FoxRunManifestMember.FromGenerationMember(BoundaryMember(0f, "custom")));

        [Theory]
        [InlineData("System.NullableReading", false)]
        [InlineData("System.Nullable<int>", true)]
        [InlineData("System.Nullable`1[System.Int32]", true)]
        [InlineData("int?", true)]
        public void ManifestFieldRecognizesOnlyActualNullableTypes(string typeName, bool expected)
        {
            var member = new FoxRunManifestMember("Demo", "Host", "Value", "field", typeName, true,
                false, "", "/value", 10, "", 1, 0, encoding: 2);
            var manifest = FoxRunManifestBuilder.Build(new[] { member });
            var contract = Assert.Single(Assert.Single(manifest.Sections.FoxRun.Types).Contracts);
            Assert.Equal(expected, Assert.Single(contract.Fields).Nullable);
        }

        private static FoxRunGenerationMember BoundaryMember(float tolerance, string encoding)
            => new FoxRunGenerationMember("Demo", "Host", "Value", "field", "int", true, false,
                "", "/value", 10f, "", 2, tolerance, "reflection", 0, "", encoding: encoding);

        private static FoxRunCanonicalManifest BuildBoundaryManifest(float tolerance)
            => FoxRunManifestBuilder.Build(new[] { FoxRunManifestMember.FromGenerationMember(BoundaryMember(tolerance, "json")) });

        private static void AssertHostDiagnostic(string declaration, string id, string modifiers = "partial")
        {
            var result = RunBoundaryGenerator(declaration, modifiers);
            var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == id);
            Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
            Assert.True(diagnostic.Location.IsInSource);
            Assert.Equal("ContractHost.cs", diagnostic.Location.SourceTree.FilePath);
            Assert.DoesNotContain(result.GeneratedTrees, tree => tree.FilePath.EndsWith("FoxRun.g.cs", StringComparison.Ordinal));
        }

        [Fact]
        public void GeneratedMessagePackReceiverPreservesSignedAndUnsigned64BitValues()
        {
            const string attr = "[FoxRun(\"/width\", Mode = FoxRunFlow.Subscribe, Encoding = FoxRunEncoding.MessagePack)] ";
            var compilation = BoundaryCompilation(attr + "public long Signed; " + attr + "public ulong Unsigned;", "partial");
            GeneratorDriver driver = CSharpGeneratorDriver.Create(new FoxgloveLogSourceGenerator());
            driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
            Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
            using var image = new MemoryStream();
            var emit = output.Emit(image);
            Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
            var host = Assembly.Load(image.ToArray()).GetType("ContractHost", throwOnError: true);
            var instance = Activator.CreateInstance(host);
            var transaction = Assert.IsAssignableFrom<IFoxgloveTransactionalInputSource>(instance);
            using var writer = new FoxgloveMsgPackWriter();
            writer.WriteMapHeader(2);
            writer.WriteString("Signed");
            writer.WriteInt64(long.MinValue);
            writer.WriteString("Unsigned");
            writer.WriteUInt64(ulong.MaxValue);
            var payload = writer.ToArray();
            Assert.True(transaction.FoxgloveInput_TryStageTransaction(0, payload,
                FoxgloveMsgPackReadLimits.ForPayloadBytes(payload.Length), out var error), error);
            Assert.Equal(1, ((IFoxgloveInputSource)instance).FoxgloveInput_Flush(1d, 60));
            Assert.Equal(long.MinValue, host.GetField("Signed").GetValue(instance));
            Assert.Equal(ulong.MaxValue, host.GetField("Unsigned").GetValue(instance));
        }

        private static GeneratorDriverRunResult RunBoundaryGenerator(string declaration, string modifiers = "partial", bool verifyEmit = false)
        {
            var compilation = BoundaryCompilation(declaration, modifiers);
            GeneratorDriver driver = CSharpGeneratorDriver.Create(new FoxgloveLogSourceGenerator());
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var generated, out _);
            if (verifyEmit)
            {
                using var image = new MemoryStream();
                var emit = generated.Emit(image);
                Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
            }
            return driver.GetRunResult();
        }

        [Fact]
        public void GeneratedInputOnlyDispatchesWebSocketMembers()
        {
            const string external = @"[FoxRun(""/external"", Mode = FoxRunFlow.Subscribe,
                SubscribeTransportId = ""unity2foxglove.r2fu"")] public int External;";
            Assert.False(CompileBoundaryHost(external) is IFoxgloveInputSource);
            var host = CompileBoundaryHost(external + @"[FoxRun(""/web"", Mode = FoxRunFlow.Subscribe)] public int Web;");
            var input = Assert.IsAssignableFrom<IFoxgloveInputSource>(host);
            Assert.Equal(1, input.FoxgloveInput_TopicCount);
            var topic = input.FoxgloveInput_GetTopic(0);
            Assert.Equal("/web", topic.Topic);
            Assert.Equal("inherit", topic.Encoding);
            Assert.False(topic.HasExplicitEncoding);
            var bytes = System.Text.Encoding.UTF8.GetBytes("{\"Web\":17}");
            Assert.False(input.FoxgloveInput_TryStage(0, bytes, "unknown", out var error));
            Assert.Equal("Unsupported FoxRun inbound wire encoding.", error);
            Assert.Equal(0, input.FoxgloveInput_Flush(1d, 60));
            Assert.True(input.FoxgloveInput_TryStage(0, bytes, "json", out error), error);
            Assert.Equal(0, host.GetType().GetField("Web").GetValue(host));
            Assert.Equal(1, input.FoxgloveInput_Flush(2d, 60));
            Assert.Equal(17, host.GetType().GetField("Web").GetValue(host));
            Assert.Equal(0, host.GetType().GetField("External").GetValue(host));
        }

        private static object CompileBoundaryHost(string declaration)
        {
            var compilation = BoundaryCompilation(declaration, "partial");
            GeneratorDriver driver = CSharpGeneratorDriver.Create(new FoxgloveLogSourceGenerator());
            driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
            Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
            using var image = new MemoryStream();
            var emit = output.Emit(image);
            Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
            return Activator.CreateInstance(Assembly.Load(image.ToArray()).GetType("ContractHost", throwOnError: true));
        }

        private static CSharpCompilation BoundaryCompilation(string declaration, string modifiers)
        {
            var tree = CSharpSyntaxTree.ParseText(
                "using Unity.FoxgloveSDK.Components; public " + modifiers + " class ContractHost { " + declaration + " } "
                + "namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }",
                path: "ContractHost.cs");
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator)
                .Append(typeof(FoxRunAttribute).Assembly.Location)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(path => MetadataReference.CreateFromFile(path));
            var compilation = CSharpCompilation.Create("ContractProbe", new[] { tree }, references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            Assert.DoesNotContain(compilation.GetDiagnostics(), diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
            return compilation;
        }
    }
}
