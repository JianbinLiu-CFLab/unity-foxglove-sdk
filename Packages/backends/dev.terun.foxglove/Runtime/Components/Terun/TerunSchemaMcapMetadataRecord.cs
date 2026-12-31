// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: Extracted from TerunSchemaMcapMetadata.cs (TerunSchemaMcapContractMetadata, TerunSchemaMcapFieldMetadata, TerunSchemaMcapMetadataRecord).

using System;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>One Terun topic contract entry in the MCAP schema metadata envelope.</summary>
    public sealed class TerunSchemaMcapContractMetadata
    {
        [JsonProperty("topic", Order = 0)]
        public string Topic { get; set; }

        [JsonProperty("schemaName", Order = 1)]
        public string SchemaName { get; set; }

        [JsonProperty("encoding", Order = 2)]
        public string Encoding { get; set; }

        [JsonProperty("contractHash", Order = 3)]
        public string ContractHash { get; set; }

        [JsonProperty("bindingHash", Order = 4)]
        public string BindingHash { get; set; }

        [JsonProperty("policyHash", Order = 5)]
        public string PolicyHash { get; set; }

        [JsonProperty("fields", Order = 6)]
        public List<TerunSchemaMcapFieldMetadata> Fields { get; set; }

        [JsonProperty("flow", Order = 7)]
        public string Flow { get; set; }

        [JsonProperty("declaringType", Order = 8, NullValueHandling = NullValueHandling.Ignore)]
        public string DeclaringType { get; set; }
    }

    /// <summary>Stable field digest data emitted by schema metadata version 3.</summary>
    public sealed class TerunSchemaMcapFieldMetadata
    {
        [JsonProperty("name", Order = 0)]
        public string Name { get; set; }

        [JsonProperty("canonicalType", Order = 1)]
        public string CanonicalType { get; set; }

        [JsonProperty("ordinal", Order = 2)]
        public int Ordinal { get; set; }

        [JsonProperty("encoding", Order = 3)]
        public string Encoding { get; set; }

        [JsonProperty("nullable", Order = 4)]
        public bool Nullable { get; set; }

        [JsonProperty("array", Order = 5)]
        public bool Array { get; set; }

        [JsonProperty("aggregate", Order = 6)]
        public bool Aggregate { get; set; }

        [JsonProperty("protobufFieldNumber", Order = 7)]
        public int ProtobufFieldNumber { get; set; }

        [JsonProperty("typeShapeDigest", Order = 8)]
        public string TypeShapeDigest { get; set; }
    }

    /// <summary>Deterministic JSON payload stored in the Terun MCAP metadata record.</summary>
    public sealed class TerunSchemaMcapMetadataRecord
    {
        [JsonProperty("schemaMetadataVersion", Order = 0)]
        public int SchemaMetadataVersion { get; set; }

        [JsonProperty("manifestVersion", Order = 1)]
        public int ManifestVersion { get; set; }

        [JsonProperty("generatorVersion", Order = 2)]
        public string GeneratorVersion { get; set; }

        [JsonProperty("generatorMajorVersion", Order = 3)]
        public int GeneratorMajorVersion { get; set; }

        [JsonProperty("globalManifestHash", Order = 4)]
        public string GlobalManifestHash { get; set; }

        [JsonProperty("manifestHash", Order = 5)]
        public string ManifestHash { get; set; }

        [JsonProperty("typeCount", Order = 6)]
        public int TypeCount { get; set; }

        [JsonProperty("contractCount", Order = 7)]
        public int ContractCount { get; set; }

        [JsonProperty("fieldCount", Order = 8)]
        public int FieldCount { get; set; }

        [JsonProperty("contracts", Order = 9)]
        public List<TerunSchemaMcapContractMetadata> Contracts { get; set; }

        [JsonProperty("sdkWireSchemaHash", Order = 10)]
        public string SdkWireSchemaHash { get; set; }
    }
}
