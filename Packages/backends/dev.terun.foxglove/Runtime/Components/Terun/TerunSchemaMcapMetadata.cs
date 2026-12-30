// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: MCAP metadata envelope and replay guard helpers for generated Terun schema info.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>Replay guard result states for Terun schema metadata stored in MCAP files.</summary>
    public enum TerunReplaySchemaGuardState
    {
        Match,
        MissingRecorded,
        MissingCurrent,
        MalformedRecorded,
        Mismatch,
        Skipped
    }

    /// <summary>
    /// Comparison result for recorded and current Terun schema manifest hashes.
    /// For a mode-aware evaluation, <see cref="IsBlocking"/> is the decision
    /// for the selected schema identity policy.
    /// </summary>
    public sealed class TerunReplaySchemaGuardResult
    {
        public TerunReplaySchemaGuardState State { get; }
        /// <summary>
        /// True when the evaluated contract blocks replay.
        /// </summary>
        public bool IsBlocking { get; }
        public string Message { get; }
        public string RecordedGlobalManifestHash { get; }
        public string CurrentGlobalManifestHash { get; }

        public TerunReplaySchemaGuardResult(
            TerunReplaySchemaGuardState state,
            bool isBlocking,
            string message,
            string recordedGlobalManifestHash,
            string currentGlobalManifestHash)
        {
            State = state;
            IsBlocking = isBlocking;
            Message = message ?? string.Empty;
            RecordedGlobalManifestHash = recordedGlobalManifestHash ?? string.Empty;
            CurrentGlobalManifestHash = currentGlobalManifestHash ?? string.Empty;
        }
    }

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

    /// <summary>
    /// Builds and evaluates the Terun contract metadata carried by MCAP files;
    /// this replay identity guard is not an ordinary topic inventory check.
    /// </summary>
    public static class TerunSchemaMcapMetadata
    {
        public const string MetadataName = "terun.schema";
        public const int SchemaMetadataVersion = 4;

        public static bool TryCreateJson(TerunSchemaManifestInfo manifest, out string json)
            => TryCreateJson(manifest, string.Empty, out json);

        public static bool TryCreateJson(
            TerunSchemaManifestInfo manifest,
            string sdkWireSchemaHash,
            out string json)
        {
            json = null;
            if (!HasUsableHash(manifest))
                return false;

            var record = CreateRecord(manifest, sdkWireSchemaHash);
            json = JsonConvert.SerializeObject(record, Formatting.None);
            return true;
        }

        public static TerunSchemaMcapMetadataRecord CreateRecord(
            TerunSchemaManifestInfo manifest,
            string sdkWireSchemaHash = "")
        {
            if (!HasUsableHash(manifest))
                throw new ArgumentException("Terun schema manifest info is missing a global manifest hash.", nameof(manifest));

            var contracts = new List<TerunSchemaMcapContractMetadata>();
            foreach (var type in manifest.Types ?? Array.Empty<TerunSchemaTypeInfo>())
            {
                if (type?.Contracts == null)
                    continue;

                foreach (var contract in type.Contracts)
                {
                    if (contract == null)
                        continue;

                    contracts.Add(CreateContractMetadata(contract, SchemaMetadataVersion));
                }
            }

            contracts.Sort(CompareContracts);

            return new TerunSchemaMcapMetadataRecord
            {
                SchemaMetadataVersion = SchemaMetadataVersion,
                ManifestVersion = manifest.ManifestVersion,
                GeneratorVersion = FormatGeneratorVersion(manifest.GeneratorMajorVersion),
                GeneratorMajorVersion = manifest.GeneratorMajorVersion,
                GlobalManifestHash = manifest.GlobalManifestHash,
                ManifestHash = manifest.TerunManifestHash,
                TypeCount = manifest.TypeCount,
                ContractCount = manifest.ContractCount,
                FieldCount = manifest.FieldCount,
                Contracts = contracts,
                SdkWireSchemaHash = sdkWireSchemaHash ?? string.Empty
            };
        }

        public static bool TryParseJson(
            string json,
            out TerunSchemaMcapMetadataRecord record,
            out string error)
        {
            record = null;
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(json))
            {
                error = "metadata value is empty";
                return false;
            }

            try
            {
                record = JsonConvert.DeserializeObject<TerunSchemaMcapMetadataRecord>(json);
            }
            catch (Exception ex) when (IsRecoverableJsonParseException(ex))
            {
                error = ex.Message;
                return false;
            }

            if (record == null)
            {
                error = "metadata JSON did not deserialize to a record";
                return false;
            }

            if (record.SchemaMetadataVersion < 1 || record.SchemaMetadataVersion > SchemaMetadataVersion)
            {
                error = "unsupported schema metadata version: " + record.SchemaMetadataVersion.ToString(CultureInfo.InvariantCulture);
                return false;
            }

            if (string.IsNullOrWhiteSpace(record.GlobalManifestHash))
            {
                error = "globalManifestHash is missing";
                return false;
            }

            if (string.IsNullOrWhiteSpace(record.ManifestHash))
            {
                error = "manifestHash is missing";
                return false;
            }

            if (record.Contracts == null)
            {
                error = "contracts array is missing";
                return false;
            }

            // Version 2 introduced field arrays; every later version retains that contract.
            if (record.SchemaMetadataVersion >= 2
                && record.Contracts.Any(contract => contract?.Fields == null))
            {
                error = "schema metadata contract fields are missing";
                return false;
            }

            return true;
        }

        internal static TerunSchemaMcapContractMetadata CreateContractMetadata(TerunSchemaContractInfo contract, int schemaVersion)
        {
            return new TerunSchemaMcapContractMetadata
            {
                DeclaringType = contract.DeclaringType,
                Topic = contract.Topic,
                SchemaName = contract.SchemaName,
                Encoding = contract.Encoding,
                Flow = contract.Flow,
                ContractHash = contract.ContractHash,
                BindingHash = contract.BindingHash,
                PolicyHash = contract.PolicyHash,
                Fields = (contract.Fields ?? Array.Empty<TerunSchemaFieldInfo>())
                    .Select((field, ordinal) => CreateFieldMetadata(
                        field, contract.Encoding, ordinal, schemaVersion)).ToList()
            };
        }

        internal static TerunSchemaMcapFieldMetadata CreateFieldMetadata(
            TerunSchemaFieldInfo field,
            string encoding,
            int ordinal,
            int schemaVersion = SchemaMetadataVersion)
        {
            return new TerunSchemaMcapFieldMetadata
            {
                Name = field?.JsonName ?? string.Empty,
                CanonicalType = field?.Type ?? string.Empty,
                Ordinal = ordinal,
                Encoding = encoding ?? string.Empty,
                Nullable = field?.Nullable ?? false,
                Array = field?.Array ?? false,
                Aggregate = field?.Aggregate ?? false,
                ProtobufFieldNumber = field?.ProtobufFieldNumber ?? 0,
                TypeShapeDigest = ComputeTypeShapeDigest(field?.TypeShape, schemaVersion)
            };
        }

        internal static string ComputeTypeShapeDigest(TerunTypeShapeInfo shape, int schemaVersion)
        {
            if (shape == null)
                return string.Empty;

            using var sha = SHA256.Create();
            byte[] digest;
            if (schemaVersion < 4)
            {
                var builder = new StringBuilder();
                AppendTypeShape(builder, shape);
                digest = sha.ComputeHash(Encoding.UTF8.GetBytes(builder.ToString()));
            }
            else
            {
                using var stream = new MemoryStream();
                using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
                    WriteFramedTypeShape(writer, shape);
                stream.Position = 0;
                digest = sha.ComputeHash(stream);
            }
            var result = new char[digest.Length * 2];
            const string alphabet = "0123456789abcdef";
            for (var i = 0; i < digest.Length; i++)
            {
                result[i * 2] = alphabet[digest[i] >> 4];
                result[i * 2 + 1] = alphabet[digest[i] & 0x0f];
            }
            return new string(result);
        }

        private static void WriteFramedTypeShape(BinaryWriter writer, TerunTypeShapeInfo shape)
        {
            writer.Write((int)shape.Kind);
            writer.Write(shape.TypeName);
            writer.Write(shape.CanonicalType);
            writer.Write(shape.Nullable);
            writer.Write((int)shape.CollectionKind);
            writer.Write(shape.CanConstruct);
            writer.Write(shape.IsValueType);
            writer.Write(shape.ElementShape != null);
            if (shape.ElementShape != null)
                WriteFramedTypeShape(writer, shape.ElementShape);
            writer.Write(shape.Fields.Count);
            foreach (var field in shape.Fields)
            {
                writer.Write(field.JsonName);
                writer.Write(field.MemberName);
                writer.Write(field.Repeated);
                writer.Write((int)field.RepeatedCollectionKind);
                writer.Write(field.CanAssign);
                writer.Write(field.Nullable);
                WriteFramedTypeShape(writer, field.TypeShape);
            }
            writer.Write(shape.EnumValues.Count);
            foreach (var value in shape.EnumValues)
            {
                writer.Write(value.Name);
                writer.Write(value.Number);
            }
            writer.Write((byte)0xff);
        }

        private static void AppendTypeShape(StringBuilder builder, TerunTypeShapeInfo shape)
        {
            builder.Append((int)shape.Kind).Append('|')
                .Append(shape.TypeName).Append('|')
                .Append(shape.CanonicalType).Append('|')
                .Append(shape.Nullable ? '1' : '0').Append('|')
                .Append((int)shape.CollectionKind).Append('|')
                .Append(shape.CanConstruct ? '1' : '0').Append('|')
                .Append(shape.IsValueType ? '1' : '0');
            if (shape.ElementShape != null)
            {
                builder.Append("<element>");
                AppendTypeShape(builder, shape.ElementShape);
            }
            foreach (var field in shape.Fields ?? Array.Empty<TerunTypeFieldInfo>())
            {
                builder.Append("<field>").Append(field.JsonName).Append('|')
                    .Append(field.MemberName).Append('|')
                    .Append(field.Repeated ? '1' : '0').Append('|')
                    .Append((int)field.RepeatedCollectionKind).Append('|')
                    .Append(field.CanAssign ? '1' : '0').Append('|')
                    .Append(field.Nullable ? '1' : '0');
                AppendTypeShape(builder, field.TypeShape);
            }
            foreach (var value in shape.EnumValues ?? Array.Empty<TerunEnumValueInfo>())
                builder.Append("<enum>").Append(value.Name).Append('|').Append(value.Number);
        }

        public static TerunReplaySchemaGuardResult CreateMissingRecordedResult()
            => new TerunReplaySchemaGuardResult(
                TerunReplaySchemaGuardState.MissingRecorded,
                false,
                "Recorded MCAP does not contain Terun schema metadata; replay will continue without schema hash enforcement.",
                string.Empty,
                string.Empty);

        public static TerunReplaySchemaGuardResult CreateMalformedRecordedResult(string detail)
            => new TerunReplaySchemaGuardResult(
                TerunReplaySchemaGuardState.MalformedRecorded,
                false,
                "Recorded Terun schema metadata is malformed. " +
                (string.IsNullOrWhiteSpace(detail) ? string.Empty : detail),
                string.Empty,
                string.Empty);

        public static TerunReplaySchemaGuardResult CreateMalformedRecordedResult(
            string detail,
            SchemaIdentityMode identityMode)
            => ApplyMalformedPolicy(
                CreateMalformedRecordedResult(detail),
                identityMode);

        private static TerunReplaySchemaGuardResult ApplyMalformedPolicy(
            TerunReplaySchemaGuardResult malformed,
            SchemaIdentityMode identityMode)
        {
            if (identityMode == SchemaIdentityMode.Off)
                return CreateSkippedResult();

            var isBlocking = identityMode == SchemaIdentityMode.Strict;
            return new TerunReplaySchemaGuardResult(
                malformed.State,
                isBlocking,
                malformed.Message
                + (isBlocking
                    ? " Replay blocked by strict schema identity policy."
                    : " Replay will continue without schema hash enforcement."),
                malformed.RecordedGlobalManifestHash,
                malformed.CurrentGlobalManifestHash);
        }

        public static TerunReplaySchemaGuardResult EvaluateRecordedJson(
            string recordedJson,
            TerunSchemaManifestInfo current)
        {
            if (!TryParseJson(recordedJson, out var recorded, out var error))
                return CreateMalformedRecordedResult(error, SchemaIdentityMode.Warn);

            return Evaluate(recorded, current);
        }

        public static TerunReplaySchemaGuardResult EvaluateRecordedJson(
            string recordedJson,
            TerunSchemaManifestInfo current,
            SchemaIdentityMode identityMode)
        {
            if (identityMode == SchemaIdentityMode.Off)
                return CreateSkippedResult();

            if (!TryParseJson(recordedJson, out var recorded, out var error))
                return CreateMalformedRecordedResult(error, identityMode);
            return Evaluate(recorded, current, identityMode);
        }

        public static TerunReplaySchemaGuardResult Evaluate(
            TerunSchemaMcapMetadataRecord recorded,
            TerunSchemaManifestInfo current,
            SchemaIdentityMode identityMode)
        {
            if (identityMode == SchemaIdentityMode.Off)
                return CreateSkippedResult();

            if (recorded == null)
                return CreateMissingRecordedResult();

            if (TerunSchemaInfoRegistry.HasConflict)
            {
                return new TerunReplaySchemaGuardResult(
                    TerunReplaySchemaGuardState.Mismatch,
                    true,
                    "Current Terun schema authority is conflicted; replay schema identity is not authoritative. Replay blocked.",
                    recorded.GlobalManifestHash,
                    current?.GlobalManifestHash ?? string.Empty);
            }

            var compatibility = TerunCompatibilityAnalyzer.Analyze(recorded, current);
            var decision = compatibility.Decide(identityMode);
            var isBlocking = decision == TerunCompatibilityDecision.Block;
            if (compatibility.Classification == TerunCompatibilityClass.Exact)
                return new TerunReplaySchemaGuardResult(
                    TerunReplaySchemaGuardState.Match,
                    false,
                    compatibility.Message,
                    recorded.GlobalManifestHash,
                    current?.GlobalManifestHash ?? string.Empty);
            return new TerunReplaySchemaGuardResult(
                TerunReplaySchemaGuardState.Mismatch,
                isBlocking,
                "Terun replay schema mismatch.\n"
                + compatibility.Message
                + (isBlocking ? "\nReplay blocked." : "\nReplay continued."),
                recorded.GlobalManifestHash,
                current?.GlobalManifestHash ?? string.Empty);
        }

        /// <summary>
        /// Whether an SDK version that this version cannot read may have used a name for its schema identity.
        /// Those versions name it "unity2foxglove.&lt;feature&gt;.schema", but other programs may use such a name too.
        /// </summary>
        internal static bool IsSchemaRecordNameOfAnotherSdkVersion(string metadataName)
            => metadataName != null
               && metadataName.StartsWith("unity2foxglove.", StringComparison.Ordinal)
               && metadataName.EndsWith(".schema", StringComparison.Ordinal);

        /// <summary>Whether a metadata record contains a schema identity, whatever its name is.</summary>
        internal static bool ContainsSchemaIdentity(McapMetadata metadata)
            => metadata.Metadata != null
               && metadata.Metadata.TryGetValue("value", out var json)
               && TryParseJson(json, out _, out _);

        /// <summary>Judges such a record like a schema change that cannot be explained.</summary>
        internal static TerunReplaySchemaGuardResult CreateOtherSdkVersionResult(
            string recordedJson,
            TerunSchemaManifestInfo current,
            SchemaIdentityMode identityMode)
        {
            TryParseJson(recordedJson, out var recorded, out _);
            var decision = new TerunCompatibilityResult(TerunCompatibilityClass.Unknown, null, null).Decide(identityMode);
            var isBlocking = decision == TerunCompatibilityDecision.Block;
            return new TerunReplaySchemaGuardResult(
                TerunReplaySchemaGuardState.Mismatch,
                isBlocking,
                "The recording was made with an SDK version whose schema metadata this version cannot read. "
                + "Replay it with that version or record it again."
                + (isBlocking ? "\nReplay blocked." : "\nReplay continued."),
                recorded?.GlobalManifestHash,
                current?.GlobalManifestHash);
        }

        internal static TerunReplaySchemaGuardResult CreateSkippedResult()
            => new TerunReplaySchemaGuardResult(
                TerunReplaySchemaGuardState.Skipped,
                false,
                "Replay schema identity check is disabled.",
                string.Empty,
                string.Empty);

        public static TerunReplaySchemaGuardResult Evaluate(
            TerunSchemaMcapMetadataRecord recorded,
            TerunSchemaManifestInfo current)
        {
            if (recorded == null)
                return CreateMissingRecordedResult();

            if (TerunSchemaInfoRegistry.HasConflict)
            {
                return new TerunReplaySchemaGuardResult(
                    TerunReplaySchemaGuardState.Mismatch,
                    true,
                    "Current Terun schema authority is conflicted; replay schema identity is not authoritative. Replay blocked.",
                    recorded.GlobalManifestHash,
                    current?.GlobalManifestHash ?? string.Empty);
            }

            var recordedHash = recorded.GlobalManifestHash ?? string.Empty;
            if (string.IsNullOrWhiteSpace(recordedHash))
                return CreateMalformedRecordedResult(
                    "globalManifestHash is missing",
                    SchemaIdentityMode.Warn);

            if (!HasUsableHash(current))
            {
                return new TerunReplaySchemaGuardResult(
                    TerunReplaySchemaGuardState.MissingCurrent,
                    false,
                    "Current runtime does not expose generated Terun schema info; replay will continue without schema hash enforcement.",
                    recordedHash,
                    string.Empty);
            }

            var currentHash = current.GlobalManifestHash;
            if (string.Equals(recordedHash, currentHash, StringComparison.Ordinal))
            {
                return new TerunReplaySchemaGuardResult(
                    TerunReplaySchemaGuardState.Match,
                    false,
                    "Recorded Terun schema metadata matches the current runtime manifest hash.",
                    recordedHash,
                    currentHash);
            }

            return new TerunReplaySchemaGuardResult(
                TerunReplaySchemaGuardState.Mismatch,
                true,
                "Terun replay schema mismatch.\n" +
                "Recorded: " + ShortHash(recordedHash) + "\n" +
                "Current:  " + ShortHash(currentHash) + "\n" +
                "Replay blocked.",
                recordedHash,
                currentHash);
        }

        private static bool HasUsableHash(TerunSchemaManifestInfo manifest)
            => manifest != null && !string.IsNullOrWhiteSpace(manifest.GlobalManifestHash);

        private static string FormatGeneratorVersion(int majorVersion)
            => majorVersion.ToString(CultureInfo.InvariantCulture) + ".0.0";

        private static string ShortHash(string hash)
        {
            if (string.IsNullOrEmpty(hash))
                return "<missing>";

            return hash.Length <= 12 ? hash : hash.Substring(0, 12);
        }

        private static int CompareContracts(
            TerunSchemaMcapContractMetadata left,
            TerunSchemaMcapContractMetadata right)
        {
            var compare = string.Compare(left?.Topic, right?.Topic, StringComparison.Ordinal);
            if (compare != 0)
                return compare;

            compare = string.Compare(left?.SchemaName, right?.SchemaName, StringComparison.Ordinal);
            if (compare != 0)
                return compare;

            compare = string.Compare(left?.Encoding, right?.Encoding, StringComparison.Ordinal);
            if (compare != 0)
                return compare;

            compare = string.Compare(left?.Flow, right?.Flow, StringComparison.Ordinal);
            return compare != 0 ? compare : string.Compare(left?.DeclaringType, right?.DeclaringType, StringComparison.Ordinal);
        }

        private static bool IsRecoverableJsonParseException(Exception ex)
        {
            return ex is JsonException
                   || ex is ArgumentException
                   || ex is FormatException
                   || ex is OverflowException
                   || ex is InvalidCastException;
        }
    }
}
