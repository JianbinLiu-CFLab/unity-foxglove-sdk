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


public sealed partial class TerunTypeShapeTests
    {
        public static IEnumerable<object[]> MessagePackCollectionContractMatrix()
        {
            yield return new object[] { typeof(int[]), "int[]", true };
            yield return new object[] { typeof(List<int>), "List<int>", true };
            yield return new object[] { typeof(IList<int>), "IList<int>", true };
            yield return new object[] { typeof(IReadOnlyList<int>), "IReadOnlyList<int>", true };
            yield return new object[] { typeof(HashSet<int>), "HashSet<int>", false };
            yield return new object[] { typeof(ICollection<int>), "ICollection<int>", false };
            yield return new object[] { typeof(IReadOnlyCollection<int>), "IReadOnlyCollection<int>", false };
            yield return new object[] { typeof(Queue<int>), "Queue<int>", false };
            yield return new object[] { typeof(Stack<int>), "Stack<int>", false };
            yield return new object[] { typeof(Collection<int>), "Collection<int>", false };
        }

        [Theory]
        [MemberData(nameof(MessagePackCollectionContractMatrix))]
        public void RoslynAndReflectionBuildersShareTheExactLockedCollectionWhitelist(
            Type reflectionType,
            string sourceType,
            bool supported)
        {
            var compilation = CSharpCompilation.Create(
                "Phase185CollectionWhitelist_" + sourceType.GetHashCode(),
                new[]
                {
                    CSharpSyntaxTree.ParseText(
                        "using System.Collections.Generic;"
                        + "using System.Collections.ObjectModel;"
                        + "namespace Demo { public sealed class Payload { public "
                        + sourceType
                        + " Value { get; set; } } }")
                },
                TrustedPlatformReferences(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var property = compilation.GetTypeByMetadataName("Demo.Payload")
                ?.GetMembers("Value")
                .OfType<IPropertySymbol>()
                .Single();

            Assert.NotNull(property);
            if (supported)
            {
                Assert.NotNull(TerunReflectionTypeShapeBuilder.Build(reflectionType));
                Assert.True(TerunRoslynTypeShapeBuilder.TryBuild(property.Type, out var roslyn));
                Assert.NotNull(roslyn);
            }
            else
            {
                Assert.Throws<InvalidOperationException>(
                    () => TerunReflectionTypeShapeBuilder.Build(reflectionType));
                Assert.False(TerunRoslynTypeShapeBuilder.TryBuild(property.Type, out _));
            }
        }

        [Fact]
        public void UnityValueTypesUseStableComponentObjectShapesAcrossBothHosts()
        {
            const string source = @"
namespace UnityEngine
{
    public struct Vector2 { public float x; public float y; }
    public struct Vector3 { public float x; public float y; public float z; }
    public struct Quaternion { public float x; public float y; public float z; public float w; }
    public struct Color { public float r; public float g; public float b; public float a; }
}";
            var compilation = CSharpCompilation.Create(
                "Phase185UnityShapeParity",
                new[] { CSharpSyntaxTree.ParseText(source) },
                TrustedPlatformReferences(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var cases = new[]
            {
                (typeof(UnityEngine.Vector2), "UnityEngine.Vector2", new[] { "x", "y" }),
                (typeof(UnityEngine.Vector3), "UnityEngine.Vector3", new[] { "x", "y", "z" }),
                (typeof(UnityEngine.Quaternion), "UnityEngine.Quaternion", new[] { "x", "y", "z", "w" }),
                (typeof(UnityEngine.Color), "UnityEngine.Color", new[] { "r", "g", "b", "a" })
            };

            foreach (var (reflectionType, metadataName, components) in cases)
            {
                var reflection = TerunReflectionTypeShapeBuilder.Build(reflectionType);
                var symbol = compilation.GetTypeByMetadataName(metadataName);

                Assert.NotNull(symbol);
                Assert.True(TerunRoslynTypeShapeBuilder.TryBuild(symbol, out var roslyn));
                AssertComponentShape(reflection, metadataName, components);
                AssertComponentShape(roslyn, metadataName, components);
                Assert.Equal(
                    reflection.Fields.Select(FieldIdentity),
                    roslyn.Fields.Select(FieldIdentity));
            }
        }

        [Fact]
        [Trait("Phase", "185-F")]
        public void ObjectShapesCarryValueTypeIdentityAcrossBothHosts()
        {
            const string source = @"
namespace Demo
{
    public struct ValuePayload { public int Value; }
    public sealed class ReferencePayload { public int Value; }
}";
            var compilation = CSharpCompilation.Create(
                "Phase185ObjectValueTypeParity",
                new[] { CSharpSyntaxTree.ParseText(source) },
                TrustedPlatformReferences(),
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary));

            var valueSymbol = compilation.GetTypeByMetadataName(
                "Demo.ValuePayload");
            var referenceSymbol = compilation.GetTypeByMetadataName(
                "Demo.ReferencePayload");
            Assert.NotNull(valueSymbol);
            Assert.NotNull(referenceSymbol);
            Assert.True(
                TerunRoslynTypeShapeBuilder.TryBuild(
                    valueSymbol,
                    out var roslynValue));
            Assert.True(
                TerunRoslynTypeShapeBuilder.TryBuild(
                    referenceSymbol,
                    out var roslynReference));

            Assert.True(roslynValue.IsValueType);
            Assert.False(roslynReference.IsValueType);
            Assert.True(
                TerunReflectionTypeShapeBuilder.Build(
                    typeof(ValuePayload)).IsValueType);
            Assert.False(
                TerunReflectionTypeShapeBuilder.Build(
                    typeof(ReferencePayload)).IsValueType);
        }

        [Fact]
        public void ObjectShapeFieldOrderIsCanonicalAcrossNestedHostDiscoveryOrder()
        {
            var firstNested = TerunTypeShape.Object(
                "Demo.Nested",
                new[]
                {
                    new TerunTypeField("second", "Second", TerunTypeShape.Canonical("float32")),
                    new TerunTypeField("first", "First", TerunTypeShape.Canonical("int32"))
                });
            var secondNested = TerunTypeShape.Object(
                "Demo.Nested",
                new[]
                {
                    new TerunTypeField("first", "First", TerunTypeShape.Canonical("int32")),
                    new TerunTypeField("second", "Second", TerunTypeShape.Canonical("float32"))
                });
            var first = TerunTypeShape.Object(
                "Demo.Root",
                new[]
                {
                    new TerunTypeField("zeta", "Zeta", TerunTypeShape.Canonical("string")),
                    new TerunTypeField("alpha", "Alpha", firstNested)
                });
            var second = TerunTypeShape.Object(
                "Demo.Root",
                new[]
                {
                    new TerunTypeField("alpha", "Alpha", secondNested),
                    new TerunTypeField("zeta", "Zeta", TerunTypeShape.Canonical("string"))
                });

            Assert.Equal(new[] { "alpha", "zeta" }, first.Fields.Select(field => field.JsonName));
            Assert.Equal(
                new[] { "first", "second" },
                first.Fields[0].TypeShape.Fields.Select(field => field.JsonName));
            Assert.Equal(
                ShapeIdentity(first),
                ShapeIdentity(second));

            var firstModel = TerunGenerationModel.FromMembers(new[]
            {
                ShapedMember(
                    first,
                    (int)TerunFlow.Publish,
                    encoding: TerunGenerationDescriptorConstants.MessagePackEncoding,
                    explicitEncoding: true,
                    memberName: "_root")
            });
            var secondModel = TerunGenerationModel.FromMembers(new[]
            {
                ShapedMember(
                    second,
                    (int)TerunFlow.Publish,
                    encoding: TerunGenerationDescriptorConstants.MessagePackEncoding,
                    explicitEncoding: true,
                    memberName: "_root")
            });

            Assert.Equal(
                TerunGenerationDescriptorJsonWriter.Write(firstModel),
                TerunGenerationDescriptorJsonWriter.Write(secondModel));
        }

        [Fact]
        [Trait("Phase", "185-F")]
        public void TypeShapeIdentityIsInjectiveForDelimiterBearingNames()
        {
            var scalar = TerunTypeShape.Canonical("int32");
            var scalarIdentity =
                TerunTypeShapeIdentityFormatter.Build(
                    scalar,
                    includeUsageTraits: true);
            var fieldSuffix =
                ":0:0:1:0{" + scalarIdentity + "};";
            var twoFields = TerunTypeShape.Object(
                "Demo.Collision",
                new[]
                {
                    new TerunTypeField("a", "X", scalar),
                    new TerunTypeField("b", "Y", scalar)
                });
            var oneField = TerunTypeShape.Object(
                "Demo.Collision",
                new[]
                {
                    new TerunTypeField(
                        "a=X" + fieldSuffix + "b",
                        "Y",
                        scalar)
                });

            Assert.NotEqual(
                TerunTypeShapeIdentityFormatter.Build(
                    twoFields,
                    includeUsageTraits: true),
                TerunTypeShapeIdentityFormatter.Build(
                    oneField,
                    includeUsageTraits: true));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ExplicitMessagePackAcceptsOneOrdinaryOrExactlyOneStreamSubscribeMember(
            bool isStream)
        {
            var model = TerunGenerationModel.FromMembers(new[]
            {
                Member(
                    "_incoming",
                    mode: (int)TerunFlow.Subscribe,
                    encoding: TerunGenerationDescriptorConstants.MessagePackEncoding,
                    explicitEncoding: true,
                    isStream: isStream)
            });

            Assert.DoesNotContain(
                TerunGenerationModelValidator.Validate(model),
                diagnostic => diagnostic.Id == "TERUN618");
        }

        [Fact]
        public void ExplicitMessagePackAcceptsEqualNormalizedScheduleTuples()
        {
            var model = TerunGenerationModel.FromMembers(new[]
            {
                Member(
                    "_first",
                    mode: (int)TerunFlow.Publish,
                    encoding: TerunGenerationDescriptorConstants.MessagePackEncoding,
                    explicitEncoding: true,
                    hz: 20f,
                    explicitHz: true),
                Member(
                    "_second",
                    mode: (int)TerunFlow.Publish,
                    encoding: TerunGenerationDescriptorConstants.MessagePackEncoding,
                    explicitEncoding: true,
                    hz: 20f,
                    explicitHz: true)
            });

            Assert.DoesNotContain(
                TerunGenerationModelValidator.Validate(model),
                diagnostic => diagnostic.Id == "TERUN619");
            Assert.All(
                model.Types.Single().Members,
                member => Assert.True(Assert.Single(member.EncodingVariants).PublishAvailable));
        }

        [Fact]
        public void ExplicitMessagePackTreatsByteArrayAsSupportedBinaryWithoutLegacyBlobWarning()
        {
            var memberData = new TerunCodeGenerator.MemberData(
                "_payload",
                typeof(byte[]),
                "field",
                "Demo",
                "BinaryPublisher",
                "/phase185/binary",
                10f,
                "Demo.Binary",
                mode: (int)TerunFlow.Publish,
                encoding: (int)TerunEncoding.MessagePack,
                namedArgumentPresence: TerunNamedArgumentPresence.Encoding);
            var model = TerunReflectionGenerationModelLowerer.Lower(
                new[] { memberData.ToReflectionMember() });
            var diagnostics = TerunGenerationModelValidator.Validate(model);

            Assert.DoesNotContain(
                diagnostics,
                diagnostic => diagnostic.Id == "TERUN010"
                              || diagnostic.Id == "TERUN616");
            Assert.True(Assert.Single(model.Types.Single().Members).TypeShape.IsBinary);
        }

        [Fact]
        public void EnumOutsideSignedInt32FailsWithTheStableMessagePackDiagnostic()
        {
            var error = Assert.Throws<InvalidOperationException>(
                () => TerunReflectionTypeShapeBuilder.Build(typeof(WideEnum)));

            Assert.Contains("TERUN616", error.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void EncodingNeutralEnumShapeContainsOnlyDeclaredValuesAcrossBothBuilders()
        {
            var reflection = TerunReflectionTypeShapeBuilder.Build(typeof(NoZeroEnum));
            var compilation = CSharpCompilation.Create(
                "Phase185EnumShapeParity",
                new[]
                {
                    CSharpSyntaxTree.ParseText(
                        "namespace Demo { public enum NoZeroEnum { First = 1, Second = 2 } }")
                },
                TrustedPlatformReferences(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var symbol = compilation.GetTypeByMetadataName("Demo.NoZeroEnum");

            Assert.NotNull(symbol);
            Assert.True(TerunRoslynTypeShapeBuilder.TryBuild(symbol, out var roslyn));
            Assert.Equal(
                new[] { "First:1", "Second:2" },
                reflection.EnumValues.Select(value => value.Name + ":" + value.Number).ToArray());
            Assert.Equal(
                new[] { "First:1", "Second:2" },
                roslyn.EnumValues.Select(value => value.Name + ":" + value.Number).ToArray());
        }

    }
}
