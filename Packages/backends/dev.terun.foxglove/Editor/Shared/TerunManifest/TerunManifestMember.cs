// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Shared/TerunManifest
// Purpose: Extracted from TerunManifestModel.cs (TerunManifestMember).

using System;
using System.Collections.Generic;
using System.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Unity.FoxgloveSDK.Editor
{
    public sealed class TerunManifestMember
    {
        public string Namespace { get; }
        public string ClassName { get; }
        public string MemberName { get; }
        public string MemberKind { get; }
        public string TypeName { get; }
        public bool IsValueType { get; }
        public bool IsArray { get; }
        public string ElementTypeName { get; }
        public string Topic { get; }
        public float Hz { get; }
        public string SchemaName { get; }
        public int Policy { get; }
        public int Flow { get; }
        public int Encoding { get; }
        public TerunProtobufMetadata ProtobufMetadata { get; }
        public TerunTypeShape TypeShape { get; }
        public float Tolerance { get; }
        public bool IsAggregateMember { get; }
        public bool IsStream { get; }
        public string JsonFieldName { get; }
        public IReadOnlyList<string> PublishTransportIds { get; }
        public string SubscribeTransportId { get; }
        public string Reliability { get; }
        public string Durability { get; }
        public string History { get; }
        public int Depth { get; }
        public bool GeneratesWebSocketCodec { get; }
        public object ProviderData { get; }
        public IReadOnlyList<TerunEncodingVariantAvailability>
            EncodingVariants { get; }
        public TerunNormalizedScheduleTuple NormalizedSchedule { get; }

        public TerunManifestMember(
            string ns,
            string className,
            string memberName,
            string memberKind,
            string typeName,
            bool isValueType,
            bool isArray,
            string elementTypeName,
            string topic,
            float hz,
            string schemaName,
            int policy,
            float tolerance,
            bool isAggregateMember = false,
            string jsonFieldName = "",
            int flow = 1,
            int encoding = 2,
            int protobufFieldNumber = 0,
            TerunTypeShape typeShape = null,
            bool generatesWebSocketCodec = true,
            bool isStream = false,
            IReadOnlyList<TerunEncodingVariantAvailability>
                encodingVariants = null,
            TerunNormalizedScheduleTuple normalizedSchedule = null,
            TerunProtobufMetadata protobufMetadata = null,
            IReadOnlyList<string> publishTransportIds = null,
            string subscribeTransportId = null,
            string reliability = "inherit",
            string durability = "inherit",
            string history = "inherit",
            int depth = 0,
            object providerData = null)
        {
            Namespace = ns ?? string.Empty;
            ClassName = className ?? string.Empty;
            MemberName = memberName ?? string.Empty;
            MemberKind = memberKind ?? string.Empty;
            TypeName = typeName ?? string.Empty;
            IsValueType = isValueType;
            IsArray = isArray;
            ElementTypeName = elementTypeName ?? string.Empty;
            Topic = topic ?? string.Empty;
            Hz = hz;
            SchemaName = schemaName ?? string.Empty;
            Policy = policy;
            Flow = flow;
            Encoding = encoding;
            Tolerance = tolerance;
            IsAggregateMember = isAggregateMember;
            JsonFieldName = jsonFieldName ?? string.Empty;
            TypeShape = typeShape;
            ProtobufMetadata =
                protobufMetadata
                ?? (protobufFieldNumber == 0
                    ? null
                    : TerunProtobufMetadata.FromTypeShape(
                        typeShape,
                        protobufFieldNumber));
            GeneratesWebSocketCodec = generatesWebSocketCodec;
            IsStream = isStream;
            EncodingVariants = new List<
                    TerunEncodingVariantAvailability>(
                    encodingVariants
                    ?? DefaultEncodingVariants(
                        encoding,
                        flow))
                .AsReadOnly();
            NormalizedSchedule =
                normalizedSchedule
                ?? new TerunNormalizedScheduleTuple(
                    policy,
                    hz >= 0f,
                    hz,
                    tolerance,
                    string.Empty,
                    TerunConditionMemberKind.None);
            PublishTransportIds = CanonicalTransportIds(
                publishTransportIds);
            SubscribeTransportId = subscribeTransportId;
            Reliability = reliability ?? "inherit";
            Durability = durability ?? "inherit";
            History = history ?? "inherit";
            Depth = depth;
            ProviderData = providerData;
        }

        public static TerunManifestMember FromGenerationMember(
            TerunGenerationMember member)
        {
            if (member == null)
                throw new ArgumentNullException(nameof(member));
            return new TerunManifestMember(
                member.Namespace,
                member.ClassName,
                member.MemberName,
                member.MemberKind,
                member.EmissionTypeName,
                member.IsValueType,
                member.IsArray,
                member.ElementTypeName,
                member.Topic,
                member.Hz,
                member.SchemaName,
                member.Policy,
                member.Tolerance,
                member.IsAggregateMember,
                member.JsonFieldName,
                member.Mode,
                EncodingToValue(member.Encoding),
                member.ProtobufMetadata?.FieldNumber ?? 0,
                member.TypeShape,
                member.GeneratesWebSocketCodec,
                member.IsStream,
                member.EncodingVariants,
                member.NormalizedSchedule,
                member.ProtobufMetadata,
                member.PublishTransportIds,
                member.SubscribeTransportId,
                member.Reliability,
                member.Durability,
                member.History,
                member.Depth,
                member.ProviderData);
        }

        private static int EncodingToValue(string encoding)
        {
            switch (encoding)
            {
                case "protobuf": return 1;
                case "json": return 2;
                case "msgpack": return 3;
                case "":
                case "inherit": return 0;
                default: throw new InvalidOperationException("Unsupported Terun wire encoding: " + encoding);
            }
        }

        private static IReadOnlyList<
            TerunEncodingVariantAvailability>
            DefaultEncodingVariants(
                int encoding,
                int flow)
        {
            var publish =
                flow == (int)TerunFlow.Publish
                || flow
                == (int)TerunFlow.PublishAndSubscribe;
            var subscribe =
                flow == (int)TerunFlow.Subscribe
                || flow
                == (int)TerunFlow.PublishAndSubscribe;
            if (encoding == 0)
            {
                return new[]
                {
                    new TerunEncodingVariantAvailability(
                        TerunGenerationDescriptorConstants
                            .JsonEncoding,
                        publish,
                        subscribe),
                    new TerunEncodingVariantAvailability(
                        TerunGenerationDescriptorConstants
                            .ProtobufEncoding,
                        publish,
                        subscribe),
                    new TerunEncodingVariantAvailability(
                        TerunGenerationDescriptorConstants
                            .MessagePackEncoding,
                        publish,
                        subscribe)
                };
            }

            return new[]
            {
                new TerunEncodingVariantAvailability(
                    EncodingText(encoding),
                    publish,
                    subscribe)
            };
        }

        private static string EncodingText(int encoding)
        {
            switch (encoding)
            {
                case 1:
                    return TerunGenerationDescriptorConstants
                        .ProtobufEncoding;
                case 2:
                    return TerunGenerationDescriptorConstants
                        .JsonEncoding;
                case 3:
                    return TerunGenerationDescriptorConstants
                        .MessagePackEncoding;
                default:
                    return string.Empty;
            }
        }

        private static IReadOnlyList<string> CanonicalTransportIds(
            IReadOnlyList<string> values)
        {
            if (values == null)
                return null;
            var copy = values
                .Select(value => value ?? string.Empty)
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToArray();
            return Array.AsReadOnly(copy);
        }
    }
}
