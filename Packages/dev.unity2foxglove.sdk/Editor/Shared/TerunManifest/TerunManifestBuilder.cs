// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Shared/TerunManifest
// Purpose: Builds deterministic Terun canonical manifests from resolved members.

using System;
using System.Collections.Generic;
using System.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Unity.FoxgloveSDK.Editor
{
    public static class TerunManifestBuilder
    {
        private const string PackageName = "Unity2Foxglove";
        private const string GeneratorName = "Terun";
        private const string JsonEncoding = TerunGenerationDescriptorConstants.JsonEncoding;
        private const string ProtobufEncoding = TerunGenerationDescriptorConstants.ProtobufEncoding;
        private const string MessagePackEncoding = TerunGenerationDescriptorConstants.MessagePackEncoding;

        public static TerunCanonicalManifest Build(
            IReadOnlyList<TerunManifestMember> members,
            int manifestVersion = 1,
            int generatorMajorVersion = 1)
        {
            var source = members ?? Array.Empty<TerunManifestMember>();
            var types = BuildTypes(source, manifestVersion);
            var sectionHashInput = TerunManifestJsonWriter.WriteTerunSectionHashInput(types);
            var manifestHash = TerunManifestHasher.Sha256Hex(sectionHashInput);
            var section = new TerunManifestTerunSection(manifestHash, types);
            var discoveredSubscriptionBindings = BuildSubscriptionBindings(source);
            if (manifestVersion < 3 && discoveredSubscriptionBindings.Count > 0)
            {
                throw new InvalidOperationException(
                    "Terun manifest version 3 is required when any subscription binding exists; "
                    + "legacy manifest versions 1 and 2 are publish-only.");
            }
            var subscriptionBindings = manifestVersion >= 3
                ? discoveredSubscriptionBindings
                : Array.Empty<TerunManifestSubscriptionBinding>();
            var subscriptionHash = manifestVersion >= 2
                ? TerunManifestHasher.Sha256Hex(
                    TerunManifestJsonWriter.WriteSubscriptionSectionHashInput(subscriptionBindings))
                : string.Empty;
            var subscriptions = new TerunManifestSubscriptionSection(
                subscriptionHash,
                subscriptionBindings);
            var sections = new TerunManifestSections(section, subscriptions);
            var generator = new TerunManifestGenerator(GeneratorName, generatorMajorVersion);
            var globalHash = TerunManifestHasher.Sha256Hex(
                TerunManifestJsonWriter.WriteGlobalHashInput(
                    manifestVersion,
                    PackageName,
                    generator,
                    manifestHash,
                    manifestVersion >= 2 ? subscriptionHash : null));
            return new TerunCanonicalManifest(
                manifestVersion,
                PackageName,
                generator,
                sections,
                globalHash);
        }

        private static IReadOnlyList<TerunManifestType> BuildTypes(
            IReadOnlyList<TerunManifestMember> members,
            int manifestVersion)
        {
            return members
                .Where(member => member.GeneratesWebSocketCodec)
                .GroupBy(DeclaringType)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => new TerunManifestType(
                    group.Key,
                    BuildContracts(group.Key, group.ToList(), manifestVersion)))
                .ToList()
                .AsReadOnly();
        }

        private static IReadOnlyList<TerunManifestSubscriptionBinding> BuildSubscriptionBindings(
            IReadOnlyList<TerunManifestMember> members)
        {
            return members
                .Where(member => member.Flow == (int)TerunFlow.Subscribe
                                 || member.Flow == (int)TerunFlow.PublishAndSubscribe)
                .Select(member => new TerunManifestSubscriptionBinding(
                    DeclaringType(member),
                    member.MemberName,
                    member.Topic,
                    TerunGenerationMember.FlowToName(member.Flow),
                    member.PublishTransportIds,
                    member.SubscribeTransportId,
                    member.Reliability,
                    member.Durability,
                    member.History,
                    member.Depth,
                    member.GeneratesWebSocketCodec,
                    member.IsStream))
                .OrderBy(binding => binding.DeclaringType, StringComparer.Ordinal)
                .ThenBy(binding => binding.Topic, StringComparer.Ordinal)
                .ThenBy(binding => binding.MemberName, StringComparer.Ordinal)
                .ToList()
                .AsReadOnly();
        }

        private static IReadOnlyList<TerunManifestContract> BuildContracts(
            string declaringType,
            IReadOnlyList<TerunManifestMember> members,
            int manifestVersion)
        {
            var contracts = new List<TerunManifestContract>();
            var groups = members
                .SelectMany(member => ResolveEncodings(member).Select(encoding => new MemberEncodingVariant(member, encoding)))
                .GroupBy(variant => new BaseContractKey(
                    variant.Member.Topic,
                    ResolveContractSchemaName(declaringType, variant.Member, variant.Encoding),
                    variant.Encoding))
                .OrderBy(group => group.Key.Topic, StringComparer.Ordinal)
                .ThenBy(group => TerunContractIdentity.SchemaName(group.Key.SchemaName, group.Key.Encoding), StringComparer.Ordinal)
                .ThenBy(group => group.Key.Encoding, StringComparer.Ordinal)
                .ToList();

            foreach (var group in groups)
            {
                var groupedMembers = group.Select(variant => variant.Member).ToList();
                var flows = groupedMembers.Select(member => member.Flow).Distinct().ToList();
                var directionScoped = string.Equals(
                                          group.Key.Encoding,
                                          MessagePackEncoding,
                                          StringComparison.Ordinal)
                                      || flows.Count > 1;
                if (!directionScoped)
                {
                    contracts.Add(BuildContract(
                        declaringType,
                        new ContractKey(
                            group.Key.Topic,
                            group.Key.SchemaName,
                            group.Key.Encoding,
                            TerunGenerationMember.FlowToName(flows.Count == 0 ? 1 : flows[0]),
                            directionScoped: false),
                        groupedMembers,
                        manifestVersion));
                    continue;
                }

                var publishMembers = groupedMembers
                    .Where(member => SupportsPublish(member.Flow))
                    .ToList();
                if (publishMembers.Count > 0)
                {
                    contracts.Add(BuildContract(
                        declaringType,
                        new ContractKey(
                            group.Key.Topic,
                            group.Key.SchemaName,
                            group.Key.Encoding,
                            "Publish",
                            directionScoped: true),
                        publishMembers,
                        manifestVersion));
                }

                var subscribeMembers = groupedMembers
                    .Where(member => SupportsSubscribe(member.Flow))
                    .ToList();
                if (subscribeMembers.Count > 0)
                {
                    contracts.Add(BuildContract(
                        declaringType,
                        new ContractKey(
                            group.Key.Topic,
                            group.Key.SchemaName,
                            group.Key.Encoding,
                            "Subscribe",
                            directionScoped: true),
                        subscribeMembers,
                        manifestVersion));
                }
            }

            return contracts
                .OrderBy(contract => contract.Topic, StringComparer.Ordinal)
                .ThenBy(contract => TerunContractIdentity.SchemaName(contract.SchemaName, contract.Encoding), StringComparer.Ordinal)
                .ThenBy(contract => contract.Encoding, StringComparer.Ordinal)
                .ThenBy(contract => contract.Flow, StringComparer.Ordinal)
                .ToList()
                .AsReadOnly();
        }

        private static string ResolveContractSchemaName(
            string declaringType,
            TerunManifestMember member,
            string encoding)
        {
            if (string.Equals(encoding, MessagePackEncoding, StringComparison.Ordinal))
                return string.Empty;

            if (!string.Equals(encoding, ProtobufEncoding, StringComparison.Ordinal))
                return member.SchemaName ?? string.Empty;

            return TerunProtobufContractBuilder.ResolveMessageFullName(
                member.SchemaName,
                declaringType,
                member.Topic);
        }

        private static TerunManifestContract BuildContract(
            string declaringType,
            ContractKey key,
            IReadOnlyList<TerunManifestMember> members,
            int manifestVersion)
        {
            var fields = members
                .Select(member => BuildField(member, key.Encoding == ProtobufEncoding))
                .OrderBy(field => field.JsonName, StringComparer.Ordinal)
                .ThenBy(field => field.MemberName, StringComparer.Ordinal)
                .ThenBy(field => field.Type, StringComparer.Ordinal)
                .ToList();
            ValidateJsonFieldNames(declaringType, key, fields);
            var policy = BuildPolicy(members);
            var flow = key.Flow;
            var logicalSchemaName = ResolveLogicalSchemaName(
                declaringType,
                members);
            var availability = ResolveAvailability(
                members,
                key.Encoding,
                key.DirectionScoped ? key.Flow : string.Empty);
            var includesTransportSelection = manifestVersion >= 4;
            var publishTransportIds = includesTransportSelection
                ? ResolvePublishTransportIds(members)
                : null;
            var subscribeTransportId = includesTransportSelection
                ? ResolveSubscribeTransportId(members)
                : null;
            var contractHash = TerunManifestHasher.Sha256Hex(
                TerunManifestJsonWriter.WriteContractHashInput(
                    declaringType,
                    key.SchemaName,
                    key.Encoding,
                    fields,
                    flow,
                    logicalSchemaName,
                    availability.PublishAvailable,
                    availability.SubscribeAvailable,
                    availability.UnavailableDiagnosticId,
                    availability.UnavailableReason,
                    availability.PublishUnavailableDiagnosticId,
                    availability.PublishUnavailableReason,
                    availability.SubscribeUnavailableDiagnosticId,
                    availability.SubscribeUnavailableReason,
                    includesTransportSelection,
                    publishTransportIds,
                    subscribeTransportId));
            var bindingHash = TerunManifestHasher.Sha256Hex(
                TerunManifestJsonWriter.WriteBindingHashInput(
                    declaringType,
                    key.Topic,
                    key.SchemaName,
                    key.Encoding,
                    key.DirectionScoped ? key.Flow : string.Empty,
                    includesTransportSelection,
                    publishTransportIds,
                    subscribeTransportId));
            var policyHash = TerunManifestHasher.Sha256Hex(
                TerunManifestJsonWriter.WritePolicyHashInput(policy));

            return new TerunManifestContract(
                declaringType,
                key.Topic,
                key.SchemaName,
                key.Encoding,
                contractHash,
                bindingHash,
                policyHash,
                fields.AsReadOnly(),
                policy,
                flow,
                logicalSchemaName,
                availability.PublishAvailable,
                availability.SubscribeAvailable,
                availability.UnavailableDiagnosticId,
                availability.UnavailableReason,
                availability.PublishUnavailableDiagnosticId,
                availability.PublishUnavailableReason,
                availability.SubscribeUnavailableDiagnosticId,
                availability.SubscribeUnavailableReason,
                includesTransportSelection,
                publishTransportIds,
                subscribeTransportId);
        }

        private static IReadOnlyList<string> ResolvePublishTransportIds(
            IReadOnlyList<TerunManifestMember> members)
        {
            var first = members.FirstOrDefault(member =>
                member.Flow == (int)TerunFlow.Publish
                || member.Flow == (int)TerunFlow.PublishAndSubscribe);
            return first?.PublishTransportIds;
        }

        private static string ResolveSubscribeTransportId(
            IReadOnlyList<TerunManifestMember> members)
        {
            var first = members.FirstOrDefault(member =>
                member.Flow == (int)TerunFlow.Subscribe
                || member.Flow == (int)TerunFlow.PublishAndSubscribe);
            return first?.SubscribeTransportId;
        }

        private static TerunManifestField BuildField(TerunManifestMember member, bool includeProtobufMetadata)
        {
            var sourceType = ResolveFieldSourceType(member);
            var normalized = TerunCanonicalTypeNormalizer.NormalizeTypeName(sourceType);
            var nullable = member.IsArray
                           || TerunCanonicalTypeNormalizer.IsNullableType(member.TypeName)
                           || TerunCanonicalTypeNormalizer.IsStringType(member.TypeName)
                           || (!member.IsValueType && !TerunCanonicalTypeNormalizer.IsKnownUnityValueType(member.TypeName));
            return new TerunManifestField(
                JsonFieldName(member),
                member.MemberName,
                NormalizeMemberKind(member.MemberKind),
                normalized,
                nullable,
                member.IsArray,
                member.IsAggregateMember,
                0,
                member.TypeShape,
                member.NormalizedSchedule,
                includeProtobufMetadata ? member.ProtobufMetadata : null);
        }

        private static string ResolveLogicalSchemaName(
            string declaringType,
            IReadOnlyList<TerunManifestMember> members)
        {
            var explicitNames = members
                .Select(member => (member.SchemaName ?? string.Empty).Trim())
                .Where(name => name.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToList();
            if (explicitNames.Count == 1)
                return explicitNames[0];
            if (explicitNames.Count > 1)
                return declaringType;

            var shapeNames = members
                .Select(member => TerunLogicalSchemaNameResolver.ResolveMember(
                    string.Empty,
                    member.TypeShape))
                .Where(name => name.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToList();
            return shapeNames.Count == 1
                ? shapeNames[0]
                : declaringType;
        }

        private static TerunEncodingVariantAvailability ResolveAvailability(
            IReadOnlyList<TerunManifestMember> members,
            string encoding,
            string directionalFlow)
        {
            var variants = members
                .SelectMany(member => member.EncodingVariants
                    .Where(variant => string.Equals(
                        variant.Encoding,
                        encoding,
                        StringComparison.Ordinal)))
                .ToList();
            if (variants.Count == 0)
            {
                var publishDirection = string.Equals(
                    directionalFlow,
                    "Publish",
                    StringComparison.Ordinal);
                var subscribeDirection = string.Equals(
                    directionalFlow,
                    "Subscribe",
                    StringComparison.Ordinal);
                return new TerunEncodingVariantAvailability(
                    encoding,
                    publishAvailable: false,
                    subscribeAvailable: false,
                    publishUnavailableDiagnosticId: subscribeDirection ? string.Empty : "TERUN616",
                    publishUnavailableReason:
                        subscribeDirection
                            ? string.Empty
                            : "The generated encoding variant has no matching availability metadata.",
                    subscribeUnavailableDiagnosticId: publishDirection ? string.Empty : "TERUN616",
                    subscribeUnavailableReason:
                        publishDirection
                            ? string.Empty
                            : "The generated encoding variant has no matching availability metadata.");
            }

            var publishUnavailable = variants.FirstOrDefault(variant =>
                !variant.PublishAvailable
                && !string.IsNullOrEmpty(variant.PublishUnavailableDiagnosticId));
            var subscribeUnavailable = variants.FirstOrDefault(variant =>
                !variant.SubscribeAvailable
                && !string.IsNullOrEmpty(variant.SubscribeUnavailableDiagnosticId));
            var isPublishDirection = string.Equals(
                directionalFlow,
                "Publish",
                StringComparison.Ordinal);
            var isSubscribeDirection = string.Equals(
                directionalFlow,
                "Subscribe",
                StringComparison.Ordinal);
            return new TerunEncodingVariantAvailability(
                encoding,
                !isSubscribeDirection && variants.All(variant => variant.PublishAvailable),
                !isPublishDirection && variants.All(variant => variant.SubscribeAvailable),
                publishUnavailableDiagnosticId:
                    isSubscribeDirection
                        ? string.Empty
                        : publishUnavailable?.PublishUnavailableDiagnosticId ?? string.Empty,
                publishUnavailableReason:
                    isSubscribeDirection
                        ? string.Empty
                        : publishUnavailable?.PublishUnavailableReason ?? string.Empty,
                subscribeUnavailableDiagnosticId:
                    isPublishDirection
                        ? string.Empty
                        : subscribeUnavailable?.SubscribeUnavailableDiagnosticId ?? string.Empty,
                subscribeUnavailableReason:
                    isPublishDirection
                        ? string.Empty
                        : subscribeUnavailable?.SubscribeUnavailableReason ?? string.Empty);
        }

        private static bool SupportsPublish(int flow)
            => flow == (int)TerunFlow.Publish
               || flow == (int)TerunFlow.PublishAndSubscribe;

        private static bool SupportsSubscribe(int flow)
            => flow == (int)TerunFlow.Subscribe
               || flow == (int)TerunFlow.PublishAndSubscribe;

        private static IEnumerable<string> ResolveEncodings(TerunManifestMember member)
        {
            switch (member.Encoding)
            {
                case 0:
                    yield return JsonEncoding;
                    yield return ProtobufEncoding;
                    yield return MessagePackEncoding;
                    yield break;
                case 1:
                    yield return ProtobufEncoding;
                    yield break;
                case 2:
                    yield return JsonEncoding;
                    yield break;
                case 3:
                    yield return MessagePackEncoding;
                    yield break;
                default:
                    throw new InvalidOperationException(
                        "Terun manifest wire encoding is outside the supported range 0..3 for "
                        + DeclaringType(member) + "." + member.MemberName + ".");
            }
        }

        private static string ResolveFieldSourceType(TerunManifestMember member)
        {
            if (!member.IsArray)
                return member.TypeName;

            if (!string.IsNullOrEmpty(member.ElementTypeName))
                return member.ElementTypeName;

            var typeName = member.TypeName ?? string.Empty;
            return typeName.EndsWith("[]", StringComparison.Ordinal)
                ? typeName.Substring(0, typeName.Length - 2)
                : typeName;
        }

        private static void ValidateJsonFieldNames(
            string declaringType,
            ContractKey key,
            IReadOnlyList<TerunManifestField> fields)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in fields)
            {
                if (string.IsNullOrEmpty(field.JsonName))
                {
                    throw new InvalidOperationException(
                        "Terun manifest field JSON name is empty for " + declaringType + "." + field.MemberName);
                }

                if (!seen.Add(field.JsonName))
                {
                    throw new InvalidOperationException(
                        "Terun manifest field JSON name collision for " + declaringType +
                        " topic " + key.Topic + ": " + field.JsonName);
                }
            }
        }

        private static TerunManifestPolicy BuildPolicy(IReadOnlyList<TerunManifestMember> members)
        {
            return new TerunManifestPolicy(
                PolicyName(TopicPolicy(members)),
                members.Count == 0 ? 0f : members.Max(member => NormalizeHz(member.Hz)),
                members.Count == 0 ? 0f : members.Max(member => NormalizeNonNegative(member.Tolerance)));
        }

        private static string BuildFlow(IReadOnlyList<TerunManifestMember> members)
        {
            var modes = members.Select(member => member.Flow).Distinct().ToList();
            if (modes.Count > 1)
                throw new InvalidOperationException("Terun topic has mixed data-flow modes.");

            return TerunGenerationMember.FlowToName(modes.Count == 0 ? 1 : modes[0]);
        }

        private static float NormalizeHz(float hz)
        {
            return !float.IsNaN(hz) && !float.IsInfinity(hz) && hz > 0f
                ? hz
                : 10f;
        }

        private static float NormalizeNonNegative(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f)
                return 0f;
            return value;
        }

        private static int TopicPolicy(IReadOnlyList<TerunManifestMember> members)
        {
            var invalid = members.FirstOrDefault(member =>
                member.Policy != 1 && member.Policy != 2 && member.Policy != 4);
            if (invalid != null)
                throw new InvalidOperationException(
                    "Terun manifest Policy must be FixedRate, Change, or Trigger for " +
                    DeclaringType(invalid) + "." + invalid.MemberName + ".");

            if (members.Any(member => member.Policy == 4))
                return 4;
            if (members.Any(member => member.Policy == 2))
                return 2;
            return members.Count == 0 ? 1 : members.Max(member => member.Policy);
        }

        private static string PolicyName(int policy)
        {
            switch (policy)
            {
                case 1: return "FixedRate";
                case 2: return "Change";
                case 4: return "Trigger";
                default: return "Unknown";
            }
        }

        private static string DeclaringType(TerunManifestMember member)
        {
            return string.IsNullOrEmpty(member.Namespace)
                ? member.ClassName
                : member.Namespace + "." + member.ClassName;
        }

        private static string JsonFieldName(TerunManifestMember member)
        {
            if (!string.IsNullOrWhiteSpace(member.JsonFieldName))
                return member.JsonFieldName;

            var memberName = member.MemberName;
            var name = memberName != null && memberName.StartsWith("@", StringComparison.Ordinal)
                ? memberName.Substring(1)
                : memberName ?? string.Empty;
            return name.TrimStart('_');
        }

        private static string NormalizeMemberKind(string memberKind)
        {
            return string.Equals(memberKind, "property", StringComparison.OrdinalIgnoreCase)
                ? "property"
                : "field";
        }

        private readonly struct BaseContractKey : IEquatable<BaseContractKey>
        {
            public readonly string Topic;
            public readonly string SchemaName;
            public readonly string Encoding;

            public BaseContractKey(string topic, string schemaName, string encoding)
            {
                Topic = topic ?? string.Empty;
                SchemaName = schemaName ?? string.Empty;
                Encoding = encoding ?? string.Empty;
            }

            public bool Equals(BaseContractKey other)
            {
                return string.Equals(Topic, other.Topic, StringComparison.Ordinal)
                       && string.Equals(SchemaName, other.SchemaName, StringComparison.Ordinal)
                       && string.Equals(Encoding, other.Encoding, StringComparison.Ordinal);
            }

            public override bool Equals(object obj)
                => obj is BaseContractKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    var hash = StringComparer.Ordinal.GetHashCode(Topic);
                    hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(SchemaName);
                    hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(Encoding);
                    return hash;
                }
            }
        }

        private readonly struct ContractKey
        {
            public readonly string Topic;
            public readonly string SchemaName;
            public readonly string Encoding;
            public readonly string Flow;
            public readonly bool DirectionScoped;

            public ContractKey(
                string topic,
                string schemaName,
                string encoding,
                string flow,
                bool directionScoped)
            {
                Topic = topic ?? string.Empty;
                SchemaName = schemaName ?? string.Empty;
                Encoding = encoding ?? string.Empty;
                Flow = flow ?? string.Empty;
                DirectionScoped = directionScoped;
            }
        }

        private readonly struct MemberEncodingVariant
        {
            public readonly TerunManifestMember Member;
            public readonly string Encoding;

            public MemberEncodingVariant(TerunManifestMember member, string encoding)
            {
                Member = member ?? throw new ArgumentNullException(nameof(member));
                Encoding = encoding ?? string.Empty;
            }
        }
    }
}
