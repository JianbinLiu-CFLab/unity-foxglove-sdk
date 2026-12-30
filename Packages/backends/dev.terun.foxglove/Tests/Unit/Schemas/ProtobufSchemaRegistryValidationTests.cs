// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Schemas
// Purpose: Rejects ambiguous or incomplete Protobuf descriptor registries.

using System;
using System.IO;
using System.Security.Cryptography;
using Foxglove.Schemas;
using Google.Protobuf;
using Google.Protobuf.Reflection;
using Unity.FoxgloveSDK.Schemas;
using Xunit;

using System.Collections.Generic;
namespace Unity.FoxgloveSDK.UnitTests
{
    [Trait("Phase", "187")]
    [Trait("Domain", "Schemas")]
    public sealed class ProtobufSchemaRegistryValidationTests
    {
        [Fact]
        public void PublishedDescriptorSha256MatchesEmbeddedDescriptorBytes()
        {
            using var sha256 = SHA256.Create();
            var actual = Convert.ToHexString(sha256.ComputeHash(FoxgloveSchemas.FileDescriptorSetData)).ToLowerInvariant();

            var published = typeof(FoxgloveSchemas).GetField(nameof(FoxgloveSchemas.FileDescriptorSetSha256));
            Assert.NotNull(published);
            Assert.True(published.IsLiteral);
            Assert.Equal(actual, published.GetRawConstantValue());
        }

        [Fact]
        public void ConstructorRejectsMissingDescriptorDependencies()
        {
            var descriptorSet = new FileDescriptorSet();
            var root = CreateFile("root.proto", "phase187", "Root");
            root.Dependency.Add("missing.proto");
            descriptorSet.File.Add(root);

            var exception = Assert.Throws<InvalidDataException>(() => CreateRegistry(descriptorSet));

            Assert.Contains("missing.proto", exception.Message);
            Assert.Contains("root.proto", exception.Message);
        }

        [Fact]
        public void ConstructorRejectsDuplicateDescriptorFileNames()
        {
            var descriptorSet = new FileDescriptorSet();
            descriptorSet.File.Add(CreateFile("duplicate.proto", "phase187", "First"));
            descriptorSet.File.Add(CreateFile("duplicate.proto", "phase187", "Second"));

            var exception = Assert.Throws<InvalidDataException>(() => CreateRegistry(descriptorSet));

            Assert.Contains("duplicate.proto", exception.Message);
        }

        [Fact]
        public void ConstructorRejectsDuplicateFullyQualifiedMessageNames()
        {
            var descriptorSet = new FileDescriptorSet();
            descriptorSet.File.Add(CreateFile("first.proto", "phase187", "Duplicate"));
            descriptorSet.File.Add(CreateFile("second.proto", "phase187", "Duplicate"));

            var exception = Assert.Throws<InvalidDataException>(() => CreateRegistry(descriptorSet));

            Assert.Contains("phase187.Duplicate", exception.Message);
            Assert.Contains("first.proto", exception.Message);
            Assert.Contains("second.proto", exception.Message);
        }

        private static ProtobufSchemaRegistry CreateRegistry(FileDescriptorSet descriptorSet)
            => new ProtobufSchemaRegistry(descriptorSet.ToByteArray(), new DefaultSchemaRegistry());

        private static FileDescriptorProto CreateFile(string fileName, string packageName, string messageName)
        {
            var file = new FileDescriptorProto
            {
                Name = fileName,
                Package = packageName,
                Syntax = "proto3"
            };
            file.MessageType.Add(new DescriptorProto { Name = messageName });
            return file;
        }

