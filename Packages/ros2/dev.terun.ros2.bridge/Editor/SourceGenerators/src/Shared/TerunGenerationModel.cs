// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Shared/TerunDescriptor
// Purpose: Provider-neutral semantic model consumed by Terun source emission.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Unity.FoxgloveSDK.Editor
{
    [Flags]
    public enum TerunNamedArgumentPresence : long
    {
        None = 0,
        Hz = 1L << 0,
        Tolerance = 1L << 1,
        OnlyIf = 1L << 2,
        SchemaName = 1L << 3,
        Policy = 1L << 4,
        Mode = 1L << 5,
        Encoding = 1L << 6,
        ProtobufFieldNumber = 1L << 9,
        Reliability = 1L << 11,
        Durability = 1L << 12,
        History = 1L << 13,
        Depth = 1L << 14,
        PublishTransportIds = 1L << 15,
        SubscribeTransportId = 1L << 16
    }

    public enum TerunConditionMemberKind
    {
        None = 0,
        Field = 1,
        Property = 2,
        Method = 3,
        Missing = 4,
        Invalid = 5,
        Unresolved = 6
    }

    public sealed class TerunNormalizedScheduleTuple :
        IEquatable<TerunNormalizedScheduleTuple>
    {
        public TerunNormalizedScheduleTuple(
            int policy,
            bool hasExplicitHz,
            float hz,
            float tolerance,
            string onlyIf,
            TerunConditionMemberKind conditionMemberKind)
        {
            Policy = policy;
            HasExplicitHz = hasExplicitHz;
            Hz = hz > 0f && !float.IsNaN(hz) && !float.IsInfinity(hz)
                ? hz
                : 0f;
            Tolerance =
                tolerance > 0f
                && !float.IsNaN(tolerance)
                && !float.IsInfinity(tolerance)
                    ? tolerance
                    : 0f;
            OnlyIf = (onlyIf ?? string.Empty).Trim();
            ConditionMemberKind = conditionMemberKind;
        }

        public int Policy { get; }
        public bool HasExplicitHz { get; }
        public float Hz { get; }
        public float Tolerance { get; }
        public string OnlyIf { get; }
        public TerunConditionMemberKind ConditionMemberKind { get; }

        public bool Equals(TerunNormalizedScheduleTuple other)
            => other != null
               && Policy == other.Policy
               && HasExplicitHz == other.HasExplicitHz
               && Hz.Equals(other.Hz)
               && Tolerance.Equals(other.Tolerance)
               && string.Equals(OnlyIf, other.OnlyIf, StringComparison.Ordinal)
               && ConditionMemberKind == other.ConditionMemberKind;

        public override bool Equals(object obj)
            => Equals(obj as TerunNormalizedScheduleTuple);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = Policy;
                hash = (hash * 397) ^ HasExplicitHz.GetHashCode();
                hash = (hash * 397) ^ Hz.GetHashCode();
                hash = (hash * 397) ^ Tolerance.GetHashCode();
                hash =
                    (hash * 397)
                    ^ StringComparer.Ordinal.GetHashCode(OnlyIf);
                return (hash * 397) ^ (int)ConditionMemberKind;
            }
        }
    }

    public sealed class TerunEncodingVariantAvailability
    {
        public TerunEncodingVariantAvailability(
            string encoding,
            bool publishAvailable,
            bool subscribeAvailable,
            string unavailableDiagnosticId = "",
            string unavailableReason = "",
            string publishUnavailableDiagnosticId = null,
            string publishUnavailableReason = null,
            string subscribeUnavailableDiagnosticId = null,
            string subscribeUnavailableReason = null)
        {
            Encoding = encoding ?? string.Empty;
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

        public string Encoding { get; }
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

        private static string SharedUnavailableValue(
            bool publishAvailable,
            string publishValue,
            bool subscribeAvailable,
            string subscribeValue)
        {
            if (publishAvailable)
                return subscribeAvailable ? string.Empty : subscribeValue;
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


    public sealed class TerunGenerationModel
    {
        public readonly int DescriptorVersion;
        public readonly string GeneratorVersion;
        public readonly IReadOnlyList<TerunGenerationType> Types;

        public TerunGenerationModel(
            IReadOnlyList<TerunGenerationType> types,
            int descriptorVersion =
                TerunGenerationDescriptorConstants.DescriptorVersion,
            string generatorVersion =
                TerunGenerationDescriptorConstants.GeneratorVersion)
        {
            DescriptorVersion = descriptorVersion;
            GeneratorVersion = generatorVersion ?? string.Empty;
            Types = CopyTypes(types);
        }

        public static TerunGenerationModel FromMembers(
            IReadOnlyList<TerunGenerationMember> members)
        {
            var normalized = ApplyMessagePackVariantAvailability(
                members ?? Array.Empty<TerunGenerationMember>());
            var types = normalized
                .GroupBy(
                    member => new TypeKey(
                        member.Namespace,
                        member.ClassName))
                .OrderBy(
                    group => group.Key.DeclaringType,
                    StringComparer.Ordinal)
                .Select(
                    group => new TerunGenerationType(
                        group.Key.Namespace,
                        group.Key.ClassName,
                        group.ToList()))
                .ToList();
            return new TerunGenerationModel(types);
        }

        private static IReadOnlyList<TerunGenerationMember>
            ApplyMessagePackVariantAvailability(
                IReadOnlyList<TerunGenerationMember> members)
        {
            var replacements =
                new Dictionary<TerunGenerationMember, TerunGenerationMember>();
            foreach (var topicGroup in members
                         .Where(
                             member =>
                                 member != null
                                 && !string.IsNullOrEmpty(member.Topic))
                         .GroupBy(
                             member =>
                                 member.DeclaringType
                                 + "\n"
                                 + member.Topic,
                             StringComparer.Ordinal))
            {
                var values = topicGroup.ToList();
                var publishing = values
                    .Where(member => member.Mode == 1 || member.Mode == 3)
                    .ToList();
                var subscribing = values
                    .Where(member => member.Mode == 2 || member.Mode == 3)
                    .ToList();
                var streamCount =
                    subscribing.Count(member => member.IsStream);
                var invalidSubscribeTopology =
                    streamCount > 1
                    || (streamCount > 0
                        && subscribing.Count > streamCount);
                var invalidPublishSchedule =
                    HasMixedNormalizedSchedule(publishing);
                var invalidSubscribeSchedule =
                    HasMixedNormalizedSchedule(subscribing);

                foreach (var member in values)
                {
                    replacements[member] =
                        member.WithMessagePackVariantAvailability(
                            invalidPublishSchedule,
                            invalidSubscribeTopology,
                            invalidSubscribeSchedule,
                            !TerunMessagePackTypeShapeRules
                                .IsPublishSupported(
                                    member.TypeShape,
                                    member.CanonicalType),
                            !TerunMessagePackTypeShapeRules
                                .IsSubscribeSupported(
                                    member.TypeShape,
                                    member.CanonicalType));
                }
            }

            return members
                .Select(
                    member =>
                        replacements.TryGetValue(member, out var replacement)
                            ? replacement
                            : member)
                .ToList()
                .AsReadOnly();
        }

        private static bool HasMixedNormalizedSchedule(
            IReadOnlyList<TerunGenerationMember> members)
        {
            if (members == null || members.Count < 2)
                return false;
            var first = members[0].NormalizedSchedule;
            for (var index = 1; index < members.Count; index++)
            {
                if (!Equals(first, members[index].NormalizedSchedule))
                    return true;
            }

            return false;
        }

        private static IReadOnlyList<TerunGenerationType> CopyTypes(
            IReadOnlyList<TerunGenerationType> types)
            => (types ?? Array.Empty<TerunGenerationType>())
                .OrderBy(type => type.DeclaringType, StringComparer.Ordinal)
                .Select(
                    type => new TerunGenerationType(
                        type.Namespace,
                        type.ClassName,
                        type.Members))
                .ToList()
                .AsReadOnly();

        private readonly struct TypeKey
        {
            public TypeKey(string ns, string className)
            {
                Namespace = ns ?? string.Empty;
                ClassName = className ?? string.Empty;
                DeclaringType = string.IsNullOrEmpty(Namespace)
                    ? ClassName
                    : Namespace + "." + ClassName;
            }

            public readonly string Namespace;
            public readonly string ClassName;
            public readonly string DeclaringType;
        }
    }
}
