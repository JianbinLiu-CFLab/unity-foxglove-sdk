// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Locks the encoding-neutral recursive Terun type-shape contract.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Phase", "185-A")]
    [Trait("Domain", "Terun")]
    public sealed partial class TerunTypeShapeTests
    {
        [Fact]
        public void SharedDescriptorAssemblyExposesOnlyTheEncodingNeutralShape()
        {
            var assembly = typeof(TerunGenerationModel).Assembly;

            Assert.NotNull(assembly.GetType("Unity.FoxgloveSDK.Editor.TerunTypeShape"));
            Assert.NotNull(assembly.GetType("Unity.FoxgloveSDK.Editor.TerunTypeField"));
            Assert.NotNull(assembly.GetType("Unity.FoxgloveSDK.Editor.TerunEnumValue"));
            Assert.Null(assembly.GetType("Unity.FoxgloveSDK.Editor.TerunProtobufTypeShape"));
            Assert.Null(typeof(TerunTypeField).GetProperty("ProtobufFieldNumber"));
            Assert.Null(typeof(TerunTypeField).GetProperty("PresenceOnly"));
            Assert.Null(typeof(TerunTypeField).GetProperty("PresenceUsesHasValue"));
            Assert.Null(typeof(TerunGenerationMember).GetProperty("ProtobufFieldNumber"));
            Assert.NotNull(typeof(TerunGenerationMember).GetField("ProtobufMetadata"));
            Assert.Null(typeof(TerunManifestField).GetProperty("ProtobufFieldNumber"));
            Assert.NotNull(typeof(TerunManifestField).GetProperty("ProtobufMetadata"));
        }

        [Fact]
        public void ReflectionBuilderIsARealCompiledEncodingNeutralSurface()
        {
            var builder = typeof(TerunGenerationModel).Assembly.GetType(
                "Unity.FoxgloveSDK.Editor.TerunReflectionTypeShapeBuilder");

            Assert.NotNull(builder);
            Assert.NotNull(builder.GetMethod("Build"));
        }

        [Fact]
        public void ReflectionBuilderPreservesRecursiveCollectionAndBinaryIdentity()
        {
            var shape = TerunReflectionTypeShapeBuilder.Build(typeof(CollectionPayload));

            Assert.Equal(TerunTypeShapeKind.Object, shape.Kind);
            var samples = Assert.Single(shape.Fields, field => field.MemberName == nameof(CollectionPayload.Samples));
            Assert.True(samples.Repeated);
            Assert.Equal(TerunCollectionKind.List, samples.RepeatedCollectionKind);
            Assert.Equal(TerunTypeShapeKind.Collection, samples.TypeShape.Kind);
            Assert.Equal(TerunCollectionKind.List, samples.TypeShape.CollectionKind);
            Assert.Equal(TerunTypeShapeKind.Object, samples.TypeShape.ElementShape.Kind);
            Assert.Equal(
                typeof(CollectionSample).FullName!.Replace('+', '.'),
                samples.TypeShape.ElementShape.TypeName);

            var payload = Assert.Single(shape.Fields, field => field.MemberName == nameof(CollectionPayload.Payload));
            Assert.True(payload.Repeated);
            Assert.Equal(TerunCollectionKind.Array, payload.RepeatedCollectionKind);
            Assert.Equal(TerunTypeShapeKind.Collection, payload.TypeShape.Kind);
            Assert.Equal(TerunCollectionKind.Binary, payload.TypeShape.CollectionKind);
            Assert.True(payload.TypeShape.IsBinary);
            Assert.Equal("uint8", payload.TypeShape.ElementShape.CanonicalType);
        }

        public static IEnumerable<object[]> SupportedMessagePackShapes()
        {
            yield return new object[] { typeof(bool) };
            yield return new object[] { typeof(sbyte) };
            yield return new object[] { typeof(byte) };
            yield return new object[] { typeof(short) };
            yield return new object[] { typeof(ushort) };
            yield return new object[] { typeof(int) };
            yield return new object[] { typeof(uint) };
            yield return new object[] { typeof(long) };
            yield return new object[] { typeof(ulong) };
            yield return new object[] { typeof(float) };
            yield return new object[] { typeof(double) };
            yield return new object[] { typeof(string) };
            yield return new object[] { typeof(SmallEnum) };
            yield return new object[] { typeof(SmallEnum?) };
            yield return new object[] { typeof(byte[]) };
            yield return new object[] { typeof(int[]) };
            yield return new object[] { typeof(List<int>) };
            yield return new object[] { typeof(IList<int>) };
            yield return new object[] { typeof(IReadOnlyList<int>) };
            yield return new object[] { typeof(UnityEngine.Vector2) };
            yield return new object[] { typeof(UnityEngine.Vector3) };
            yield return new object[] { typeof(UnityEngine.Quaternion) };
            yield return new object[] { typeof(UnityEngine.Color) };
            yield return new object[] { typeof(CollectionPayload) };
        }

        [Theory]
        [MemberData(nameof(SupportedMessagePackShapes))]
        public void ReflectionBuilderAcceptsTheLockedMessagePackTypeMatrix(Type type)
        {
            var shape = TerunReflectionTypeShapeBuilder.Build(type);

            Assert.NotNull(shape);
        }

        public static IEnumerable<object[]> UnsupportedMessagePackShapes()
        {
            yield return new object[] { typeof(char) };
            yield return new object[] { typeof(decimal) };
            yield return new object[] { typeof(object) };
            yield return new object[] { typeof(DateTime) };
            yield return new object[] { typeof(DateTimeOffset) };
            yield return new object[] { typeof(Guid) };
            yield return new object[] { typeof(TimeSpan) };
            yield return new object[] { typeof(Dictionary<string, int>) };
            yield return new object[] { typeof(HashSet<int>) };
            yield return new object[] { typeof(ICollection<int>) };
            yield return new object[] { typeof(IReadOnlyCollection<int>) };
            yield return new object[] { typeof(Queue<int>) };
            yield return new object[] { typeof(Stack<int>) };
            yield return new object[] { typeof(Collection<int>) };
            yield return new object[] { typeof(ValueTuple) };
            yield return new object[] { typeof((int First, int Second)) };
            yield return new object[] { typeof(Action) };
            yield return new object[] { typeof(IEnumerable<int>) };
            yield return new object[] { typeof(List<>) };
            yield return new object[] { typeof(int[,]) };
            yield return new object[] { typeof(int[][]) };
            yield return new object[] { typeof(List<List<int>>) };
            yield return new object[] { typeof(AbstractPayload) };
            yield return new object[] { typeof(CyclicPayload) };
        }

        [Theory]
        [MemberData(nameof(UnsupportedMessagePackShapes))]
        public void ReflectionBuilderRejectsUnsupportedShapesWithTheStableDiagnostic(Type type)
        {
            var error = Assert.Throws<InvalidOperationException>(
                () => TerunReflectionTypeShapeBuilder.Build(type));

            Assert.StartsWith("TERUN616:", error.Message, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("System.Char")]
        [InlineData("System.Decimal")]
        [InlineData("System.Object")]
        [InlineData("System.DateTime")]
        [InlineData("global::System.DateTimeOffset")]
        [InlineData("System.Guid")]
        [InlineData("TimeSpan")]
        [Trait("Phase", "185-F")]
        public void ManualUnsupportedScalarObjectShapesFailClosed(
            string typeName)
        {
            var shape = TerunTypeShape.Object(
                typeName,
                Array.Empty<TerunTypeField>());

            Assert.False(
                TerunMessagePackTypeShapeRules.IsPublishSupported(
                    shape,
                    string.Empty));
            Assert.False(
                TerunMessagePackTypeShapeRules.IsSubscribeSupported(
                    shape,
                    string.Empty));
            var model = TerunGenerationModel.FromMembers(new[]
            {
                ShapedMember(
                    shape,
                    (int)TerunFlow.PublishAndSubscribe,
                    TerunGenerationDescriptorConstants.MessagePackEncoding,
                    explicitEncoding: true)
            });
            Assert.Contains(
                TerunGenerationModelValidator.Validate(model),
                diagnostic => diagnostic.Id == "TERUN616");
        }

        public static IEnumerable<object[]> InvalidManualCollectionShapes()
        {
            yield return new object[]
            {
                TerunTypeShape.Collection(
                    TerunCollectionKind.Array,
                    TerunTypeShape.Collection(
                        TerunCollectionKind.List,
                        TerunTypeShape.Canonical("int32")))
            };
            yield return new object[]
            {
                TerunTypeShape.Collection(
                    TerunCollectionKind.Binary,
                    TerunTypeShape.Canonical("int32"))
            };
            yield return new object[]
            {
                TerunTypeShape.Collection(
                    TerunCollectionKind.Binary,
                    TerunTypeShape.Canonical("uint8", nullable: true))
            };
            yield return new object[]
            {
                TerunTypeShape.Collection(
                    TerunCollectionKind.Array,
                    TerunTypeShape.Canonical("uint8"))
            };
            yield return new object[]
            {
                TerunTypeShape.Collection(
                    (TerunCollectionKind)99,
                    TerunTypeShape.Canonical("int32"))
            };
        }

        [Theory]
        [MemberData(nameof(InvalidManualCollectionShapes))]
        [Trait("Phase", "185-F")]
        public void ManualInvalidCollectionShapesFailClosed(
            TerunTypeShape shape)
        {
            Assert.False(
                TerunMessagePackTypeShapeRules.IsPublishSupported(
                    shape,
                    string.Empty));
            Assert.False(
                TerunMessagePackTypeShapeRules.IsSubscribeSupported(
                    shape,
                    string.Empty));
            var model = TerunGenerationModel.FromMembers(new[]
            {
                ShapedMember(
                    shape,
                    (int)TerunFlow.PublishAndSubscribe,
                    TerunGenerationDescriptorConstants.MessagePackEncoding,
                    explicitEncoding: true)
            });
            Assert.Contains(
                TerunGenerationModelValidator.Validate(model),
                diagnostic => diagnostic.Id == "TERUN616");
        }

        [Fact]
        [Trait("Phase", "185-F")]
        public void ManualShapeDepthUsesTheSameExactBoundaryAsBothBuilders()
        {
            var accepted = ManualObjectChain(TerunServiceDtoRules.MaxDepth);
            var rejected = ManualObjectChain(TerunServiceDtoRules.MaxDepth + 1);

            Assert.True(
                TerunMessagePackTypeShapeRules.IsPublishSupported(
                    accepted,
                    string.Empty));
            Assert.True(
                TerunMessagePackTypeShapeRules.IsSubscribeSupported(
                    accepted,
                    string.Empty));
            Assert.False(
                TerunMessagePackTypeShapeRules.IsPublishSupported(
                    rejected,
                    string.Empty));
            Assert.False(
                TerunMessagePackTypeShapeRules.IsSubscribeSupported(
                    rejected,
                    string.Empty));

            var model = TerunGenerationModel.FromMembers(new[]
            {
                ShapedMember(
                    rejected,
                    (int)TerunFlow.PublishAndSubscribe,
                    TerunGenerationDescriptorConstants.MessagePackEncoding,
                    explicitEncoding: true)
            });
            Assert.Contains(
                TerunGenerationModelValidator.Validate(model),
                diagnostic => diagnostic.Id == "TERUN616");
        }

        [Fact]
        [Trait("Phase", "185-F")]
        public void DuplicateTopLevelJsonNamesFailClosedForMessagePackTopics()
        {
            var shape = TerunTypeShape.Canonical("int32");
            var model = TerunGenerationModel.FromMembers(new[]
            {
                ShapedMember(
                    shape,
                    (int)TerunFlow.Publish,
                    TerunGenerationDescriptorConstants.MessagePackEncoding,
                    explicitEncoding: true,
                    memberName: "_first",
                    jsonFieldName: "same"),
                ShapedMember(
                    shape,
                    (int)TerunFlow.Publish,
                    TerunGenerationDescriptorConstants.MessagePackEncoding,
                    explicitEncoding: true,
                    memberName: "_second",
                    jsonFieldName: "same")
            });

            Assert.Contains(
                TerunGenerationModelValidator.Validate(model),
                diagnostic => diagnostic.Id == "TERUN022");
        }

        [Fact]
        [Trait("Phase", "185-F")]
        public void OppositeDirectionsMayReuseATopLevelJsonName()
        {
            var shape = TerunTypeShape.Canonical("int32");
            var model = TerunGenerationModel.FromMembers(new[]
            {
                ShapedMember(
                    shape,
                    (int)TerunFlow.Publish,
                    TerunGenerationDescriptorConstants.MessagePackEncoding,
                    explicitEncoding: true,
                    memberName: "_outbound",
                    jsonFieldName: "value"),
                ShapedMember(
                    shape,
                    (int)TerunFlow.Subscribe,
                    TerunGenerationDescriptorConstants.MessagePackEncoding,
                    explicitEncoding: true,
                    memberName: "_inbound",
                    jsonFieldName: "value")
            });

            Assert.DoesNotContain(
                TerunGenerationModelValidator.Validate(model),
                diagnostic => diagnostic.Id == "TERUN022");
        }

        [Fact]
        [Trait("Phase", "185-F")]
        public void DuplicateSubscribeJsonNamesFailClosedForMessagePackTopics()
        {
            var shape = TerunTypeShape.Canonical("int32");
            var model = TerunGenerationModel.FromMembers(new[]
            {
                ShapedMember(
                    shape,
                    (int)TerunFlow.Subscribe,
                    TerunGenerationDescriptorConstants.MessagePackEncoding,
                    explicitEncoding: true,
                    memberName: "_first",
                    jsonFieldName: "same"),
                ShapedMember(
                    shape,
                    (int)TerunFlow.Subscribe,
                    TerunGenerationDescriptorConstants.MessagePackEncoding,
                    explicitEncoding: true,
                    memberName: "_second",
                    jsonFieldName: "same")
            });

            Assert.Contains(
                TerunGenerationModelValidator.Validate(model),
                diagnostic => diagnostic.Id == "TERUN022");
        }

    }
}
