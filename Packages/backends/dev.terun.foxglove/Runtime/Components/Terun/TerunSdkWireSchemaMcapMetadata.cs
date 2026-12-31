// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: Extracted from TerunSchemaMcapMetadata.cs (SdkWireSchemaComponentIdentity, SdkWireSchemaMcapMetadata).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>One schemaless Component MessagePack contract actually written to a recording.</summary>
    internal sealed class SdkWireSchemaComponentIdentity
    {
        [JsonProperty("topic", Order = 0)]
        public string Topic { get; set; }

        [JsonProperty("encoding", Order = 1)]
        public string Encoding { get; set; }

        [JsonProperty("logicalSchema", Order = 2)]
        public string LogicalSchema { get; set; }

        [JsonProperty("shapeIdentity", Order = 3)]
        public string ShapeIdentity { get; set; }
    }

    /// <summary>SDK-wide wire-schema identity stored alongside recording metadata.</summary>
    public static class SdkWireSchemaMcapMetadata
    {
        public const string MetadataName = "unity2foxglove.sdk.wire-schema";
        private const int LegacyMetadataVersion = 1;
        private const int SchemaOnlyMetadataVersion = 2;
        private const int MetadataVersion = 3;

        private sealed class Envelope
        {
            [JsonProperty("version", Order = 0)]
            public int Version { get; set; }

            [JsonProperty("hash", Order = 1)]
            public string Hash { get; set; }

            [JsonProperty("components", Order = 2)]
            public List<SdkWireSchemaComponentIdentity> Components { get; set; }
        }

        public static bool TryCreateJson(string hash, out string json)
        {
            json = null;
            if (string.IsNullOrWhiteSpace(hash))
                return false;

            json = JsonConvert.SerializeObject(new Envelope
            {
                Version = SchemaOnlyMetadataVersion,
                Hash = hash
            }, Formatting.None);
            return true;
        }

        internal static bool TryCreateJson(
            string hash,
            IReadOnlyList<SdkWireSchemaComponentIdentity> components,
            out string json)
        {
            json = null;
            if (string.IsNullOrWhiteSpace(hash))
                return false;

            var copiedComponents = components == null
                ? null
                : components
                    .Where(component => component != null)
                    .Select(component => new SdkWireSchemaComponentIdentity
                    {
                        Topic = component.Topic ?? string.Empty,
                        Encoding = component.Encoding ?? string.Empty,
                        LogicalSchema = component.LogicalSchema ?? string.Empty,
                        ShapeIdentity = component.ShapeIdentity ?? string.Empty
                    })
                    .ToList();
            json = JsonConvert.SerializeObject(new Envelope
            {
                Version = copiedComponents != null && copiedComponents.Count > 0
                    ? MetadataVersion
                    : SchemaOnlyMetadataVersion,
                Hash = hash,
                Components = copiedComponents != null && copiedComponents.Count > 0
                    ? copiedComponents
                    : null
            }, Formatting.None);
            return true;
        }

        public static bool TryParseJson(string json, out string hash, out string error)
            => TryParseJson(json, out hash, out _, out error);

        public static bool TryParseJson(
            string json,
            out string hash,
            out int version,
            out string error)
            => TryParseJson(json, out hash, out version, out _, out error);

        internal static bool TryParseJson(
            string json,
            out string hash,
            out int version,
            out IReadOnlyList<SdkWireSchemaComponentIdentity> components,
            out string error)
        {
            hash = string.Empty;
            version = 0;
            components = Array.Empty<SdkWireSchemaComponentIdentity>();
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(json))
            {
                error = "metadata value is empty";
                return false;
            }

            Envelope envelope;
            try
            {
                envelope = JsonConvert.DeserializeObject<Envelope>(json);
            }
            catch (Exception ex) when (ex is JsonException || ex is ArgumentException)
            {
                error = ex.Message;
                return false;
            }

            if (envelope == null
                || (envelope.Version != LegacyMetadataVersion
                    && envelope.Version != SchemaOnlyMetadataVersion
                    && envelope.Version != MetadataVersion))
            {
                error = "unsupported SDK wire-schema metadata version";
                return false;
            }

            if (string.IsNullOrWhiteSpace(envelope.Hash))
            {
                error = "hash is missing";
                return false;
            }

            version = envelope.Version;
            hash = envelope.Hash;
            components = envelope.Components ?? new List<SdkWireSchemaComponentIdentity>();
            return true;
        }
    }
}
