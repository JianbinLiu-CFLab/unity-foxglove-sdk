// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Shared/TerunManifest
// Purpose: Canonical Provider-neutral Terun manifest model.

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

    public sealed class TerunCanonicalManifest
    {
        public int ManifestVersion { get; }
        public string Package { get; }
        public TerunManifestGenerator Generator { get; }
        public TerunManifestSections Sections { get; }
        public string GlobalManifestHash { get; }

        public TerunCanonicalManifest(
            int manifestVersion,
            string packageName,
            TerunManifestGenerator generator,
            TerunManifestSections sections,
            string globalManifestHash)
        {
            ManifestVersion = manifestVersion;
            Package = packageName ?? string.Empty;
            Generator =
                generator
                ?? throw new ArgumentNullException(nameof(generator));
            Sections =
                sections
                ?? throw new ArgumentNullException(nameof(sections));
            GlobalManifestHash = globalManifestHash ?? string.Empty;
        }
    }

    public sealed class TerunManifestGenerator
    {
        public string Name { get; }
        public int MajorVersion { get; }

        public TerunManifestGenerator(
            string name,
            int majorVersion)
        {
            Name = name ?? string.Empty;
            MajorVersion = majorVersion;
        }
    }

    public sealed class TerunManifestSections
    {
        public TerunManifestTerunSection Terun { get; }
        public TerunManifestSubscriptionSection Subscriptions { get; }

        public TerunManifestSections(
            TerunManifestTerunSection terun)
            : this(
                terun,
                new TerunManifestSubscriptionSection(
                    string.Empty,
                    Array.Empty<
                        TerunManifestSubscriptionBinding>()))
        {
        }

        public TerunManifestSections(
            TerunManifestTerunSection terun,
            TerunManifestSubscriptionSection subscriptions)
        {
            Terun =
                terun
                ?? throw new ArgumentNullException(nameof(terun));
            Subscriptions =
                subscriptions
                ?? throw new ArgumentNullException(
                    nameof(subscriptions));
        }
    }

    public sealed class TerunManifestSubscriptionSection
    {
        public string ManifestHash { get; }
        public IReadOnlyList<TerunManifestSubscriptionBinding>
            Bindings { get; }

        public TerunManifestSubscriptionSection(
            string manifestHash,
            IReadOnlyList<TerunManifestSubscriptionBinding>
                bindings)
        {
            ManifestHash = manifestHash ?? string.Empty;
            Bindings = new List<
                    TerunManifestSubscriptionBinding>(
                    bindings
                    ?? Array.Empty<
                        TerunManifestSubscriptionBinding>())
                .AsReadOnly();
        }
    }

    public sealed class TerunManifestSubscriptionBinding
    {
        public string DeclaringType { get; }
        public string MemberName { get; }
        public string Topic { get; }
        public string Flow { get; }
        public IReadOnlyList<string> PublishTransportIds { get; }
        public string SubscribeTransportId { get; }
        public string Reliability { get; }
        public string Durability { get; }
        public string History { get; }
        public int Depth { get; }
        public bool SupportsWebSocket { get; }
        public bool IsStream { get; }

        public TerunManifestSubscriptionBinding(
            string declaringType,
            string memberName,
            string topic,
            string flow,
            IReadOnlyList<string> publishTransportIds,
            string subscribeTransportId,
            string reliability,
            string durability,
            string history,
            int depth,
            bool supportsWebSocket,
            bool isStream)
        {
            DeclaringType = declaringType ?? string.Empty;
            MemberName = memberName ?? string.Empty;
            Topic = topic ?? string.Empty;
            Flow = flow ?? string.Empty;
            PublishTransportIds = publishTransportIds == null
                ? null
                : Array.AsReadOnly(
                    publishTransportIds
                        .OrderBy(
                            value => value,
                            StringComparer.Ordinal)
                        .ToArray());
            SubscribeTransportId = subscribeTransportId;
            Reliability = reliability ?? "inherit";
            Durability = durability ?? "inherit";
            History = history ?? "inherit";
            Depth = depth;
            SupportsWebSocket = supportsWebSocket;
            IsStream = isStream;
        }
    }

    public sealed class TerunManifestTerunSection
    {
        public string ManifestHash { get; }
        public IReadOnlyList<TerunManifestType> Types { get; }

        public TerunManifestTerunSection(
            string manifestHash,
            IReadOnlyList<TerunManifestType> types)
        {
            ManifestHash = manifestHash ?? string.Empty;
            Types = new List<TerunManifestType>(
                    types
                    ?? Array.Empty<TerunManifestType>())
                .AsReadOnly();
        }
    }

    public sealed class TerunManifestType
    {
        public string DeclaringType { get; }
        public IReadOnlyList<TerunManifestContract> Contracts { get; }

        public TerunManifestType(
            string declaringType,
            IReadOnlyList<TerunManifestContract> contracts)
        {
            DeclaringType = declaringType ?? string.Empty;
            Contracts = new List<TerunManifestContract>(
                    contracts
                    ?? Array.Empty<TerunManifestContract>())
                .AsReadOnly();
        }
    }

    public sealed class TerunManifestContract
    {
        public string DeclaringType { get; }
        public string Topic { get; }
        public string SchemaName { get; }
        public string WireSchemaName => SchemaName;
        public string LogicalSchemaName { get; }
        public string Encoding { get; }
        public bool IncludesTransportSelection { get; }
        public IReadOnlyList<string> PublishTransportIds { get; }
        public string SubscribeTransportId { get; }
        public string ContractHash { get; }
        public string BindingHash { get; }
        public string PolicyHash { get; }
        public string Flow { get; }
        public IReadOnlyList<TerunManifestField> Fields { get; }
        public TerunManifestPolicy Policy { get; }
        public bool PublishAvailable { get; }
        public bool SubscribeAvailable { get; }
        public string PublishUnavailableDiagnosticId { get; }
        public string PublishUnavailableReason { get; }
        public string SubscribeUnavailableDiagnosticId { get; }
        public string SubscribeUnavailableReason { get; }
        public string UnavailableDiagnosticId
            => SharedUnavailableValue(
                PublishAvailable,
                PublishUnavailableDiagnosticId,
                SubscribeAvailable,
                SubscribeUnavailableDiagnosticId);
        public string UnavailableReason
            => SharedUnavailableValue(
                PublishAvailable,
                PublishUnavailableReason,
                SubscribeAvailable,
                SubscribeUnavailableReason);

        public TerunManifestContract(
            string declaringType,
            string topic,
            string schemaName,
            string encoding,
            string contractHash,
            string bindingHash,
            string policyHash,
            IReadOnlyList<TerunManifestField> fields,
            TerunManifestPolicy policy,
            string flow = "Publish",
            string logicalSchemaName = "",
            bool publishAvailable = true,
            bool subscribeAvailable = true,
            string unavailableDiagnosticId = "",
            string unavailableReason = "",
            string publishUnavailableDiagnosticId = null,
            string publishUnavailableReason = null,
            string subscribeUnavailableDiagnosticId = null,
            string subscribeUnavailableReason = null,
            bool includesTransportSelection = false,
            IReadOnlyList<string> publishTransportIds = null,
            string subscribeTransportId = null)
        {
            DeclaringType = declaringType ?? string.Empty;
            Topic = topic ?? string.Empty;
            SchemaName = schemaName ?? string.Empty;
            LogicalSchemaName = logicalSchemaName ?? string.Empty;
            Encoding = encoding ?? string.Empty;
            IncludesTransportSelection = includesTransportSelection;
            PublishTransportIds = publishTransportIds == null
                ? null
                : Array.AsReadOnly(
                    publishTransportIds
                        .OrderBy(
                            value => value,
                            StringComparer.Ordinal)
                        .ToArray());
            SubscribeTransportId = subscribeTransportId;
            ContractHash = contractHash ?? string.Empty;
            BindingHash = bindingHash ?? string.Empty;
            PolicyHash = policyHash ?? string.Empty;
            Flow = string.IsNullOrWhiteSpace(flow)
                ? "Publish"
                : flow;
            Fields = new List<TerunManifestField>(
                    fields
                    ?? Array.Empty<TerunManifestField>())
                .AsReadOnly();
            Policy =
                policy
                ?? throw new ArgumentNullException(nameof(policy));
            PublishAvailable = publishAvailable;
            SubscribeAvailable = subscribeAvailable;
            PublishUnavailableDiagnosticId = publishAvailable
                ? string.Empty
                : publishUnavailableDiagnosticId
                  ?? unavailableDiagnosticId
                  ?? string.Empty;
            PublishUnavailableReason = publishAvailable
                ? string.Empty
                : publishUnavailableReason
                  ?? unavailableReason
                  ?? string.Empty;
            SubscribeUnavailableDiagnosticId = subscribeAvailable
                ? string.Empty
                : subscribeUnavailableDiagnosticId
                  ?? unavailableDiagnosticId
                  ?? string.Empty;
            SubscribeUnavailableReason = subscribeAvailable
                ? string.Empty
                : subscribeUnavailableReason
                  ?? unavailableReason
                  ?? string.Empty;
        }

        private static string SharedUnavailableValue(
            bool publishAvailable,
            string publishValue,
            bool subscribeAvailable,
            string subscribeValue)
        {
            if (publishAvailable)
                return subscribeAvailable
                    ? string.Empty
                    : subscribeValue;
            if (subscribeAvailable)
                return publishValue;
            if (string.IsNullOrEmpty(publishValue))
                return subscribeValue;
            if (string.IsNullOrEmpty(subscribeValue))
                return publishValue;
            return string.Equals(
                publishValue,
                subscribeValue,
                StringComparison.Ordinal)
                ? publishValue
                : string.Empty;
        }
    }

    public sealed class TerunManifestField
    {
        public string JsonName { get; }
        public string MemberName { get; }
        public string MemberKind { get; }
        public string Type { get; }
        public bool Nullable { get; }
        public bool Array { get; }
        public bool Aggregate { get; }
        public TerunProtobufMetadata ProtobufMetadata { get; }
        public TerunTypeShape TypeShape { get; }
        public TerunNormalizedScheduleTuple NormalizedSchedule { get; }

        public TerunManifestField(
            string jsonName,
            string memberName,
            string memberKind,
            string type,
            bool nullable,
            bool array,
            bool aggregate = false,
            int protobufFieldNumber = 0,
            TerunTypeShape typeShape = null,
            TerunNormalizedScheduleTuple normalizedSchedule = null,
            TerunProtobufMetadata protobufMetadata = null)
        {
            JsonName = jsonName ?? string.Empty;
            MemberName = memberName ?? string.Empty;
            MemberKind = memberKind ?? string.Empty;
            Type = type ?? string.Empty;
            Nullable = nullable;
            Array = array;
            Aggregate = aggregate;
            TypeShape = typeShape;
            ProtobufMetadata =
                protobufMetadata
                ?? (protobufFieldNumber == 0
                    ? null
                    : TerunProtobufMetadata.FromTypeShape(
                        typeShape,
                        protobufFieldNumber));
            NormalizedSchedule = normalizedSchedule;
        }
    }

    public sealed class TerunManifestPolicy
    {
        public string Mode { get; }
        public float Hz { get; }
        public float Tolerance { get; }

        public TerunManifestPolicy(
            string mode,
            float hz,
            float tolerance)
        {
            Mode = mode ?? string.Empty;
            Hz = hz;
            Tolerance = tolerance;
        }
    }
}
