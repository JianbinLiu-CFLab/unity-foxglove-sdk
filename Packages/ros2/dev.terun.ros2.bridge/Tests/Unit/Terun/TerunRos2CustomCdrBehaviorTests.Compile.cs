// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity2Foxglove.Ros2Bridge;
using Unity2Foxglove.Ros2Bridge.Editor;
using Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Terun
{
    public sealed partial class TerunRos2CustomCdrBehaviorTests
    {
        [Fact]
        public void GeneratedBuilderReadsPresenceBearingPropertyExactlyOnce()
        {
            var actual = Contract.Value.Build(
                new FixtureValues { OptionalText = "single-read" },
                "phase184-single-read",
                184UL,
                184UL);

            Assert.True(actual.Success, actual.Reason);
            Assert.Equal(1, actual.OptionalTextReadCount);
        }

        [Fact]
        public void GeneratedBuilderNormalizesNullStringSequenceElementsToEmptyStrings()
        {
            const string origin = "phase184-string-sequence";
            const ulong sequence = 7UL;
            const ulong nowNs = 2_000_000_003UL;
            var values = new FixtureValues
            {
                Labels = new List<string> { null, string.Empty, "\u00df", "\u4e2d" },
            };

            var actual = Contract.Value.Build(values, origin, sequence, nowNs);
            var expected = BuildOracle(values, origin, sequence, nowNs);

            Assert.True(actual.Success, actual.Reason);
            Assert.Equal(expected.Bytes, actual.Payload);
            Assert.Equal((byte)1, actual.Payload[expected.PresenceOffsets["labels"]]);
        }

        [Fact]
        public void GeneratedBuilderRejectsSequenceAboveTheDeclaredItemBudget()
        {
            var values = new FixtureValues
            {
                Bytes = new byte[
                    TerunBridgeCustomDtoBudgetPolicy.MaximumSequenceItems + 1],
            };

            var actual = Contract.Value.Build(
                values,
                "phase187-sequence-budget",
                sequence: 1UL,
                nowNs: 0UL);

            Assert.False(actual.Success);
            Assert.Null(actual.Payload);
            Assert.Contains(
                "item budget",
                actual.Reason,
                StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void GeneratedBuilderAcceptsTheItemLimitAndRetainsTheFourMiBByteBudget()
        {
            const string origin = "phase184-four-mib-boundary";
            const ulong sequence = 1UL;
            const ulong nowNs = 0UL;
            var boundaryValues = new FixtureValues
            {
                Bytes = new byte[
                    TerunBridgeCustomDtoBudgetPolicy.MaximumSequenceItems],
            };
            var accepted = Contract.Value.Build(boundaryValues, origin, sequence, nowNs);
            Assert.True(accepted.Success, accepted.Reason);
            Assert.InRange(accepted.Payload.Length, 1, MaximumPayloadBytes);

            boundaryValues.Bytes = Array.Empty<byte>();
            boundaryValues.Message = new string('x', MaximumPayloadBytes);
            var rejected = Contract.Value.Build(boundaryValues, origin, sequence, nowNs);
            Assert.False(rejected.Success);
            Assert.Null(rejected.Payload);
            Assert.Contains(
                "byte budget",
                rejected.Reason,
                StringComparison.OrdinalIgnoreCase);
        }

        private static GeneratedContract CompileGeneratedContract()
        {
            return CompileGeneratedContract(
                CreateCustomMember(TerunFlow.PublishAndSubscribe));
        }

        private static GeneratedContract CompileGeneratedContract(
            TerunGenerationMember member)
        {
            var emitted = TerunBridgeSourceEmitter.EmitBridgeContribution(
                new TerunGenerationType(
                "Phase181",
                "GeneratedCdrProbe",
                    new[] { member }));

            var source = new StringBuilder();
            source.AppendLine("using System;");
            source.AppendLine("using System.Collections.Generic;");
            source.AppendLine("namespace Phase181");
            source.AppendLine("{");
            source.AppendLine("    public enum StateKind { Faulted = -1, Unknown = 0, Ready = 1 }");
            source.AppendLine("    public sealed class NestedState");
            source.AppendLine("    {");
            source.AppendLine("        public bool Enabled;");
            source.AppendLine("        public string Label;");
            source.AppendLine("    }");
            source.AppendLine("    public sealed class State");
            source.AppendLine("    {");
            source.AppendLine("        public byte[] Bytes;");
            source.AppendLine("        public int Count;");
            source.AppendLine("        public StateKind Kind;");
            source.AppendLine("        public StateKind[] Kinds;");
            source.AppendLine("        public List<string> Labels;");
            source.AppendLine("        public string Message;");
            source.AppendLine("        public NestedState Nested;");
            source.AppendLine("        public int? OptionalCount;");
            source.AppendLine("        private string _optionalText;");
            source.AppendLine("        public int OptionalTextReadCount;");
            source.AppendLine("        public string OptionalText");
            source.AppendLine("        {");
            source.AppendLine("            get { OptionalTextReadCount++; return _optionalText; }");
            source.AppendLine("            set { _optionalText = value; }");
            source.AppendLine("        }");
            source.AppendLine("        public List<long> Values;");
            source.AppendLine("    }");
            source.AppendLine("    public sealed partial class GeneratedCdrProbe : global::Unity.FoxgloveSDK.Components.ITerunRemoteOwnershipSource");
            source.AppendLine("    {");
            source.AppendLine("        private readonly string __terunOrigin;");
            source.AppendLine("        private readonly State __terunCapture_0_0;");
            source.AppendLine("        private readonly ulong __terunCaptureSequence_0;");
            source.AppendLine("        public State State;");
            source.AppendLine("        public bool RemoteOwned;");
            source.AppendLine("        public string RemoteTransportId;");
            source.AppendLine("        public ulong RemoteGeneration;");
            source.AppendLine("        public GeneratedCdrProbe(string origin, State source, ulong sequence)");
            source.AppendLine("        {");
            source.AppendLine("            __terunOrigin = origin;");
            source.AppendLine("            __terunCapture_0_0 = source;");
            source.AppendLine("            __terunCaptureSequence_0 = sequence;");
            source.AppendLine("            State = source;");
            source.AppendLine("        }");
            source.AppendLine("        void global::Unity.FoxgloveSDK.Components.ITerunRemoteOwnershipSource.TerunOrigin_MarkRemoteApplied(int topicIndex, string transportId, ulong generation)");
            source.AppendLine("        {");
            source.AppendLine("            RemoteOwned = true;");
            source.AppendLine("            RemoteTransportId = transportId ?? string.Empty;");
            source.AppendLine("            RemoteGeneration = generation;");
            source.AppendLine("        }");
            source.AppendLine("        void global::Unity.FoxgloveSDK.Components.ITerunRemoteOwnershipSource.TerunOrigin_ClearRemoteApplied(int topicIndex, string transportId, ulong generation)");
            source.AppendLine("        {");
            source.AppendLine("            if (!RemoteOwned || !string.Equals(RemoteTransportId, transportId ?? string.Empty, StringComparison.Ordinal) || RemoteGeneration != generation) return;");
            source.AppendLine("            RemoteOwned = false;");
            source.AppendLine("            RemoteTransportId = null;");
            source.AppendLine("            RemoteGeneration = 0;");
            source.AppendLine("        }");
            source.AppendLine("        bool global::Unity.FoxgloveSDK.Components.ITerunRemoteOwnershipSource.TerunOrigin_TryGetRemoteApplied(int topicIndex, out string transportId, out ulong generation)");
            source.AppendLine("        {");
            source.AppendLine("            transportId = RemoteTransportId ?? string.Empty;");
            source.AppendLine("            generation = RemoteGeneration;");
            source.AppendLine("            return RemoteOwned;");
            source.AppendLine("        }");
            source.AppendLine("    }");
            source.AppendLine("}");
            source.Append(emitted);

            var compilation = CSharpCompilation.Create(
                "Phase184CustomCdrBehavior_" + Guid.NewGuid().ToString("N"),
                new[]
                {
                    CSharpSyntaxTree.ParseText(
                        source.ToString(),
                        new CSharpParseOptions(LanguageVersion.CSharp9)),
                },
                DynamicCompilationReferences(),
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    optimizationLevel: OptimizationLevel.Release));
            using var image = new MemoryStream();
            var emit = compilation.Emit(image);
            if (!emit.Success)
            {
                throw new InvalidOperationException(
                    "Generated custom CDR fixture failed to compile: "
                    + string.Join("; ", emit.Diagnostics.Select(diagnostic => diagnostic.ToString()))
                    + Environment.NewLine
                    + source);
            }

            image.Position = 0;
            return new GeneratedContract(AssemblyLoadContext.Default.LoadFromStream(image));
        }

        private static MetadataReference[] DynamicCompilationReferences()
        {
            var trustedAssemblies = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string
                                    ?? string.Empty;
            return trustedAssemblies
                .Split(Path.PathSeparator)
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Append(typeof(Ros2CdrWriter).Assembly.Location)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(path => MetadataReference.CreateFromFile(path))
                .ToArray();
        }

        private static TerunGenerationMember CreateCustomMember(
            TerunFlow flow = TerunFlow.Publish)
        {
            var nested = TerunTypeShape.Object(
                "Phase181.NestedState",
                new[]
                {
                    new TerunTypeField(
                        "label",
                        "Label",
                        TerunTypeShape.Canonical(
                            "string",
                            nullable: true)),
                    new TerunTypeField(
                        "enabled",
                        "Enabled",
                        TerunTypeShape.Canonical("bool")),
                },
                canConstruct: true);
            var state = TerunTypeShape.Object(
                "Phase181.State",
                new[]
                {
                    new TerunTypeField(
                        "values",
                        "Values",
                        TerunTypeShape.Collection(
                            TerunCollectionKind.List,
                            TerunTypeShape.Canonical("int64"))),
                    new TerunTypeField(
                        "optionalText",
                        "OptionalText",
                        TerunTypeShape.Canonical(
                            "string",
                            nullable: true)),
                    new TerunTypeField(
                        "nested",
                        "Nested",
                        nested.WithNullable()),
                    new TerunTypeField(
                        "count",
                        "Count",
                        TerunTypeShape.Canonical("int32")),
                    new TerunTypeField(
                        "labels",
                        "Labels",
                        TerunTypeShape.Collection(
                            TerunCollectionKind.List,
                            TerunTypeShape.Canonical("string"))),
                    new TerunTypeField(
                        "kind",
                        "Kind",
                        TerunTypeShape.Enum(
                            "Phase181.StateKind",
                            new[]
                            {
                                new TerunEnumValue("Unknown", 0),
                            })),
                    new TerunTypeField(
                        "kinds",
                        "Kinds",
                        TerunTypeShape.Collection(
                            TerunCollectionKind.Array,
                            TerunTypeShape.Enum(
                                "Phase181.StateKind",
                                new[]
                                {
                                    new TerunEnumValue("Faulted", -1),
                                    new TerunEnumValue("Unknown", 0),
                                    new TerunEnumValue("Ready", 1),
                                }))),
                    new TerunTypeField(
                        "bytes",
                        "Bytes",
                        TerunTypeShape.Collection(
                            TerunCollectionKind.Binary,
                            TerunTypeShape.Canonical("uint8"))),
                    new TerunTypeField(
                        "message",
                        "Message",
                        TerunTypeShape.Canonical(
                            "string",
                            nullable: true)),
                    new TerunTypeField(
                        "optionalCount",
                        "OptionalCount",
                        TerunTypeShape.Canonical(
                            "int32",
                            nullable: true),
                        isNullable: true),
                },
                canConstruct: true);
            return CreateCustomMember(flow, state);
        }

        private static TerunGenerationMember CreateArtifactCustomMember(
            TerunFlow flow)
        {
            var nested = TerunTypeShape.Object(
                "Phase181.NestedState",
                new[]
                {
                    new TerunTypeField(
                        "label",
                        "Label",
                        TerunTypeShape.Canonical(
                            "string",
                            nullable: true)),
                    new TerunTypeField(
                        "enabled",
                        "Enabled",
                        TerunTypeShape.Canonical("bool")),
                },
                canConstruct: true);
            var state = TerunTypeShape.Object(
                "Phase181.State",
                new[]
                {
                    new TerunTypeField(
                        "values",
                        "Values",
                        TerunTypeShape.Collection(
                            TerunCollectionKind.List,
                            TerunTypeShape.Canonical("int64"))),
                    new TerunTypeField(
                        "optionalText",
                        "OptionalText",
                        TerunTypeShape.Canonical(
                            "string",
                            nullable: true)),
                    new TerunTypeField(
                        "nested",
                        "Nested",
                        nested.WithNullable()),
                    new TerunTypeField(
                        "count",
                        "Count",
                        TerunTypeShape.Canonical("int32")),
                    new TerunTypeField(
                        "kind",
                        "Kind",
                        TerunTypeShape.Enum(
                            "Phase181.StateKind",
                            new[]
                            {
                                new TerunEnumValue("Unknown", 0),
                            },
                            underlyingCanonicalType: "uint16")),
                    new TerunTypeField(
                        "bytes",
                        "Bytes",
                        TerunTypeShape.Collection(
                            TerunCollectionKind.Binary,
                            TerunTypeShape.Canonical("uint8"))),
                    new TerunTypeField(
                        "message",
                        "Message",
                        TerunTypeShape.Canonical(
                            "string",
                            nullable: true)),
                    new TerunTypeField(
                        "optionalCount",
                        "OptionalCount",
                        TerunTypeShape.Canonical(
                            "int32",
                            nullable: true),
                        isNullable: true),
                },
                canConstruct: true);
            return CreateCustomMember(flow, state);
        }


    }
}
