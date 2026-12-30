// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Shared/TerunDescriptor/Decomposed/TerunGenerationModel
// Purpose: Provider-neutral semantic model section consumed by Terun source emission.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Unity.FoxgloveSDK.Editor
{
    public sealed class TerunGenerationMember
    {
        public readonly string Namespace;
        public readonly string ClassName;
        public readonly string DeclaringType;
        public readonly string MemberName;
        public readonly string MemberKind;
        public readonly string RawTypeName;
        /// <summary>Host-observed type text retained for provenance and debug evidence only.</summary>
        public readonly string RawObservedTypeName;
        /// <summary>Legal generated C# type expression consumed by the shared emitter.</summary>
        public readonly string EmissionTypeName;
        /// <summary>Canonical schema identity token used for manifests and replay hashes.</summary>
        public readonly string CanonicalType;
        public readonly bool IsValueType;
        public readonly bool IsArray;
        public readonly string ElementTypeName;
        public readonly string Topic;
        public readonly string SchemaName;
        public readonly string Encoding;
        public readonly IReadOnlyList<string> PublishTransportIds;
        public readonly string SubscribeTransportId;
        public readonly string Reliability;
        public readonly string Durability;
        public readonly string History;
        public readonly int Depth;
        public readonly bool GeneratesWebSocketCodec;
        public readonly object ProviderData;
        public readonly TerunProtobufMetadata ProtobufMetadata;
        public readonly TerunTypeShape TypeShape;
        public readonly float DeclaredHz;
        public readonly bool HasExplicitHz;
        public readonly float Hz;
        public readonly int Policy;
        public readonly string PolicyName;
        public readonly int Mode;
        public readonly string FlowName;
        public readonly float DeclaredTolerance;
        public readonly float Tolerance;
        public readonly bool HasExplicitTolerance;
        public readonly bool HasNonFiniteHz;
        public readonly bool HasNonFiniteTolerance;
        public readonly string HostKind;
        public readonly int RawMemberOrder;
        public readonly string ConditionalSymbols;
        public readonly string OnlyIf;
        public readonly bool HasExplicitOnlyIf;
        public readonly TerunConditionMemberKind ConditionMemberKind;
        public readonly TerunNamedArgumentPresence NamedArgumentPresence;
        public readonly bool IsAggregateMember;
        public readonly string JsonFieldName;
        public readonly bool IsStream;
        public readonly TerunNormalizedScheduleTuple NormalizedSchedule;
        public IReadOnlyList<TerunEncodingVariantAvailability>
            EncodingVariants { get; }

        public TerunGenerationMember(
            string ns,
            string className,
            string memberName,
            string memberKind,
            string rawTypeName,
            bool isValueType,
            bool isArray,
            string elementTypeName,
            string topic,
            float hz,
            string schemaName,
            int policy,
            float tolerance,
            string hostKind,
            int rawMemberOrder,
            string conditionalSymbols,
            string onlyIf = "",
            bool isAggregateMember = false,
            string jsonFieldName = "",
            int mode = 1,
            string encoding =
                TerunGenerationDescriptorConstants.InheritEncoding,
            int protobufFieldNumber = 0,
            TerunTypeShape typeShape = null,
            bool generatesWebSocketCodec = true,
            TerunNamedArgumentPresence? namedArgumentPresence = null,
            TerunConditionMemberKind conditionMemberKind =
                TerunConditionMemberKind.None,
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
            : this(
                ns,
                className,
                memberName,
                memberKind,
                rawTypeName,
                rawTypeName,
                null,
                isValueType,
                isArray,
                elementTypeName,
                topic,
                hz,
                schemaName,
                policy,
                tolerance,
                hostKind,
                rawMemberOrder,
                conditionalSymbols,
                onlyIf,
                isAggregateMember,
                jsonFieldName,
                mode,
                encoding,
                protobufFieldNumber,
                typeShape,
                generatesWebSocketCodec,
                namedArgumentPresence,
                conditionMemberKind,
                isStream,
                encodingVariants,
                normalizedSchedule,
                protobufMetadata,
                publishTransportIds,
                subscribeTransportId,
                reliability,
                durability,
                history,
                depth,
                providerData)
        {
        }

        public TerunGenerationMember(
            string ns,
            string className,
            string memberName,
            string memberKind,
            string rawObservedTypeName,
            string emissionTypeName,
            bool isValueType,
            bool isArray,
            string elementTypeName,
            string topic,
            float hz,
            string schemaName,
            int policy,
            float tolerance,
            string hostKind,
            int rawMemberOrder,
            string conditionalSymbols,
            string onlyIf = "",
            bool isAggregateMember = false,
            string jsonFieldName = "",
            int mode = 1,
            string encoding =
                TerunGenerationDescriptorConstants.InheritEncoding,
            int protobufFieldNumber = 0,
            TerunTypeShape typeShape = null,
            bool generatesWebSocketCodec = true,
            TerunNamedArgumentPresence? namedArgumentPresence = null,
            TerunConditionMemberKind conditionMemberKind =
                TerunConditionMemberKind.None,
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
            : this(
                ns,
                className,
                memberName,
                memberKind,
                rawObservedTypeName,
                emissionTypeName,
                null,
                isValueType,
                isArray,
                elementTypeName,
                topic,
                hz,
                schemaName,
                policy,
                tolerance,
                hostKind,
                rawMemberOrder,
                conditionalSymbols,
                onlyIf,
                isAggregateMember,
                jsonFieldName,
                mode,
                encoding,
                protobufFieldNumber,
                typeShape,
                generatesWebSocketCodec,
                namedArgumentPresence,
                conditionMemberKind,
                isStream,
                encodingVariants,
                normalizedSchedule,
                protobufMetadata,
                publishTransportIds,
                subscribeTransportId,
                reliability,
                durability,
                history,
                depth,
                providerData)
        {
        }

        public TerunGenerationMember(
            string ns,
            string className,
            string memberName,
            string memberKind,
            string rawObservedTypeName,
            string emissionTypeName,
            string canonicalType,
            bool isValueType,
            bool isArray,
            string elementTypeName,
            string topic,
            float hz,
            string schemaName,
            int policy,
            float tolerance,
            string hostKind,
            int rawMemberOrder,
            string conditionalSymbols,
            string onlyIf = "",
            bool isAggregateMember = false,
            string jsonFieldName = "",
            int mode = 1,
            string encoding =
                TerunGenerationDescriptorConstants.InheritEncoding,
            int protobufFieldNumber = 0,
            TerunTypeShape typeShape = null,
            bool generatesWebSocketCodec = true,
            TerunNamedArgumentPresence? namedArgumentPresence = null,
            TerunConditionMemberKind conditionMemberKind =
                TerunConditionMemberKind.None,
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
            DeclaringType = string.IsNullOrEmpty(Namespace)
                ? ClassName
                : Namespace + "." + ClassName;
            MemberName = memberName ?? string.Empty;
            MemberKind = NormalizeMemberKind(memberKind);
            RawObservedTypeName = rawObservedTypeName ?? string.Empty;
            RawTypeName = RawObservedTypeName;
            EmissionTypeName =
                TerunEmissionTypeNameFormatter.NormalizeCSharpTypeName(
                    emissionTypeName);
            IsValueType = isValueType;
            IsArray = isArray;
            ElementTypeName = string.IsNullOrEmpty(elementTypeName)
                ? string.Empty
                : TerunEmissionTypeNameFormatter.NormalizeCSharpTypeName(
                    elementTypeName);
            Topic = topic ?? string.Empty;
            SchemaName = schemaName ?? string.Empty;
            Encoding = encoding ?? string.Empty;
            PublishTransportIds =
                CanonicalTransportIds(publishTransportIds);
            SubscribeTransportId = subscribeTransportId;
            Reliability = reliability ?? "inherit";
            Durability = durability ?? "inherit";
            History = history ?? "inherit";
            Depth = depth;
            GeneratesWebSocketCodec = generatesWebSocketCodec;
            ProviderData = providerData;
            IsStream = isStream;
            TypeShape = typeShape;
            ProtobufMetadata =
                protobufMetadata
                ?? (protobufFieldNumber != 0
                    || string.Equals(
                        Encoding,
                        TerunGenerationDescriptorConstants
                            .ProtobufEncoding,
                        StringComparison.Ordinal)
                    || string.Equals(
                        Encoding,
                        TerunGenerationDescriptorConstants
                            .InheritEncoding,
                        StringComparison.Ordinal)
                        ? TerunProtobufMetadata.FromTypeShape(
                            typeShape,
                            protobufFieldNumber)
                        : null);
            NamedArgumentPresence =
                namedArgumentPresence
                ?? InferNamedArgumentPresence(
                    hz,
                    tolerance,
                    onlyIf,
                    schemaName,
                    policy,
                    mode,
                    encoding,
                    protobufFieldNumber,
                    publishTransportIds,
                    subscribeTransportId,
                    reliability,
                    durability,
                    history,
                    depth);
            DeclaredHz = hz;
            HasExplicitHz =
                HasNamedArgument(TerunNamedArgumentPresence.Hz);
            HasNonFiniteHz = IsNonFinite(hz);
            Hz = NormalizeHz(hz);
            Policy = policy;
            PolicyName = PolicyToName(policy);
            DeclaredTolerance = tolerance;
            HasExplicitTolerance =
                HasNamedArgument(TerunNamedArgumentPresence.Tolerance);
            HasNonFiniteTolerance = IsNonFinite(tolerance);
            Tolerance = NormalizeNonNegative(tolerance);
            Mode = mode;
            FlowName = FlowToName(mode);
            HostKind = hostKind ?? string.Empty;
            RawMemberOrder = rawMemberOrder;
            ConditionalSymbols = conditionalSymbols ?? string.Empty;
            OnlyIf = onlyIf ?? string.Empty;
            HasExplicitOnlyIf =
                HasNamedArgument(TerunNamedArgumentPresence.OnlyIf);
            ConditionMemberKind = NormalizeConditionMemberKind(
                conditionMemberKind,
                OnlyIf,
                HasExplicitOnlyIf);
            IsAggregateMember = isAggregateMember;
            JsonFieldName = string.IsNullOrWhiteSpace(jsonFieldName)
                ? DefaultJsonFieldName(MemberName)
                : jsonFieldName;
            CanonicalType = string.IsNullOrEmpty(canonicalType)
                ? TerunCanonicalTypeNormalizer.NormalizeTypeName(
                    SelectCanonicalSourceType())
                : TerunCanonicalTypeNormalizer.NormalizeTypeName(
                    canonicalType);
            NormalizedSchedule =
                normalizedSchedule
                ?? new TerunNormalizedScheduleTuple(
                    Policy,
                    HasExplicitHz,
                    Hz,
                    Tolerance,
                    OnlyIf,
                    ConditionMemberKind);
            EncodingVariants = CopyEncodingVariants(
                encodingVariants
                ?? DefaultEncodingVariants(Encoding, Mode));
        }

        internal TerunGenerationMember
            WithMessagePackVariantAvailability(
                bool invalidPublishSchedule,
                bool invalidSubscribeTopology,
                bool invalidSubscribeSchedule,
                bool invalidPublishShape,
                bool invalidSubscribeShape)
        {
            var changed = false;
            var values =
                new List<TerunEncodingVariantAvailability>(
                    EncodingVariants.Count);
            foreach (var variant in EncodingVariants)
            {
                if (!string.Equals(
                        variant.Encoding,
                        TerunGenerationDescriptorConstants
                            .MessagePackEncoding,
                        StringComparison.Ordinal))
                {
                    values.Add(variant);
                    continue;
                }

                var publishAvailable =
                    variant.PublishAvailable
                    && !invalidPublishSchedule
                    && !invalidPublishShape;
                var subscribeAvailable =
                    variant.SubscribeAvailable
                    && !invalidSubscribeTopology
                    && !invalidSubscribeSchedule
                    && !invalidSubscribeShape;
                var publishId =
                    variant.PublishUnavailableDiagnosticId;
                var publishReason =
                    variant.PublishUnavailableReason;
                if (variant.PublishAvailable && invalidPublishShape)
                {
                    publishId = "TERUN616";
                    publishReason =
                        "MessagePack Publish requires a supported bounded readable type shape.";
                }
                else if (
                    variant.PublishAvailable
                    && invalidPublishSchedule)
                {
                    publishId = "TERUN619";
                    publishReason =
                        "MessagePack members in one direction must share one normalized schedule.";
                }

                var subscribeId =
                    variant.SubscribeUnavailableDiagnosticId;
                var subscribeReason =
                    variant.SubscribeUnavailableReason;
                if (variant.SubscribeAvailable && invalidSubscribeShape)
                {
                    subscribeId = "TERUN616";
                    subscribeReason =
                        "MessagePack Subscribe requires a constructible DTO with writable members.";
                }
                else if (
                    variant.SubscribeAvailable
                    && invalidSubscribeTopology)
                {
                    subscribeId = "TERUN618";
                    subscribeReason =
                        "MessagePack subscribe topics must contain only ordinary members or exactly one stream.";
                }
                else if (
                    variant.SubscribeAvailable
                    && invalidSubscribeSchedule)
                {
                    subscribeId = "TERUN619";
                    subscribeReason =
                        "MessagePack members in one direction must share one normalized schedule.";
                }

                changed |=
                    publishAvailable != variant.PublishAvailable
                    || subscribeAvailable != variant.SubscribeAvailable
                    || !string.Equals(
                        publishId,
                        variant.PublishUnavailableDiagnosticId,
                        StringComparison.Ordinal)
                    || !string.Equals(
                        subscribeId,
                        variant.SubscribeUnavailableDiagnosticId,
                        StringComparison.Ordinal);
                values.Add(
                    new TerunEncodingVariantAvailability(
                        variant.Encoding,
                        publishAvailable,
                        subscribeAvailable,
                        publishUnavailableDiagnosticId: publishId,
                        publishUnavailableReason: publishReason,
                        subscribeUnavailableDiagnosticId: subscribeId,
                        subscribeUnavailableReason: subscribeReason));
            }

            if (!changed)
                return this;

            return new TerunGenerationMember(
                Namespace,
                ClassName,
                MemberName,
                MemberKind,
                RawObservedTypeName,
                EmissionTypeName,
                CanonicalType,
                IsValueType,
                IsArray,
                ElementTypeName,
                Topic,
                DeclaredHz,
                SchemaName,
                Policy,
                DeclaredTolerance,
                HostKind,
                RawMemberOrder,
                ConditionalSymbols,
                OnlyIf,
                IsAggregateMember,
                JsonFieldName,
                Mode,
                Encoding,
                ProtobufMetadata?.FieldNumber ?? 0,
                TypeShape,
                GeneratesWebSocketCodec,
                NamedArgumentPresence,
                ConditionMemberKind,
                IsStream,
                values.AsReadOnly(),
                NormalizedSchedule,
                ProtobufMetadata,
                PublishTransportIds,
                SubscribeTransportId,
                Reliability,
                Durability,
                History,
                Depth,
                ProviderData);
        }

        public bool HasNamedArgument(
            TerunNamedArgumentPresence argument)
            => (NamedArgumentPresence & argument) == argument;

#if !TERUN_PROVIDER_ANALYZER
        public FoxgloveSourceEmitter.TopicMember ToTopicMember()
            => new FoxgloveSourceEmitter.TopicMember(
                MemberName,
                EmissionTypeName,
                Topic,
                Hz,
                SchemaName,
                Policy,
                Tolerance,
                OnlyIf,
                IsAggregateMember,
                JsonFieldName,
                Mode,
                CanonicalType,
                Encoding,
                protobufFieldNumber: ProtobufMetadata?.FieldNumber ?? 0,
                typeShape: TypeShape,
                generatesWebSocketCodec: GeneratesWebSocketCodec,
                hasExplicitHz: HasExplicitHz,
                conditionMemberKind: ConditionMemberKind,
                namedArgumentPresence: NamedArgumentPresence,
                isStream: IsStream,
                protobufMetadata: ProtobufMetadata,
                publishTransportIds: PublishTransportIds,
                subscribeTransportId: SubscribeTransportId,
                reliability: Reliability,
                durability: Durability,
                history: History,
                depth: Depth,
                providerData: ProviderData);
#endif

        public static string DeclaredEncodingToText(int value)
        {
            switch (value)
            {
                case 0:
                    return TerunGenerationDescriptorConstants
                        .InheritEncoding;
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
                    return "invalid:" + value;
            }
        }

        public static string DeclaredReliabilityToText(int value)
            => DeclaredDeliveryAxisToText(
                value,
                "reliable",
                "best-effort");

        public static string DeclaredDurabilityToText(int value)
            => DeclaredDeliveryAxisToText(
                value,
                "volatile",
                "transient-local");

        public static string DeclaredHistoryToText(int value)
            => DeclaredDeliveryAxisToText(
                value,
                "keep-last",
                "keep-all");

        public static string FlowToName(int value)
        {
            switch (value)
            {
                case 1:
                    return "Publish";
                case 2:
                    return "Subscribe";
                case 3:
                    return "PublishAndSubscribe";
                default:
                    return "Invalid";
            }
        }

        public static string ConditionMemberKindToName(
            TerunConditionMemberKind value)
            => value.ToString();

        public static string ExplicitArgumentsToText(
            TerunNamedArgumentPresence presence)
        {
            var names = new List<string>();
            AppendPresenceName(
                names,
                presence,
                TerunNamedArgumentPresence.Hz,
                "Hz");
            AppendPresenceName(
                names,
                presence,
                TerunNamedArgumentPresence.Tolerance,
                "Tolerance");
            AppendPresenceName(
                names,
                presence,
                TerunNamedArgumentPresence.OnlyIf,
                "OnlyIf");
            AppendPresenceName(
                names,
                presence,
                TerunNamedArgumentPresence.SchemaName,
                "SchemaName");
            AppendPresenceName(
                names,
                presence,
                TerunNamedArgumentPresence.Policy,
                "Policy");
            AppendPresenceName(
                names,
                presence,
                TerunNamedArgumentPresence.Mode,
                "Mode");
            AppendPresenceName(
                names,
                presence,
                TerunNamedArgumentPresence.Encoding,
                "Encoding");
            AppendPresenceName(
                names,
                presence,
                TerunNamedArgumentPresence.ProtobufFieldNumber,
                "ProtobufFieldNumber");
            AppendPresenceName(
                names,
                presence,
                TerunNamedArgumentPresence.Reliability,
                "Reliability");
            AppendPresenceName(
                names,
                presence,
                TerunNamedArgumentPresence.Durability,
                "Durability");
            AppendPresenceName(
                names,
                presence,
                TerunNamedArgumentPresence.History,
                "History");
            AppendPresenceName(
                names,
                presence,
                TerunNamedArgumentPresence.Depth,
                "Depth");
            AppendPresenceName(
                names,
                presence,
                TerunNamedArgumentPresence.PublishTransportIds,
                "PublishTransportIds");
            AppendPresenceName(
                names,
                presence,
                TerunNamedArgumentPresence.SubscribeTransportId,
                "SubscribeTransportId");
            return string.Join(",", names);
        }

        private static string DeclaredDeliveryAxisToText(
            int value,
            string first,
            string second)
        {
            switch (value)
            {
                case 0:
                    return "inherit";
                case 1:
                    return first;
                case 2:
                    return second;
                case 3:
                    return "system-default";
                default:
                    return "invalid:" + value;
            }
        }

        private static string PolicyToName(int policy)
        {
            switch (policy)
            {
                case 1:
                    return "FixedRate";
                case 2:
                    return "Change";
                case 4:
                    return "Trigger";
                default:
                    return "Invalid";
            }
        }

        private static IReadOnlyList<TerunEncodingVariantAvailability>
            DefaultEncodingVariants(string encoding, int mode)
        {
            var publish = mode == 1 || mode == 3;
            var subscribe = mode == 2 || mode == 3;
            var values =
                new List<TerunEncodingVariantAvailability>();
            if (string.Equals(
                    encoding,
                    TerunGenerationDescriptorConstants.InheritEncoding,
                    StringComparison.Ordinal))
            {
                values.Add(
                    new TerunEncodingVariantAvailability(
                        TerunGenerationDescriptorConstants.JsonEncoding,
                        publish,
                        subscribe));
                values.Add(
                    new TerunEncodingVariantAvailability(
                        TerunGenerationDescriptorConstants
                            .ProtobufEncoding,
                        publish,
                        subscribe));
                values.Add(
                    new TerunEncodingVariantAvailability(
                        TerunGenerationDescriptorConstants
                            .MessagePackEncoding,
                        publish,
                        subscribe));
            }
            else
            {
                values.Add(
                    new TerunEncodingVariantAvailability(
                        encoding,
                        publish,
                        subscribe));
            }

            return values.AsReadOnly();
        }

        private static IReadOnlyList<TerunEncodingVariantAvailability>
            CopyEncodingVariants(
                IReadOnlyList<TerunEncodingVariantAvailability> values)
            => new List<TerunEncodingVariantAvailability>(
                values
                ?? Array.Empty<TerunEncodingVariantAvailability>())
                .AsReadOnly();

        private string SelectCanonicalSourceType()
            => IsArray && !string.IsNullOrEmpty(ElementTypeName)
                ? ElementTypeName
                : EmissionTypeName;

        private static string DefaultJsonFieldName(string memberName)
        {
            var name =
                memberName != null
                && memberName.StartsWith(
                    "@",
                    StringComparison.Ordinal)
                    ? memberName.Substring(1)
                    : memberName ?? string.Empty;
            return name.TrimStart('_');
        }

        private static string NormalizeMemberKind(string value)
        {
            var kind = (value ?? string.Empty).Trim();
            if (string.Equals(
                    kind,
                    "field",
                    StringComparison.OrdinalIgnoreCase))
                return "field";
            if (string.Equals(
                    kind,
                    "property",
                    StringComparison.OrdinalIgnoreCase))
                return "property";
            return kind;
        }

        private static TerunConditionMemberKind
            NormalizeConditionMemberKind(
                TerunConditionMemberKind value,
                string onlyIf,
                bool hasExplicitOnlyIf)
        {
            if (!hasExplicitOnlyIf
                || string.IsNullOrWhiteSpace(onlyIf))
                return TerunConditionMemberKind.None;
            return value == TerunConditionMemberKind.None
                ? TerunConditionMemberKind.Unresolved
                : value;
        }

        private static float NormalizeHz(float value)
            => !IsNonFinite(value) && value > 0f ? value : 10f;

        private static float NormalizeNonNegative(float value)
            => IsNonFinite(value) || value <= 0f ? 0f : value;

        private static bool IsNonFinite(float value)
            => float.IsNaN(value) || float.IsInfinity(value);

        private static IReadOnlyList<string> CanonicalTransportIds(
            IReadOnlyList<string> values)
        {
            if (values == null)
                return null;
            return values
                .Select(value => value ?? string.Empty)
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToList()
                .AsReadOnly();
        }

        private static TerunNamedArgumentPresence
            InferNamedArgumentPresence(
                float hz,
                float tolerance,
                string onlyIf,
                string schemaName,
                int policy,
                int mode,
                string encoding,
                int protobufFieldNumber,
                IReadOnlyList<string> publishTransportIds,
                string subscribeTransportId,
                string reliability,
                string durability,
                string history,
                int depth)
        {
            var presence = TerunNamedArgumentPresence.None;
            if (hz != -1f)
                presence |= TerunNamedArgumentPresence.Hz;
            if (tolerance != 0f)
                presence |= TerunNamedArgumentPresence.Tolerance;
            if (!string.IsNullOrEmpty(onlyIf))
                presence |= TerunNamedArgumentPresence.OnlyIf;
            if (!string.IsNullOrEmpty(schemaName))
                presence |= TerunNamedArgumentPresence.SchemaName;
            if (policy != 1)
                presence |= TerunNamedArgumentPresence.Policy;
            if (mode != 1)
                presence |= TerunNamedArgumentPresence.Mode;
            if (!string.Equals(
                    encoding,
                    TerunGenerationDescriptorConstants.InheritEncoding,
                    StringComparison.Ordinal))
                presence |= TerunNamedArgumentPresence.Encoding;
            if (protobufFieldNumber != 0)
                presence |=
                    TerunNamedArgumentPresence.ProtobufFieldNumber;
            if (publishTransportIds != null)
                presence |=
                    TerunNamedArgumentPresence.PublishTransportIds;
            if (subscribeTransportId != null)
                presence |=
                    TerunNamedArgumentPresence.SubscribeTransportId;
            if (!string.Equals(
                    reliability,
                    "inherit",
                    StringComparison.Ordinal))
                presence |= TerunNamedArgumentPresence.Reliability;
            if (!string.Equals(
                    durability,
                    "inherit",
                    StringComparison.Ordinal))
                presence |= TerunNamedArgumentPresence.Durability;
            if (!string.Equals(
                    history,
                    "inherit",
                    StringComparison.Ordinal))
                presence |= TerunNamedArgumentPresence.History;
            if (depth != 0)
                presence |= TerunNamedArgumentPresence.Depth;
            return presence;
        }

        private static void AppendPresenceName(
            ICollection<string> names,
            TerunNamedArgumentPresence presence,
            TerunNamedArgumentPresence flag,
            string name)
        {
            if ((presence & flag) == flag)
                names.Add(name);
        }
    }
}
