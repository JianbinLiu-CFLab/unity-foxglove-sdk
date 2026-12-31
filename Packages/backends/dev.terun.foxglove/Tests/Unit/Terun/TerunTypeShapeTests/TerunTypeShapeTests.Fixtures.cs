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
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{

#pragma warning disable CS0649 // Type-shape reflection fixture fields are never assigned directly.
public sealed partial class TerunTypeShapeTests
    {
        private static TerunGenerationMember ShapedMember(
            TerunTypeShape shape,
            int mode,
            string encoding,
            bool explicitEncoding,
            string memberName = "_incoming",
            float hz = 10f,
            bool explicitHz = false,
            string jsonFieldName = "")
        {
            var presence = explicitEncoding
                ? TerunNamedArgumentPresence.Encoding
                : TerunNamedArgumentPresence.None;
            if (explicitHz)
                presence |= TerunNamedArgumentPresence.Hz;
            return new TerunGenerationMember(
                "Demo",
                "ShapeOwner",
                memberName,
                "field",
                shape.TypeName,
                false,
                false,
                string.Empty,
                "/phase185/shape",
                hz,
                shape.TypeName,
                (int)TerunPolicy.FixedRate,
                0f,
                "Test",
                0,
                string.Empty,
                jsonFieldName: jsonFieldName,
                mode: mode,
                encoding: encoding,
                typeShape: shape,
                namedArgumentPresence: presence);
        }

        private static TerunTypeShape ManualObjectChain(int relativeDepth)
        {
            var shape = TerunTypeShape.Canonical("int32");
            for (var index = 0; index < relativeDepth; index++)
            {
                shape = TerunTypeShape.Object(
                    "Demo.Depth" + index,
                    new[]
                    {
                        new TerunTypeField(
                            "next",
                            "Next",
                            shape)
                    });
            }
            return shape;
        }

        private static void AssertDirectionAvailability(
            TerunTypeShape shape,
            bool publishAvailable,
            bool subscribeAvailable)
        {
            var publish = TerunGenerationModel.FromMembers(new[]
            {
                ShapedMember(
                    shape,
                    (int)TerunFlow.Publish,
                    TerunGenerationDescriptorConstants.InheritEncoding,
                    explicitEncoding: false)
            });
            var subscribe = TerunGenerationModel.FromMembers(new[]
            {
                ShapedMember(
                    shape,
                    (int)TerunFlow.Subscribe,
                    TerunGenerationDescriptorConstants.InheritEncoding,
                    explicitEncoding: false)
            });

            Assert.Equal(
                publishAvailable,
                Assert.Single(
                    Assert.Single(publish.Types).Members[0].EncodingVariants,
                    value => value.Encoding == "msgpack").PublishAvailable);
            Assert.Equal(
                subscribeAvailable,
                Assert.Single(
                    Assert.Single(subscribe.Types).Members[0].EncodingVariants,
                    value => value.Encoding == "msgpack").SubscribeAvailable);
        }

        private static bool MessagePackPublishAvailable(TerunGenerationMember member)
            => Assert.Single(
                member.EncodingVariants,
                value => value.Encoding == TerunGenerationDescriptorConstants.MessagePackEncoding)
                .PublishAvailable;

        private static void AssertComponentShape(
            TerunTypeShape shape,
            string typeName,
            IReadOnlyList<string> components)
        {
            Assert.NotNull(shape);
            Assert.Equal(TerunTypeShapeKind.Object, shape.Kind);
            Assert.Equal(typeName, shape.TypeName);
            Assert.True(shape.CanConstruct);
            Assert.Equal(components, shape.Fields.Select(field => field.JsonName).ToArray());
            Assert.All(shape.Fields, field =>
            {
                Assert.Equal(field.JsonName, field.MemberName);
                Assert.True(field.CanAssign);
                Assert.Equal(TerunTypeShapeKind.Canonical, field.TypeShape.Kind);
                Assert.Equal("float32", field.TypeShape.CanonicalType);
            });
        }

        private static void AssertNullableReuseShape(TerunTypeShape shape)
        {
            var required = Assert.Single(
                shape.Fields,
                field => field.MemberName == "Required");
            var optional = Assert.Single(
                shape.Fields,
                field => field.MemberName == "Optional");

            Assert.False(required.IsNullable);
            Assert.False(required.TypeShape.Nullable);
            Assert.True(optional.IsNullable);
            Assert.True(optional.TypeShape.Nullable);
        }

        private static string FieldIdentity(TerunTypeField field)
            => field.JsonName
               + "|"
               + field.MemberName
               + "|"
               + field.TypeShape.Kind
               + "|"
               + field.TypeShape.CanonicalType;

        private static string ShapeIdentity(TerunTypeShape shape)
            => shape.Kind
               + ":"
               + shape.TypeName
               + ":"
               + shape.CanonicalType
               + "["
               + string.Join(
                   ",",
                   shape.Fields.Select(field =>
                       field.JsonName
                       + "="
                       + ShapeIdentity(field.TypeShape)))
               + "]"
               + (shape.ElementShape == null
                   ? string.Empty
                   : "<" + ShapeIdentity(shape.ElementShape) + ">");

        private static IEnumerable<MetadataReference> TrustedPlatformReferences()
        {
            var locations = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator)
                .Append(
                    typeof(Newtonsoft.Json.JsonPropertyAttribute)
                        .Assembly.Location)
                .Distinct(StringComparer.OrdinalIgnoreCase);
            return locations.Select(location => MetadataReference.CreateFromFile(location));
        }

        private static string FindRepositoryRoot()
        {
            var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
            while (directory != null)
            {
                if (File.Exists(Path.Combine(
                        directory.FullName,
                        "Packages",
                        "ros2", "dev.terun.ros2.native",
                        "Editor",
                        "SourceGenerators",
                        "src",
                        "TerunRoslynRos2CustomDtoShapeBuilder.cs")))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }

            throw new DirectoryNotFoundException("Repository root was not found from the test base directory.");
        }

        private static CSharpCompilation CreateDepthReuseCompilation(
            int deepestIndex,
            bool shallowFirst)
        {
            var source = new System.Text.StringBuilder();
            source.AppendLine("namespace Demo {");
            source.AppendLine(
                "public sealed class Shared { public int Value; }");
            for (var index = deepestIndex; index >= 0; index--)
            {
                var target = index == deepestIndex
                    ? "Shared"
                    : "Deep" + (index + 1);
                source.Append("public sealed class Deep")
                    .Append(index)
                    .Append(" { public ")
                    .Append(target)
                    .AppendLine(" Next; }");
            }
            source.AppendLine("public sealed class Root {");
            if (shallowFirst)
            {
                source.AppendLine("public Shared Shallow;");
                source.AppendLine("public Deep0 Deep;");
            }
            else
            {
                source.AppendLine("public Deep0 Deep;");
                source.AppendLine("public Shared Shallow;");
            }
            source.AppendLine("} }");
            return CSharpCompilation.Create(
                "Phase185MemoDepth_"
                + deepestIndex
                + "_"
                + shallowFirst
                + "_"
                + Guid.NewGuid().ToString("N"),
                new[] { CSharpSyntaxTree.ParseText(source.ToString()) },
                TrustedPlatformReferences(),
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary));
        }

        private enum WideEnum : long
        {
            TooLarge = (long)int.MaxValue + 1L
        }

        private enum SmallEnum
        {
            Unknown = 0,
            Active = 1
        }

        private enum NoZeroEnum
        {
            First = 1,
            Second = 2
        }

        private sealed class CollectionPayload
        {
            public List<CollectionSample> Samples { get; set; }
            public byte[] Payload { get; set; }
        }

        private sealed class CollectionSample
        {
            public int Value { get; set; }
        }

        private struct ValuePayload
        {
            public int Value;
        }

        private sealed class ReferencePayload
        {
            public int Value;
        }

        private sealed class NoDefaultConstructorPayload
        {
            public NoDefaultConstructorPayload(int value)
            {
                Value = value;
            }

            public int Value { get; set; }
        }

        private sealed class InitOnlyPayload
        {
            public int Value { get; init; }
        }


        private struct NullableReuseSample
        {
            public int Value;
        }

        private sealed class RequiredFirstNullableReusePayload
        {
            public NullableReuseSample Required;
            public NullableReuseSample? Optional;
        }

        private sealed class OptionalFirstNullableReusePayload
        {
            public NullableReuseSample? Optional;
            public NullableReuseSample Required;
        }

        private sealed class DuplicateJsonNamePayload
        {
            [Newtonsoft.Json.JsonProperty("same")]
            public int First;

            [Newtonsoft.Json.JsonProperty("same")]
            public int Second;
        }

        private class DuplicateJsonNameBase
        {
            [Newtonsoft.Json.JsonProperty("same")]
            public int First;
        }

        private sealed class DuplicateJsonNameDerived :
            DuplicateJsonNameBase
        {
            [Newtonsoft.Json.JsonProperty("same")]
            public int Second;
        }

    }
}
