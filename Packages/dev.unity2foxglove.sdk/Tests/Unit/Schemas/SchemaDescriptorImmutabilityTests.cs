// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Schemas
// Purpose: Schema registries return copies, reject null inputs and keep typed message definitions.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System;
using Foxglove.Schemas;
using Google.Protobuf.Reflection;
using Google.Protobuf;
using Unity.FoxgloveSDK.Schemas;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    /// <summary>Protobuf and default schema registries hand out copies and fail fast on invalid input.</summary>
    [Trait("Domain", "Schemas")]
    public sealed class SchemaDescriptorImmutabilityTests
    {
        [Fact]
        public void ProtobufDescriptorLookupReturnsCopies()
        {
            var registry = ProtobufSchemaRegistryLoader.FromDefault(new DefaultSchemaRegistry());
            var first = registry.GetFileDescriptorSet("foxglove.FrameTransform");
            Assert.True(first != null && first.Length > 0,
                "134-11A-1: protobuf descriptor lookup returns bytes");

            var original = (byte[])first.Clone();
            first[0] ^= 0xff;

            var second = registry.GetFileDescriptorSet("foxglove.FrameTransform");
            Assert.True(second != null && second.SequenceEqual(original),
                "134-11A-2: mutating returned protobuf descriptor does not corrupt registry state");
            Assert.True(!ReferenceEquals(first, second),
                "134-11A-3: protobuf descriptor lookups return distinct arrays");
        }

        [Fact]
        public void RegisteredProtobufRawContentReturnsCopies()
        {
            var schemaRegistry = new DefaultSchemaRegistry();
            var registry = ProtobufSchemaRegistryLoader.FromDefault(schemaRegistry);
            registry.RegisterAll();

            Assert.True(schemaRegistry.TryGetSchema("foxglove.FrameTransform", "protobuf", out var first),
                "134-11B-1: protobuf schema is registered");
            Assert.True(first.RawContent != null && first.RawContent.Length > 0,
                "134-11B-2: protobuf schema exposes raw descriptor bytes");

            var original = (byte[])first.RawContent.Clone();
            first.RawContent[0] ^= 0xff;

            Assert.True(schemaRegistry.TryGetSchema("foxglove.FrameTransform", "protobuf", out var second),
                "134-11B-3: protobuf schema remains lookupable after caller mutation");
            Assert.True(second.RawContent != null && second.RawContent.SequenceEqual(original),
                "134-11B-4: mutating returned RawContent does not corrupt schema registry state");
            Assert.True(!ReferenceEquals(first.RawContent, second.RawContent),
                "134-11B-5: schema lookups return distinct RawContent arrays");
        }

        [Fact]
        public void ProtobufStreamConstructorRejectsNullStream()
        {
            var ex = Assert.Throws<ArgumentNullException>(() => new ProtobufSchemaRegistry((Stream)null, new DefaultSchemaRegistry()));
            Assert.True(ex.ParamName == "fileDescriptorSetStream",
                "134-11B-6: protobuf stream constructor rejects null streams with a named argument");
        }

        [Fact]
        public void ProtobufRegisterAllReusesCachedBase64Content()
        {
            var descriptorSet = CreateSingleMessageDescriptorSet("phase134_cached.proto", "phase134", "CachedBase64");
            var capture = new CaptureSchemaRegistry();
            var registry = new ProtobufSchemaRegistry(descriptorSet.ToByteArray(), capture);

            registry.RegisterAll();
            registry.RegisterAll();

            Assert.True(capture.Entries.Count == 2
                  && ReferenceEquals(capture.Entries[0].Content, capture.Entries[1].Content),
                "134-11B-7: protobuf RegisterAll reuses cached base64 schema strings");
        }

        [Fact]
        public void ProtobufRegistryHandlesDeepDependencyChainsIteratively()
        {
            const int Depth = 500;
            var descriptorSet = new FileDescriptorSet();
            for (var i = 0; i < Depth; i++)
            {
                var file = new FileDescriptorProto
                {
                    Name = "phase134_deep_" + i + ".proto",
                    Package = "phase134"
                };
                if (i == 0)
                    file.MessageType.Add(new DescriptorProto { Name = "DeepRoot" });
                if (i + 1 < Depth)
                    file.Dependency.Add("phase134_deep_" + (i + 1) + ".proto");
                descriptorSet.File.Add(file);
            }

            var registry = new ProtobufSchemaRegistry(descriptorSet.ToByteArray(), new DefaultSchemaRegistry());
            var bytes = registry.GetFileDescriptorSet("phase134.DeepRoot");

            Assert.True(bytes != null && bytes.Length > 0,
                "134-11B-8: protobuf dependency collection handles deep chains without recursive stack growth");
        }

        [Fact]
        public void DefaultRegistryClonesRawContentOnRegister()
        {
            var rawContent = new byte[] { 1, 2, 3, 4 };
            var registry = new DefaultSchemaRegistry();
            registry.Register(new SchemaEntry
            {
                Name = "phase134.RawSchema",
                Encoding = "protobuf",
                Content = Convert.ToBase64String(rawContent),
                RawContent = rawContent
            });

            rawContent[0] = 99;

            Assert.True(registry.TryGetSchema("phase134.RawSchema", "protobuf", out var entry),
                "134-11C-1: directly registered schema is lookupable");
            Assert.True(entry.RawContent != null && entry.RawContent.SequenceEqual(new byte[] { 1, 2, 3, 4 }),
                "134-11C-2: mutating caller-owned RawContent after Register does not corrupt registry state");
        }

        [Fact]
        public void EmptyPackageDescriptorNamesAreMapped()
        {
            var descriptorSet = new FileDescriptorSet();
            var file = new FileDescriptorProto
            {
                Name = "phase134_empty_package.proto",
                Syntax = "proto3"
            };
            file.MessageType.Add(new DescriptorProto { Name = "EmptyPackageMessage" });
            descriptorSet.File.Add(file);

            var registry = new ProtobufSchemaRegistry(descriptorSet.ToByteArray(), new DefaultSchemaRegistry());

            Assert.True(registry.GetFileDescriptorSet("EmptyPackageMessage") != null,
                "134-11E-1: protobuf descriptor map supports package-less message names");
            Assert.True(registry.GetFileDescriptorSet(".EmptyPackageMessage") == null,
                "134-11E-2: protobuf descriptor map does not create leading-dot package-less names");
        }

        [Fact]
        public void ProtobufSetupRejectsNullInputs()
        {
            Assert.True(Throws<ArgumentNullException>(() => ProtobufSchemasSetup.RegisterSchemas(null)),
                "134-11F-1: protobuf schema setup rejects null schema registry");
        }

        [Fact]
        public void ProtobufLoaderRejectsNullAssembly()
        {
            Assert.True(Throws<ArgumentNullException>(() => ProtobufSchemaRegistryLoader.FromEmbeddedResource((Assembly)null, new DefaultSchemaRegistry())),
                "134-11G-1: protobuf embedded-resource loader rejects null assembly");
        }

        [Fact]
        public void ProtobufLoaderRejectsMissingFilePath()
        {
            Assert.True(Throws<ArgumentException>(() => ProtobufSchemaRegistryLoader.FromFile(null, new DefaultSchemaRegistry())),
                "134-11G-2: protobuf file loader rejects null paths clearly");
            Assert.True(Throws<ArgumentException>(() => ProtobufSchemaRegistryLoader.FromFile(" ", new DefaultSchemaRegistry())),
                "134-11G-3: protobuf file loader rejects blank paths clearly");
        }

        [Fact]
        public void ProtoCatalogUsesSharedSchemaNamesAndNullSafeLookup()
        {
            Assert.True(FoxgloveProtoSchemaCatalog.TryGet(FoxgloveSchemaDefinitions.FrameTransformSchemaName, out var entry)
                  && entry.SchemaName == FoxgloveSchemaDefinitions.FrameTransformSchemaName,
                "134-11H-1: protobuf catalog resolves shared schema definition names");

            Assert.True(!FoxgloveProtoSchemaCatalog.TryGet(null, out var nullEntry) && nullEntry == null,
                "134-11H-2: protobuf catalog null lookup is a safe miss");
        }

        [Fact]
        public void ScenePrimitiveListsAreStronglyTyped()
        {
            var entity = new SceneEntity();
            entity.Arrows.Add(new ArrowPrimitive());
            entity.Spheres.Add(new SpherePrimitive());
            entity.Cylinders.Add(new CylinderPrimitive());
            entity.Lines.Add(new LinePrimitive { Type = LinePrimitiveType.LineList });
            entity.Triangles.Add(new TriangleListPrimitive());
            entity.Texts.Add(new TextPrimitive());
            entity.Models.Add(new ModelPrimitive { Data = new byte[] { 1, 2, 3 } });

            Assert.True(entity.Arrows.Count == 1
                  && entity.Spheres.Count == 1
                  && entity.Cylinders.Count == 1
                  && entity.Lines.Count == 1
                  && entity.Triangles.Count == 1
                  && entity.Texts.Count == 1
                  && entity.Models.Count == 1,
                "134-11I-1: SceneEntity exposes concrete primitive DTO lists");

            ArrowPrimitive arrow = entity.Arrows[0];
            SpherePrimitive sphere = entity.Spheres[0];
            CylinderPrimitive cylinder = entity.Cylinders[0];
            LinePrimitive line = entity.Lines[0];
            TriangleListPrimitive triangles = entity.Triangles[0];
            TextPrimitive text = entity.Texts[0];
            ModelPrimitive model = entity.Models[0];
            Assert.True(line.Type == LinePrimitiveType.LineList && model.Data.Length == 3
                  && arrow != null && sphere != null && cylinder != null && triangles != null && text != null,
                "134-11I-2: SceneEntity primitive lists return their concrete DTO types without casts");
        }

        private static FileDescriptorSet CreateSingleMessageDescriptorSet(
            string fileName,
            string packageName,
            string messageName)
        {
            var descriptorSet = new FileDescriptorSet();
            var file = new FileDescriptorProto
            {
                Name = fileName,
                Package = packageName
            };
            file.MessageType.Add(new DescriptorProto { Name = messageName });
            descriptorSet.File.Add(file);
            return descriptorSet;
        }

        private sealed class CaptureSchemaRegistry : ISchemaRegistry
        {
            public readonly List<SchemaEntry> Entries = new List<SchemaEntry>();

            public bool TryGetSchema(string name, out SchemaEntry entry)
            {
                entry = default;
                return false;
            }

            public void Register(SchemaEntry entry)
            {
                Entries.Add(entry);
            }
        }

        private static bool Throws<T>(Action action) where T : Exception
        {
            try
            {
                action();
                return false;
            }
            catch (T)
            {
                return true;
            }
        }
    }
}
