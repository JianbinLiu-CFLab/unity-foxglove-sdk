// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Shared/TerunDescriptor
// Purpose: Extracted from TerunProtobufContractBuilder.cs (TerunProtobufContract, TerunProtobufContractInput, TerunProtobufFieldInput).

using System;
using System.Collections.Generic;

namespace Unity.FoxgloveSDK.Editor
{
    public sealed class TerunProtobufContract
    {
        public TerunProtobufContract(string messageFullName, byte[] fileDescriptorSet)
        {
            MessageFullName = messageFullName ?? string.Empty;
            FileDescriptorSet = fileDescriptorSet == null ? Array.Empty<byte>() : (byte[])fileDescriptorSet.Clone();
        }

        public string MessageFullName { get; }
        public byte[] FileDescriptorSet { get; }
    }

    public sealed class TerunProtobufContractInput
    {
        public TerunProtobufContractInput(
            string declaringType,
            string topic,
            string schemaName,
            IReadOnlyList<TerunProtobufFieldInput> fields)
        {
            DeclaringType = declaringType ?? string.Empty;
            Topic = topic ?? string.Empty;
            SchemaName = schemaName ?? string.Empty;
            Fields = new List<TerunProtobufFieldInput>(fields ?? Array.Empty<TerunProtobufFieldInput>()).AsReadOnly();
        }

        public string DeclaringType { get; }
        public string Topic { get; }
        public string SchemaName { get; }
        public IReadOnlyList<TerunProtobufFieldInput> Fields { get; }
        public string Encoding => TerunGenerationDescriptorConstants.ProtobufEncoding;
    }

    public sealed class TerunProtobufFieldInput
    {
        public TerunProtobufFieldInput(
            string jsonName,
            string memberName,
            string canonicalType,
            bool isArray,
            int protobufFieldNumber = 0,
            TerunTypeShape typeShape = null,
            TerunProtobufMetadata protobufMetadata = null)
        {
            JsonName = jsonName ?? string.Empty;
            MemberName = memberName ?? string.Empty;
            CanonicalType = canonicalType ?? string.Empty;
            IsArray = isArray;
            TypeShape = typeShape;
            ProtobufMetadata = protobufMetadata
                               ?? TerunProtobufMetadata.FromTypeShape(
                                   typeShape,
                                   protobufFieldNumber);
        }

        public string JsonName { get; }
        public string MemberName { get; }
        public string CanonicalType { get; }
        public bool IsArray { get; }
        public int ProtobufFieldNumber => ProtobufMetadata?.FieldNumber ?? 0;
        public TerunTypeShape TypeShape { get; }
        public TerunProtobufMetadata ProtobufMetadata { get; }
    }
}
