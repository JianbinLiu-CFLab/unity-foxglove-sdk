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
        private static void ValidateTopicGroups(
            TerunGenerationType type,
            ICollection<TerunGenerationDiagnostic> diagnostics)
        {
            foreach (var group in type.Members
                         .Where(member => !string.IsNullOrEmpty(member.Topic))
                         .GroupBy(member => member.Topic, StringComparer.Ordinal))
            {
                var members = group.ToList();
                ValidateTopicAuthority(
                    group.Key,
                    members,
                    diagnostics);
                var schemaNames = members.Select(member => member.SchemaName)
                    .Select(schemaName => schemaName ?? string.Empty)
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
                var mixedAggregateTopic = members.Any(
                        member => member.IsAggregateMember)
                    && members.Any(
                        member => !member.IsAggregateMember);
                if (!mixedAggregateTopic && schemaNames.Count > 1)
                {
                    diagnostics.Add(
                        TerunGenerationDiagnostic.Error(
                            "TERUN002",
                            group.Key,
                            string.Empty,
                            "Topic members must either all omit SchemaName or all declare the same SchemaName."));
                }

                if (members.Select(member => member.Encoding)
                    .Distinct(StringComparer.Ordinal)
                    .Count() > 1)
                {
                    AddError(
                        diagnostics,
                        MixedEncodingId,
                        members[0],
                        "One topic cannot mix Encoding declarations.");
                }

                var fieldNumbers = members
                    .Select(
                        member => new
                        {
                            Member = member,
                            Number =
                                member.ProtobufMetadata?.FieldNumber ?? 0
                        })
                    .Where(value => value.Number != 0)
                    .GroupBy(value => value.Number)
                    .FirstOrDefault(grouping => grouping.Count() > 1);
                if (fieldNumbers != null)
                {
                    AddError(
                        diagnostics,
                        DuplicateFieldNumberId,
                        fieldNumbers.First().Member,
                        "Terun topic '" + group.Key
                        + "' has duplicate ProtobufFieldNumber "
                        + fieldNumbers.Key + ".");
                }

                if (mixedAggregateTopic)
                {
                    AddError(
                        diagnostics,
                        "TERUN019",
                        members[0],
                        "One topic cannot mix TerunMessage aggregate fields with field-level Terun members.");
                }

                ValidateDirectionalJsonNames(
                    group.Key,
                    "publish",
                    members.Where(
                        member => member.Mode == 1
                                  || member.Mode == 3),
                    diagnostics);
                ValidateDirectionalJsonNames(
                    group.Key,
                    "subscribe",
                    members.Where(
                        member => member.Mode == 2
                                  || member.Mode == 3),
                    diagnostics);

                var memberNameCollision = members
                    .GroupBy(
                        member => (member.MemberName
                                   ?? string.Empty)
                            .TrimStart('_'),
                        StringComparer.Ordinal)
                    .FirstOrDefault(grouping => grouping.Count() > 1);
                if (memberNameCollision != null)
                {
                    var first = memberNameCollision.First();
                    diagnostics.Add(
                        TerunGenerationDiagnostic.Warning(
                            "TERUN003",
                            Target(first),
                            first.MemberName,
                            "Terun member names collide after stripping leading underscores."));
                }

                if (members.Select(member => member.Policy)
                        .Distinct()
                        .Count()
                    > 1
                    || members.Select(member => member.Hz)
                        .Distinct()
                        .Count()
                    > 1
                    || members.Select(member => member.Tolerance)
                        .Distinct()
                        .Count()
                    > 1)
                {
                    var first = members[0];
                    diagnostics.Add(
                        TerunGenerationDiagnostic.Warning(
                            "TERUN005",
                            Target(first),
                            first.MemberName,
                            "Topic has mixed Policy, Hz, or Tolerance values."));
                }

                if (members.Select(member => member.OnlyIf)
                        .Distinct(StringComparer.Ordinal)
                        .Count()
                    > 1)
                {
                    AddError(
                        diagnostics,
                        "TERUN017",
                        members[0],
                        "One topic cannot mix OnlyIf values.");
                }

                var explicitlyMessagePack = members.Any(
                    member =>
                        member.HasNamedArgument(
                            TerunNamedArgumentPresence.Encoding)
                        && string.Equals(
                            member.Encoding,
                            "msgpack",
                            StringComparison.Ordinal));
                if (!explicitlyMessagePack)
                    continue;

                var subscribing = members
                    .Where(member => member.Mode == 2 || member.Mode == 3)
                    .ToList();
                var streamCount =
                    subscribing.Count(member => member.IsStream);
                if (streamCount > 1
                    || (streamCount > 0
                        && streamCount != subscribing.Count))
                {
                    AddError(
                        diagnostics,
                        MessagePackInboundTopologyId,
                        subscribing[0],
                        "MessagePack subscribe topics must contain ordinary members or exactly one stream.");
                }

                var publishing = members
                    .Where(member => member.Mode == 1 || member.Mode == 3)
                    .ToList();
                if (HasMixedSchedule(publishing)
                    || HasMixedSchedule(subscribing))
                {
                    AddError(
                        diagnostics,
                        MessagePackScheduleId,
                        publishing.FirstOrDefault() ?? subscribing[0],
                        "MessagePack members in one direction must share one normalized schedule.");
                }
            }
        }

        private static void ValidateTopicAuthority(
            string topic,
            IReadOnlyList<TerunGenerationMember> members,
            ICollection<TerunGenerationDiagnostic> diagnostics)
        {
            if (members == null || members.Count < 2)
                return;

            var publishing = members
                .Where(member => member.Mode == 1 || member.Mode == 3)
                .ToList();
            var subscribing = members
                .Where(member => member.Mode == 2 || member.Mode == 3)
                .ToList();

            if (HasDifferentPublishProviders(publishing))
            {
                AddError(
                    diagnostics,
                    InvalidDirectionalTransportId,
                    publishing[0],
                    "Terun topic '" + topic
                    + "' must use one publish Provider selection across all members.");
            }

            if (subscribing.Count > 1
                && subscribing.Skip(1).Any(
                    member => !string.Equals(
                        subscribing[0].SubscribeTransportId,
                        member.SubscribeTransportId,
                        StringComparison.Ordinal)))
            {
                AddError(
                    diagnostics,
                    InvalidDirectionalTransportId,
                    subscribing[0],
                    "Terun topic '" + topic
                    + "' must use one subscribe Provider selection across all members.");
            }

            var first = members[0];
            if (members.Skip(1).Any(
                    member => !string.Equals(
                                  first.Reliability,
                                  member.Reliability,
                                  StringComparison.Ordinal)
                              || !string.Equals(
                                  first.Durability,
                                  member.Durability,
                                  StringComparison.Ordinal)
                              || !string.Equals(
                                  first.History,
                                  member.History,
                                  StringComparison.Ordinal)
                              || first.Depth != member.Depth))
            {
                AddError(
                    diagnostics,
                    InvalidDeliveryPolicyId,
                    first,
                    "Terun topic '" + topic
                    + "' must use one delivery policy across all members.");
            }
        }

        private static bool HasDifferentPublishProviders(
            IReadOnlyList<TerunGenerationMember> publishing)
        {
            if (publishing == null || publishing.Count < 2)
                return false;

            var first = publishing[0].PublishTransportIds;
            return publishing.Skip(1).Any(
                member => !SequenceEqual(
                    first,
                    member.PublishTransportIds));
        }

        private static bool SequenceEqual(
            IReadOnlyList<string> left,
            IReadOnlyList<string> right)
        {
            if (ReferenceEquals(left, right))
                return true;
            if (left == null || right == null || left.Count != right.Count)
                return false;
            for (var index = 0; index < left.Count; index++)
            {
                if (!string.Equals(
                        left[index],
                        right[index],
                        StringComparison.Ordinal))
                    return false;
            }
            return true;
        }

        private static void ValidateDirectionalJsonNames(
            string topic,
            string direction,
            IEnumerable<TerunGenerationMember> members,
            ICollection<TerunGenerationDiagnostic> diagnostics)
        {
            var duplicateJsonName = members
                .GroupBy(
                    member => member.JsonFieldName,
                    StringComparer.Ordinal)
                .FirstOrDefault(names => names.Count() > 1);
            if (duplicateJsonName == null)
                return;

            var first = duplicateJsonName.First();
            diagnostics.Add(
                TerunGenerationDiagnostic.Error(
                    "TERUN022",
                    first.DeclaringType + "." + first.MemberName,
                    first.MemberName,
                    "Terun topic '"
                    + topic
                    + "' has duplicate "
                    + direction
                    + " JSON field name '"
                    + duplicateJsonName.Key
                    + "'."));
        }

        private static bool HasMixedSchedule(
            IReadOnlyList<TerunGenerationMember> members)
        {
            if (members.Count < 2)
                return false;
            var first = members[0].NormalizedSchedule;
            return members.Skip(1).Any(
                member => !Equals(first, member.NormalizedSchedule));
        }

        private static bool IsInboundAssignable(TerunTypeShape shape)
        {
            if (shape == null)
                return true;
            if (shape.Kind == TerunTypeShapeKind.Collection)
                return IsInboundAssignable(shape.ElementShape);
            return shape.Kind != TerunTypeShapeKind.Object
                   || shape.Fields.All(
                       field =>
                           field.CanAssign
                           && IsInboundAssignable(field.TypeShape));
        }

        private static bool IsInvalidConditionName(string name)
        {
            if (string.IsNullOrEmpty(name)
                || !IsIdentifierStart(name[0]))
                return true;
            for (var index = 1; index < name.Length; index++)
                if (!IsIdentifierPart(name[index]))
                    return true;
            return false;
        }

        private static bool IsIdentifierStart(char value)
            => value == '_' || char.IsLetter(value);

        private static bool IsIdentifierPart(char value)
            => value == '_' || char.IsLetterOrDigit(value);

        private static bool LooksLikeInputPort(string memberName)
        {
            var value =
                (memberName ?? string.Empty)
                .TrimStart('_')
                .ToLowerInvariant();
            return value.StartsWith("incoming", StringComparison.Ordinal)
                   || value.StartsWith("input", StringComparison.Ordinal)
                   || value.StartsWith("requested", StringComparison.Ordinal)
                   || value.StartsWith("command", StringComparison.Ordinal)
                   || value.StartsWith("remote", StringComparison.Ordinal);
        }

        private static bool IsKnownMemberKind(string memberKind)
            => string.Equals(memberKind, "field", StringComparison.Ordinal)
               || string.Equals(
                   memberKind,
                   "property",
                   StringComparison.Ordinal);

        private static bool IsUnsupportedGenericMember(
            TerunGenerationMember member)
        {
            if (IsSupportedNullableMember(member))
                return false;

            var looksGeneric =
                member.EmissionTypeName.IndexOf(
                    '<') >= 0
                || member.RawObservedTypeName.IndexOf(
                    '`') >= 0;
            if (!looksGeneric)
                return false;

            return !member.IsArray
                   || !TerunCanonicalTypeNormalizer
                       .IsKnownCanonicalType(
                           member.CanonicalType);
        }

        private static bool IsSupportedNullableMember(
            TerunGenerationMember member)
            => TerunCanonicalTypeNormalizer
                   .IsKnownCanonicalType(
                       member.CanonicalType)
               && (TerunCanonicalTypeNormalizer
                       .IsNullableType(
                           member.EmissionTypeName)
                   || TerunCanonicalTypeNormalizer
                       .IsNullableType(
                           member.RawObservedTypeName));

        private static bool IsBinaryLike(string typeName)
        {
            var name = TerunEmissionTypeNameFormatter
                .NormalizeCSharpTypeName(typeName);
            return name == "byte[]"
                   || name == "System.Byte[]"
                   || name == "uint8[]"
                   || name.IndexOf(
                       "System.IO.Stream",
                       StringComparison.Ordinal) >= 0
                   || name.IndexOf(
                       "Memory<byte>",
                       StringComparison.Ordinal) >= 0
                   || name.IndexOf(
                       "ReadOnlyMemory<byte>",
                       StringComparison.Ordinal) >= 0
                   || name.IndexOf(
                       "Span<byte>",
                       StringComparison.Ordinal) >= 0
                   || name.IndexOf(
                       "ReadOnlySpan<byte>",
                       StringComparison.Ordinal) >= 0;
        }

        private static bool IsUnityNativeContainerTypeName(
            string rawTypeName)
        {
            if (string.IsNullOrEmpty(rawTypeName))
                return false;
            return UnityNativeContainerPrefixes.Any(
                prefix => rawTypeName.StartsWith(
                    prefix,
                    StringComparison.Ordinal));
        }

        private static string Target(TerunGenerationMember member)
            => member.DeclaringType + "." + member.MemberName;

        private static void AddError(
            ICollection<TerunGenerationDiagnostic> diagnostics,
            string id,
            TerunGenerationMember member,
            string message)
            => diagnostics.Add(
                TerunGenerationDiagnostic.Error(
                    id,
                    Target(member),
                    member.MemberName,
                    message));
    }
}
