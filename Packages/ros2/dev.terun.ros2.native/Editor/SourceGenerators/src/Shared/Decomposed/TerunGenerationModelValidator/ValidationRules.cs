// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Shared/TerunDescriptor
// Purpose: Host-independent validation for the Provider-neutral Terun model.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Unity.FoxgloveSDK.Editor
{
    public static partial class TerunGenerationModelValidator
    {
        private const string InvalidEncodingId = "TERUN602";
        private const string InvalidFieldNumberId = "TERUN603";
        private const string MixedEncodingId = "TERUN604";
        private const string DuplicateFieldNumberId = "TERUN605";
        private const string TriggerRateConflictId = "TERUN609";
        private const string UnsupportedMessagePackShapeId = "TERUN616";
        private const string MessagePackFieldNumberId = "TERUN617";
        private const string MessagePackInboundTopologyId = "TERUN618";
        private const string MessagePackScheduleId = "TERUN619";
        private const string InvalidTransportSelectionId = "TERUN620";
        private const string InvalidDirectionalTransportId = "TERUN621";
        private const string InvalidDeliveryPolicyId = "TERUN622";
        private const string InvalidStreamId = "TERUN215";

        private static readonly string[] UnityNativeContainerPrefixes =
        {
            "NativeArray<",
            "NativeList<",
            "NativeHashMap<",
            "NativeMultiHashMap<",
            "NativeParallelHashMap<",
            "NativeParallelMultiHashMap<",
            "NativeSlice<",
            "NativeQueue<",
            "NativeReference<",
            "NativeText<",
            "Unity.Collections.NativeArray<",
            "Unity.Collections.NativeList<",
            "Unity.Collections.NativeHashMap<",
            "Unity.Collections.NativeMultiHashMap<",
            "Unity.Collections.NativeParallelHashMap<",
            "Unity.Collections.NativeParallelMultiHashMap<",
            "Unity.Collections.NativeSlice<",
            "Unity.Collections.NativeQueue<",
            "Unity.Collections.NativeReference<",
            "Unity.Collections.NativeText<"
        };

        public static IReadOnlyList<TerunGenerationDiagnostic> Validate(
            TerunGenerationModel model)
        {
            var diagnostics = new List<TerunGenerationDiagnostic>();
            foreach (var type in model?.Types
                                 ?? Array.Empty<TerunGenerationType>())
            {
                if (type.DeclaringType.IndexOf('<') >= 0
                    || type.DeclaringType.IndexOf('`') >= 0)
                {
                    diagnostics.Add(
                        TerunGenerationDiagnostic.Warning(
                            "TERUN007",
                            type.DeclaringType,
                            string.Empty,
                            "Generic Terun declaring types may be unsafe for generated contract governance."));
                }

                foreach (var member in type.Members)
                    ValidateMember(member, diagnostics);

                foreach (var streamGroup in type.Members
                             .Where(member => member.IsStream)
                             .GroupBy(
                                 member => member.MemberName,
                                 StringComparer.Ordinal)
                             .Where(group => group.Count() != 1))
                {
                    var first = streamGroup.First();
                    AddError(
                        diagnostics,
                        InvalidStreamId,
                        first,
                        "TerunStream<T> fields require exactly one Terun declaration.");
                }

                ValidateTopicGroups(type, diagnostics);
            }

            return diagnostics;
        }

        private static void ValidateMember(
            TerunGenerationMember member,
            ICollection<TerunGenerationDiagnostic> diagnostics)
        {
            if (member == null)
                return;

            if (string.IsNullOrWhiteSpace(member.ClassName))
                AddError(diagnostics, "TERUN011", member, "Terun declaring class name is required.");
            if (string.IsNullOrWhiteSpace(member.MemberName))
                AddError(diagnostics, "TERUN012", member, "Terun member name is required.");
            if (string.IsNullOrWhiteSpace(member.Topic))
                AddError(diagnostics, "TERUN008", member, "Terun topic is required.");
            else if (!member.Topic.StartsWith("/", StringComparison.Ordinal))
                AddError(diagnostics, "TERUN008", member, "Terun topic must be absolute and start with '/'.");
            if (member.Policy != 1 && member.Policy != 2 && member.Policy != 4)
                AddError(diagnostics, "TERUN013", member, "Terun Policy must be FixedRate, Change, or Trigger.");
            if (member.Mode < 1 || member.Mode > 3)
                AddError(diagnostics, "TERUN600", member, "Terun Mode must be Publish, Subscribe, or PublishAndSubscribe.");
            if (!IsKnownMemberKind(member.MemberKind))
                AddError(diagnostics, "TERUN014", member, "Terun member kind must be 'field' or 'property'.");

            if (member.Policy == 4 && member.HasExplicitHz)
                AddError(diagnostics, TriggerRateConflictId, member, "Terun Trigger cannot be combined with an explicit Hz.");

            ValidateCondition(member, diagnostics);
            ValidateStream(member, diagnostics);
            ValidateTransportSelection(member, diagnostics);
            ValidateDeliveryPolicy(member, diagnostics);
            ValidateEncoding(member, diagnostics);
            ValidateTypeShape(member, diagnostics);

            if (member.HasNonFiniteHz)
            {
                diagnostics.Add(
                    TerunGenerationDiagnostic.Warning(
                        "TERUN009",
                        Target(member),
                        member.MemberName,
                        "Hz must be finite; use Trigger or a positive finite cadence."));
            }
            if (member.HasNonFiniteTolerance)
            {
                diagnostics.Add(
                    TerunGenerationDiagnostic.Warning(
                        "TERUN009",
                        Target(member),
                        member.MemberName,
                        "Tolerance must be finite; non-finite policy values are not emitted into Terun descriptor evidence."));
            }

            if (member.Mode == 2 && !LooksLikeInputPort(member.MemberName))
            {
                diagnostics.Add(
                    TerunGenerationDiagnostic.Warning(
                        "TERUN202",
                        Target(member),
                        member.MemberName,
                        "Subscribe members should use an input-port name such as _incoming, _input, _requested, _command, or _remote."));
            }
        }

        private static void ValidateCondition(
            TerunGenerationMember member,
            ICollection<TerunGenerationDiagnostic> diagnostics)
        {
            if (!member.HasExplicitOnlyIf)
                return;

            if (string.IsNullOrWhiteSpace(member.OnlyIf)
                || IsInvalidConditionName(member.OnlyIf)
                || member.ConditionMemberKind
                == TerunConditionMemberKind.Missing)
            {
                AddError(
                    diagnostics,
                    "TERUN015",
                    member,
                    "Terun OnlyIf condition member name is invalid or missing.");
            }
            else if (member.ConditionMemberKind
                     == TerunConditionMemberKind.Invalid)
            {
                AddError(
                    diagnostics,
                    "TERUN016",
                    member,
                    "Terun OnlyIf must name a bool field, bool property, or zero-argument bool method.");
            }
        }

        private static void ValidateStream(
            TerunGenerationMember member,
            ICollection<TerunGenerationDiagnostic> diagnostics)
        {
            const TerunNamedArgumentPresence forbidden =
                TerunNamedArgumentPresence.PublishTransportIds
                | TerunNamedArgumentPresence.Policy
                | TerunNamedArgumentPresence.Hz
                | TerunNamedArgumentPresence.Tolerance
                | TerunNamedArgumentPresence.OnlyIf;
            if (member.IsStream
                && (member.Mode != 2
                    || !string.Equals(
                        member.MemberKind,
                        "field",
                        StringComparison.Ordinal)
                    || member.IsAggregateMember
                    || (member.NamedArgumentPresence & forbidden) != 0))
            {
                AddError(
                    diagnostics,
                    InvalidStreamId,
                    member,
                    "TerunStream<T> must be a Subscribe field without ordinary scheduling or publish-transport arguments.");
            }
        }

        private static void ValidateTransportSelection(
            TerunGenerationMember member,
            ICollection<TerunGenerationDiagnostic> diagnostics)
        {
            var publishes = member.Mode == 1 || member.Mode == 3;
            var subscribes = member.Mode == 2 || member.Mode == 3;
            var explicitPublish = member.HasNamedArgument(
                TerunNamedArgumentPresence.PublishTransportIds);
            var explicitSubscribe = member.HasNamedArgument(
                TerunNamedArgumentPresence.SubscribeTransportId);

            if (explicitPublish && !publishes)
            {
                AddError(
                    diagnostics,
                    InvalidDirectionalTransportId,
                    member,
                    "PublishTransportIds is valid only for Publish or PublishAndSubscribe.");
            }
            if (explicitSubscribe && !subscribes)
            {
                AddError(
                    diagnostics,
                    InvalidDirectionalTransportId,
                    member,
                    "SubscribeTransportId is valid only for Subscribe or PublishAndSubscribe.");
            }

            if (explicitPublish
                && (member.PublishTransportIds == null
                    || member.PublishTransportIds.Count == 0
                    || member.PublishTransportIds.Any(
                        string.IsNullOrWhiteSpace)
                    || member.PublishTransportIds.Distinct(
                            StringComparer.Ordinal)
                        .Count()
                       != member.PublishTransportIds.Count))
            {
                AddError(
                    diagnostics,
                    InvalidTransportSelectionId,
                    member,
                    "PublishTransportIds must be a non-empty set of unique non-blank Provider IDs.");
            }

            if (explicitSubscribe
                && string.IsNullOrWhiteSpace(
                    member.SubscribeTransportId))
            {
                AddError(
                    diagnostics,
                    InvalidTransportSelectionId,
                    member,
                    "SubscribeTransportId must be one non-blank Provider ID.");
            }

            if (member.PublishTransportIds != null)
            {
                foreach (var id in member.PublishTransportIds)
                    ValidateTransportId(id, member, diagnostics);
            }
            if (!string.IsNullOrWhiteSpace(member.SubscribeTransportId))
            {
                ValidateTransportId(
                    member.SubscribeTransportId,
                    member,
                    diagnostics);
            }
        }

        private static void ValidateTransportId(
            string id,
            TerunGenerationMember member,
            ICollection<TerunGenerationDiagnostic> diagnostics)
        {
            if (!IsCanonicalTransportId(id))
            {
                AddError(
                    diagnostics,
                    InvalidTransportSelectionId,
                    member,
                    "Terun Provider IDs must use canonical dotted lowercase identifiers.");
            }
        }

        private static bool IsCanonicalTransportId(string value)
        {
            if (string.IsNullOrWhiteSpace(value)
                || value.Length > 128
                || !string.Equals(
                    value,
                    value.Trim(),
                    StringComparison.Ordinal))
            {
                return false;
            }

            var segmentCount = 1;
            var segmentLength = 0;
            var previous = '\0';
            for (var index = 0; index < value.Length; index++)
            {
                var current = value[index];
                if (current == '.')
                {
                    if (segmentLength == 0 || previous == '-')
                        return false;
                    segmentCount++;
                    segmentLength = 0;
                    previous = current;
                    continue;
                }

                var valid =
                    current >= 'a' && current <= 'z'
                    || current >= '0' && current <= '9'
                    || current == '-';
                if (!valid
                    || (segmentLength == 0 && current == '-'))
                {
                    return false;
                }

                segmentLength++;
                previous = current;
            }

            return segmentCount >= 2
                   && segmentLength > 0
                   && previous != '-';
        }

        private static void ValidateDeliveryPolicy(
            TerunGenerationMember member,
            ICollection<TerunGenerationDiagnostic> diagnostics)
        {
            var hasReliability = member.HasNamedArgument(
                TerunNamedArgumentPresence.Reliability);
            var hasDurability = member.HasNamedArgument(
                TerunNamedArgumentPresence.Durability);
            var hasHistory = member.HasNamedArgument(
                TerunNamedArgumentPresence.History);
            var hasDepth = member.HasNamedArgument(
                TerunNamedArgumentPresence.Depth);
            if (!KnownAxis(
                    member.Reliability,
                    hasReliability,
                    "reliable",
                    "best-effort")
                || !KnownAxis(
                    member.Durability,
                    hasDurability,
                    "volatile",
                    "transient-local")
                || !KnownAxis(
                    member.History,
                    hasHistory,
                    "keep-last",
                    "keep-all")
                || (hasDepth && member.Depth <= 0)
                || (hasDepth
                    && hasHistory
                    && !string.Equals(
                        member.History,
                        "keep-last",
                        StringComparison.Ordinal)))
            {
                AddError(
                    diagnostics,
                    InvalidDeliveryPolicyId,
                    member,
                    "Terun delivery policy contains an invalid axis or depth.");
            }
        }

        private static bool KnownAxis(
            string value,
            bool isExplicit,
            string first,
            string second)
            => isExplicit
                ? string.Equals(value, "provider-default", StringComparison.Ordinal)
                  || string.Equals(value, first, StringComparison.Ordinal)
                  || string.Equals(value, second, StringComparison.Ordinal)
                  || string.Equals(value, "system-default", StringComparison.Ordinal)
                : string.Equals(value, "inherit", StringComparison.Ordinal);

        private static void ValidateEncoding(
            TerunGenerationMember member,
            ICollection<TerunGenerationDiagnostic> diagnostics)
        {
            var explicitEncoding = member.HasNamedArgument(
                TerunNamedArgumentPresence.Encoding);
            if (explicitEncoding
                ? !string.Equals(member.Encoding, "protobuf", StringComparison.Ordinal)
                  && !string.Equals(member.Encoding, "json", StringComparison.Ordinal)
                  && !string.Equals(member.Encoding, "msgpack", StringComparison.Ordinal)
                : !string.Equals(member.Encoding, "inherit", StringComparison.Ordinal))
            {
                AddError(
                    diagnostics,
                    InvalidEncodingId,
                    member,
                    "Terun Encoding must be omitted, Protobuf, JSON, or MessagePack.");
            }

            if (explicitEncoding && !CanEncodingReachWebSocket(member))
            {
                AddError(
                    diagnostics,
                    InvalidDirectionalTransportId,
                    member,
                    "Terun Encoding applies only to the foxglove.websocket Provider.");
            }

            var fieldNumber = member.ProtobufMetadata?.FieldNumber ?? 0;
            if (explicitEncoding
                && string.Equals(
                    member.Encoding,
                    "msgpack",
                    StringComparison.Ordinal)
                && fieldNumber != 0)
            {
                AddError(
                    diagnostics,
                    MessagePackFieldNumberId,
                    member,
                    "Terun ProtobufFieldNumber is Protobuf-only metadata and cannot be combined with MessagePack.");
            }
            else if (fieldNumber != 0)
            {
                try
                {
                    TerunProtobufFieldNumber.Resolve(
                        Target(member),
                        fieldNumber);
                }
                catch (ArgumentOutOfRangeException)
                {
                    AddError(
                        diagnostics,
                        InvalidFieldNumberId,
                        member,
                        "Terun ProtobufFieldNumber must be legal and outside the reserved range.");
                }
            }
        }

        private static bool CanEncodingReachWebSocket(
            TerunGenerationMember member)
        {
            var publishes = member.Mode == 1 || member.Mode == 3;
            var subscribes = member.Mode == 2 || member.Mode == 3;
            var publish = publishes
                          && (!member.HasNamedArgument(
                                  TerunNamedArgumentPresence.PublishTransportIds)
                              || member.PublishTransportIds.Contains(
                                  TerunGenerationDescriptorConstants
                                      .FoxgloveWebSocketTransportId,
                                  StringComparer.Ordinal));
            var subscribe = subscribes
                            && (!member.HasNamedArgument(
                                    TerunNamedArgumentPresence.SubscribeTransportId)
                                || string.Equals(
                                    member.SubscribeTransportId,
                                    TerunGenerationDescriptorConstants
                                        .FoxgloveWebSocketTransportId,
                                    StringComparison.Ordinal));
            return publish || subscribe;
        }

        private static void ValidateTypeShape(
            TerunGenerationMember member,
            ICollection<TerunGenerationDiagnostic> diagnostics)
        {
            if (!member.GeneratesWebSocketCodec)
                return;

            var explicitMessagePack =
                member.HasNamedArgument(
                    TerunNamedArgumentPresence.Encoding)
                && string.Equals(
                    member.Encoding,
                    "msgpack",
                    StringComparison.Ordinal);
            if (explicitMessagePack
                && (((member.Mode == 1 || member.Mode == 3)
                     && !TerunMessagePackTypeShapeRules
                         .IsPublishSupported(
                             member.TypeShape,
                             member.CanonicalType))
                    || ((member.Mode == 2 || member.Mode == 3)
                        && !TerunMessagePackTypeShapeRules
                            .IsSubscribeSupported(
                                member.TypeShape,
                                member.CanonicalType))))
            {
                AddError(
                    diagnostics,
                    UnsupportedMessagePackShapeId,
                    member,
                    "Terun typed MessagePack requires a bounded readable shape; Subscribe additionally requires constructible writable objects.");
            }

            if (!TerunCanonicalTypeNormalizer.IsKnownCanonicalType(
                    member.CanonicalType)
                && (member.TypeShape == null
                    || (!string.Equals(
                            member.Encoding,
                            TerunGenerationDescriptorConstants
                                .ProtobufEncoding,
                            StringComparison.Ordinal)
                        && member.TypeShape.Kind
                        != TerunTypeShapeKind.Object
                        && member.TypeShape.Kind
                        != TerunTypeShapeKind.Enum
                        && member.TypeShape.Kind
                        != TerunTypeShapeKind.Collection)))
            {
                var raw = member.RawObservedTypeName
                          ?? string.Empty;
                var message = string.IsNullOrWhiteSpace(raw)
                    ? "Terun member has an empty type; the generator host produced no observed type name."
                    : IsUnityNativeContainerTypeName(raw)
                        ? "Terun member type '" + raw
                          + "' is a Unity native container and is not supported as a Terun field; use a managed type instead."
                        : "Terun member type '" + raw
                          + "' is not a canonical built-in contract type.";
                AddError(
                    diagnostics,
                    "TERUN006",
                    member,
                    message);
            }

            if (member.Mode != 1
                && (member.IsAggregateMember
                    || (member.IsArray
                        && !string.Equals(
                            member.Encoding,
                            TerunGenerationDescriptorConstants
                                .ProtobufEncoding,
                            StringComparison.Ordinal)
                        && !string.Equals(
                            member.Encoding,
                            TerunGenerationDescriptorConstants
                                .MessagePackEncoding,
                            StringComparison.Ordinal))))
            {
                AddError(
                    diagnostics,
                    "TERUN200",
                    member,
                    "Terun inbound collections require explicit Protobuf or MessagePack encoding; aggregate members remain unsupported.");
            }

            if (member.Mode != 1
                && member.TypeShape != null
                && !IsInboundAssignable(member.TypeShape))
            {
                AddError(
                    diagnostics,
                    "TERUN200",
                    member,
                    "Terun inbound object members must be writable fields or settable properties.");
            }

            if (member.IsAggregateMember
                && member.IsArray)
            {
                AddError(
                    diagnostics,
                    "TERUN020",
                    member,
                    "Terun aggregate array fields are not supported yet; publish a scalar aggregate field or keep the array as a field-level topic.");
            }

            if (IsUnsupportedGenericMember(member))
            {
                diagnostics.Add(
                    TerunGenerationDiagnostic.Warning(
                        "TERUN007",
                        Target(member),
                        member.MemberName,
                        "Generic Terun member type may be unsafe for IL2CPP contract governance."));
            }

            if (!string.Equals(
                    member.Encoding,
                    TerunGenerationDescriptorConstants
                        .MessagePackEncoding,
                    StringComparison.Ordinal)
                && (IsBinaryLike(member.RawObservedTypeName)
                    || IsBinaryLike(member.EmissionTypeName)
                    || IsBinaryLike(member.CanonicalType)
                    || (member.IsArray
                        && string.Equals(
                            member.CanonicalType,
                            "uint8",
                            StringComparison.Ordinal))))
            {
                diagnostics.Add(
                    TerunGenerationDiagnostic.Warning(
                        "TERUN010",
                        Target(member),
                        member.MemberName,
                        "Binary/blob values are not supported in the Terun contract path."));
            }

            if (IsUnityNativeContainerTypeName(
                    member.RawObservedTypeName))
            {
                AddError(
                    diagnostics,
                    "TERUN006",
                    member,
                    "Terun does not support native container members in generated wire contracts.");
            }
        }

    }
}