        [Fact]
        public void BundledProtobufDescriptorsAreDependencyFirstAndReversedFails()
        {
            var registry = ProtobufSchemaRegistryLoader.FromDefault(new DefaultSchemaRegistry());
            var checkedSubsets = 0;
            var checkedDependencies = 0;
            foreach (var schemaName in registry.SchemaNames)
            {
                var bytes = registry.GetFileDescriptorSet(schemaName);
                if (bytes == null || bytes.Length == 0)
                    continue;

                Assert.True(IsDependencyFirst(bytes, out var deps, out var failures), $"Ordering failed for {schemaName}: deps={deps}, failures={failures}");
                checkedDependencies += deps;
                checkedSubsets++;
            }
            Assert.True(checkedSubsets >= 40);
            Assert.True(checkedDependencies > 0);

            var reversed = new FileDescriptorSet();
            var dependent = new FileDescriptorProto { Name = "test/dependent.proto" };
            dependent.Dependency.Add("test/base.proto");
            reversed.File.Add(dependent);
            reversed.File.Add(new FileDescriptorProto { Name = "test/base.proto" });
            Assert.False(IsDependencyFirst(reversed.ToByteArray(), out var revDeps, out var revFailures));
            Assert.Equal(1, revDeps);
            Assert.Equal(1, revFailures);
        }

        [Fact]
        public void BundledDescriptorsImuCacheAndCaseInsensitiveSchemaLookupHold()
        {
            var registry = ProtobufSchemaRegistryLoader.FromDefault(new DefaultSchemaRegistry());
            var checkedSubsets = 0;
            foreach (var name in registry.SchemaNames)
            {
                var bytes = registry.GetFileDescriptorSet(name);
                if (bytes == null || bytes.Length == 0) continue;
                var subset = FileDescriptorSet.Parser.ParseFrom(bytes);
                var positions = new Dictionary<string, int>(StringComparer.Ordinal);
                for (var i = 0; i < subset.File.Count; i++)
                    Assert.True(positions.TryAdd(subset.File[i].Name, i));
                foreach (var file in subset.File)
                    foreach (var dep in file.Dependency)
                        if (positions.TryGetValue(dep, out var depIdx))
                            Assert.True(depIdx < positions[file.Name], $"Dependency {dep} must precede {file.Name} in {name}");
                checkedSubsets++;
            }
            Assert.True(checkedSubsets >= 40);

            Assert.Same(ImuSchema.FileDescriptorSetData, ImuSchema.FileDescriptorSetData);

            var schemaReg = new DefaultSchemaRegistry();
            schemaReg.Register(new SchemaEntry { Name = "mixed.Encoding", Encoding = "ProToBuF" });
            Assert.True(schemaReg.TryGetSchema("mixed.Encoding", "PROTOBUF", out var entry));
            Assert.Equal("protobuf", entry.Encoding);
        }

        [Fact]
        public void RepeatedProtobufRegistrationPopulatesIndependentRegistries()
        {
            var first = new DefaultSchemaRegistry();
            var second = new DefaultSchemaRegistry();
            ProtobufSchemasSetup.RegisterSchemas(first);
            ProtobufSchemasSetup.RegisterSchemas(first);
            ProtobufSchemasSetup.RegisterSchemas(second);
            Assert.True(first.TryGetSchema(FoxgloveSchemaDefinitions.CompressedImageSchemaName, "protobuf", out var firstEntry));
            Assert.NotEmpty(firstEntry.RawContent);
            Assert.True(second.TryGetSchema(FoxgloveSchemaDefinitions.CompressedImageSchemaName, "protobuf", out var secondEntry));
            Assert.NotEmpty(secondEntry.RawContent);
        }

        private static bool IsDependencyFirst(byte[] bytes, out int checkedDependencies, out int orderingFailures)
        {
            checkedDependencies = 0;
            orderingFailures = 0;
            var subset = FileDescriptorSet.Parser.ParseFrom(bytes);
            var positions = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < subset.File.Count; i++)
            {
                var name = subset.File[i].Name;
                if (string.IsNullOrEmpty(name) || !positions.TryAdd(name, i))
                {
                    orderingFailures = 1;
                    return false;
                }
            }
            foreach (var file in subset.File)
            {
                foreach (var dep in file.Dependency)
                {
                    if (!positions.TryGetValue(dep, out var depIndex))
                        continue;
                    checkedDependencies++;
                    if (depIndex >= positions[file.Name])
                        orderingFailures++;
                }
            }
            return orderingFailures == 0;
        }
    }
}
