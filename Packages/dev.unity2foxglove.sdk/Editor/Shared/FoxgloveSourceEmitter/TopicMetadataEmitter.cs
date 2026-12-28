// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Shared/FoxgloveSourceEmitter

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Unity.FoxgloveSDK.Editor
{
    /// <summary>
    /// Emits the <c>FoxgloveLog_GetTopic</c> switch method and provides
    /// publish-mode literal translation for generated Terun partial classes.
    /// </summary>
    public static class TopicMetadataEmitter
    {
        private static readonly object Sha256Gate = new();
        // Process-lifetime generator helper: keep one SHA256 instance to support
        // Unity profiles that do not expose the newer SHA256.HashData API.
        private static readonly SHA256 SharedSha256 = SHA256.Create();

        /// <summary>
        /// Emits the <c>IFoxgloveLogSource.FoxgloveLog_GetTopic</c> switch
        /// method that returns a <c>FoxgloveLogTopicInfo</c> for each topic
        /// index.
        /// </summary>
        internal static void EmitGetTopic(StringBuilder sb, IReadOnlyList<string> topics, Dictionary<string, List<FoxgloveSourceEmitter.TopicMember>> topicMap, Dictionary<string, int> topicModes, string pad)
        {
            sb.AppendLine($"{pad}    FoxgloveLogTopicInfo IFoxgloveLogSource.FoxgloveLog_GetTopic(int index)");
            sb.AppendLine($"{pad}    {{");
            sb.AppendLine($"{pad}        switch (index)");
            sb.AppendLine($"{pad}        {{");
            for (int i = 0; i < topics.Count; i++)
            {
                var fields = topicMap[topics[i]];
                var explicitRates = fields.Where(m => m.HasExplicitHz).ToArray();
                var hasExplicitHz = explicitRates.Length > 0;
                var hz = hasExplicitHz
                    ? explicitRates.Max(m => m.Hz)
                    : fields.Max(m => m.Hz);
                var mode = topicModes[topics[i]];
                var tolerance = fields.Max(m => m.Tolerance);
                var topic = StringLiteralEmitter.CSharpStringLiteral(topics[i]);
                var declaration = CanonicalDeclaration(fields);
                var publishDeclaration = fields.FirstOrDefault(IsPublishing)
                    ?? declaration;
                var subscribeDeclaration = fields.FirstOrDefault(IsSubscribing)
                    ?? declaration;
                var hasExplicitDelivery = fields.Any(
                    field => HasExplicit(
                                 field,
                                 TerunNamedArgumentPresence.Reliability)
                             || HasExplicit(
                                 field,
                                 TerunNamedArgumentPresence.Durability)
                             || HasExplicit(
                                 field,
                                 TerunNamedArgumentPresence.History)
                             || HasExplicit(
                                 field,
                                 TerunNamedArgumentPresence.Depth));
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "{0}            case {1}: return new FoxgloveLogTopicInfo(\"{2}\", {3}f, {4}, {5}f, (TerunFlow){6}, publishTransportIds: {7}, subscribeTransportId: {8}, declaredEncoding: {9}, hasExplicitEncoding: {10}, deliveryPolicy: new TerunDeliveryPolicy({11}, {12}, {13}, {14}), hasExplicitDeliveryPolicy: {15}, hasExplicitHz: {16});",
                    pad,
                    i,
                    topic,
                    hz,
                    PolicyLiteral(mode),
                    tolerance,
                    declaration.Mode,
                    TransportIdsLiteral(
                        publishDeclaration.PublishTransportIds),
                    NullableStringLiteral(
                        subscribeDeclaration.SubscribeTransportId),
                    EncodingLiteral(declaration.Encoding),
                    InputDispatchEmitter.BoolLiteral(
                        fields.Any(
                            field => HasExplicit(
                                field,
                                TerunNamedArgumentPresence.Encoding))),
                    ReliabilityLiteral(declaration.Reliability),
                    DurabilityLiteral(declaration.Durability),
                    HistoryLiteral(declaration.History),
                    declaration.Depth,
                    InputDispatchEmitter.BoolLiteral(
                        hasExplicitDelivery),
                    InputDispatchEmitter.BoolLiteral(hasExplicitHz)));
            }
            sb.AppendLine($"{pad}            default: return default;");
            sb.AppendLine($"{pad}        }}");
            sb.AppendLine($"{pad}    }}");
            sb.AppendLine();
        }

        /// <summary>
        /// Emits the optional Phase153 topic contract surface. Contracts are
        /// generated as stable readonly instances so runtime registration and
        /// hot-path wire views do not need reflection, model walking,
        /// per-publication allocation, or Editor-only helpers.
        /// </summary>
        internal static void EmitGetContract(StringBuilder sb, string ns, string className, IReadOnlyList<string> topics, Dictionary<string, List<FoxgloveSourceEmitter.TopicMember>> topicMap, string pad)
        {
            for (int i = 0; i < topics.Count; i++)
            {
                var topic = topics[i];
                var fields = topicMap[topic];
                CanonicalDeclaration(fields);
                var schema = fields.FirstOrDefault(
                    field => !string.IsNullOrEmpty(field.SchemaName))
                    ?.SchemaName ?? "";
                var encoding = EffectiveEncoding(fields);
                var canonical = CanonicalTopicShape(
                    topic,
                    schema,
                    encoding,
                    fields);
                var fingerprint = Sha256Hex(canonical);
                var protobufSchema = UsesProtobuf(fields)
                    ? TerunProtobufContractBuilder.ResolveMessageFullName(
                        schema,
                        string.IsNullOrEmpty(ns) ? className : ns + "." + className,
                        topic)
                    : string.Empty;
                var protobufSchemaArgument = UsesProtobuf(fields)
                    ? ", \"" + StringLiteralEmitter.CSharpStringLiteral(protobufSchema) + "\""
                    : string.Empty;
                sb.AppendLine(
                    $"{pad}    private static readonly TerunTopicContract __terunContract_{i} = new TerunTopicContract(\"{StringLiteralEmitter.CSharpStringLiteral(topic)}\", \"{StringLiteralEmitter.CSharpStringLiteral(schema)}\", \"{encoding}\", \"{StringLiteralEmitter.CSharpStringLiteral(canonical)}\", \"{fingerprint}\", TerunTopicVisibility.Exported, TerunTopicWriterPolicy.SingleWriter{protobufSchemaArgument});");
            }
            sb.AppendLine();
            sb.AppendLine($"{pad}    string IFoxgloveTopicContractSource.FoxgloveLog_Origin => __terunOrigin;");
            sb.AppendLine();
            sb.AppendLine($"{pad}    TerunTopicContract IFoxgloveTopicContractSource.FoxgloveLog_GetContract(int index)");
            sb.AppendLine($"{pad}    {{");
            sb.AppendLine($"{pad}        switch (index)");
            sb.AppendLine($"{pad}        {{");
            for (int i = 0; i < topics.Count; i++)
            {
                sb.AppendLine(
                    $"{pad}            case {i}: return __terunContract_{i};");
            }
            sb.AppendLine($"{pad}            default: return null;");
            sb.AppendLine($"{pad}        }}");
            sb.AppendLine($"{pad}    }}");
            sb.AppendLine();
        }

        /// <summary>
        /// Returns the <c>TerunPolicy</c> enum literal for the given
        /// numeric policy value (1=FixedRate, 2=Change, 4=Trigger).
        /// </summary>
        internal static string PolicyLiteral(int policy)
        {
            switch (policy)
            {
                case 1: return "TerunPolicy.FixedRate";
                case 2: return "TerunPolicy.Change";
                case 4: return "TerunPolicy.Trigger";
                default: return FormattableString.Invariant($"(TerunPolicy){policy}");
            }
        }

        internal static string EffectiveEncoding(IReadOnlyList<FoxgloveSourceEmitter.TopicMember> fields)
        {
            var declared = fields.Count == 0
                ? TerunGenerationDescriptorConstants.JsonEncoding
                : fields[0].Encoding;
            for (var i = 1; i < fields.Count; i++)
            {
                if (!string.Equals(declared, fields[i].Encoding, StringComparison.Ordinal))
                    throw new InvalidOperationException("Terun topic members must share one declared wire encoding.");
            }

            if (string.Equals(
                    declared,
                    TerunGenerationDescriptorConstants.ProtobufEncoding,
                    StringComparison.Ordinal))
            {
                return TerunGenerationDescriptorConstants.ProtobufEncoding;
            }
            if (string.Equals(
                    declared,
                    TerunGenerationDescriptorConstants.MessagePackEncoding,
                    StringComparison.Ordinal))
            {
                return TerunGenerationDescriptorConstants.MessagePackEncoding;
            }
            if (string.Equals(
                    declared,
                    TerunGenerationDescriptorConstants.JsonEncoding,
                    StringComparison.Ordinal)
                || string.Equals(
                    declared,
                    TerunGenerationDescriptorConstants.InheritEncoding,
                    StringComparison.Ordinal))
            {
                return TerunGenerationDescriptorConstants.JsonEncoding;
            }

            throw new InvalidOperationException(
                "Terun topic declares unsupported wire encoding '"
                + (declared ?? string.Empty)
                + "'.");
        }

        internal static bool IsInherited(IReadOnlyList<FoxgloveSourceEmitter.TopicMember> fields)
        {
            return fields != null
                   && fields.Count > 0
                   && string.Equals(
                       fields[0].Encoding,
                       TerunGenerationDescriptorConstants.InheritEncoding,
                       StringComparison.Ordinal);
        }

        internal static bool UsesProtobuf(IReadOnlyList<FoxgloveSourceEmitter.TopicMember> fields)
            => string.Equals(EffectiveEncoding(fields), TerunGenerationDescriptorConstants.ProtobufEncoding, StringComparison.Ordinal)
               || IsInherited(fields);

        private static bool HasExplicit(
            FoxgloveSourceEmitter.TopicMember member,
            TerunNamedArgumentPresence presence)
            => (member.NamedArgumentPresence & presence) == presence;

        private static FoxgloveSourceEmitter.TopicMember CanonicalDeclaration(
            IReadOnlyList<FoxgloveSourceEmitter.TopicMember> fields)
        {
            if (fields == null || fields.Count == 0)
                throw new InvalidOperationException(
                    "Terun topics must contain at least one member.");

            var first = fields.First();
            if (fields.Skip(1).Any(
                    field => !string.Equals(
                                  first.SchemaName,
                                  field.SchemaName,
                                  StringComparison.Ordinal)
                              || !string.Equals(
                                  first.Encoding,
                                  field.Encoding,
                                  StringComparison.Ordinal)
                              || !string.Equals(
                                  first.Reliability,
                                  field.Reliability,
                                  StringComparison.Ordinal)
                              || !string.Equals(
                                  first.Durability,
                                  field.Durability,
                                  StringComparison.Ordinal)
                              || !string.Equals(
                                  first.History,
                                  field.History,
                                  StringComparison.Ordinal)
                              || first.Depth != field.Depth))
            {
                throw new InvalidOperationException(
                    "Terun topic members must share one schema, encoding, and delivery policy.");
            }

            var publishing = fields.Where(IsPublishing).ToList();
            if (publishing.Skip(1).Any(
                    field => !TransportIdsEqual(
                        publishing[0].PublishTransportIds,
                        field.PublishTransportIds)))
            {
                throw new InvalidOperationException(
                    "Terun topic members must share one publish Provider selection.");
            }

            var subscribing = fields.Where(IsSubscribing).ToList();
            if (subscribing.Skip(1).Any(
                    field => !string.Equals(
                        subscribing[0].SubscribeTransportId,
                        field.SubscribeTransportId,
                        StringComparison.Ordinal)))
            {
                throw new InvalidOperationException(
                    "Terun topic members must share one subscribe Provider selection.");
            }

            return first;
        }

        private static bool IsPublishing(
            FoxgloveSourceEmitter.TopicMember member)
            => member != null && (member.Mode == 1 || member.Mode == 3);

        private static bool IsSubscribing(
            FoxgloveSourceEmitter.TopicMember member)
            => member != null && (member.Mode == 2 || member.Mode == 3);

        private static bool TransportIdsEqual(
            IReadOnlyList<string> left,
            IReadOnlyList<string> right)
        {
            if (ReferenceEquals(left, right))
                return true;
            if (left == null || right == null || left.Count != right.Count)
                return false;
            return left.SequenceEqual(right, StringComparer.Ordinal);
        }

        internal static string EncodingLiteral(string value)
        {
            if (string.Equals(value, TerunGenerationDescriptorConstants.ProtobufEncoding, StringComparison.Ordinal))
                return "TerunEncoding.Protobuf";
            if (string.Equals(value, TerunGenerationDescriptorConstants.JsonEncoding, StringComparison.Ordinal))
                return "TerunEncoding.JSON";
            if (string.Equals(value, TerunGenerationDescriptorConstants.MessagePackEncoding, StringComparison.Ordinal))
                return "TerunEncoding.MessagePack";
            return "(TerunEncoding)0";
        }

        internal static string ReliabilityLiteral(string value)
        {
            if (string.Equals(value, "reliable", StringComparison.Ordinal))
                return "TerunDeliveryReliability.Reliable";
            if (string.Equals(value, "best-effort", StringComparison.Ordinal))
                return "TerunDeliveryReliability.BestEffort";
            if (string.Equals(value, "system-default", StringComparison.Ordinal))
                return "TerunDeliveryReliability.SystemDefault";
            return "TerunDeliveryReliability.ProviderDefault";
        }

        internal static string DurabilityLiteral(string value)
        {
            if (string.Equals(value, "volatile", StringComparison.Ordinal))
                return "TerunDeliveryDurability.Volatile";
            if (string.Equals(value, "transient-local", StringComparison.Ordinal))
                return "TerunDeliveryDurability.TransientLocal";
            if (string.Equals(value, "system-default", StringComparison.Ordinal))
                return "TerunDeliveryDurability.SystemDefault";
            return "TerunDeliveryDurability.ProviderDefault";
        }

        internal static string HistoryLiteral(string value)
        {
            if (string.Equals(value, "keep-last", StringComparison.Ordinal))
                return "TerunDeliveryHistory.KeepLast";
            if (string.Equals(value, "keep-all", StringComparison.Ordinal))
                return "TerunDeliveryHistory.KeepAll";
            if (string.Equals(value, "system-default", StringComparison.Ordinal))
                return "TerunDeliveryHistory.SystemDefault";
            return "TerunDeliveryHistory.ProviderDefault";
        }

        internal static string TransportIdsLiteral(
            IReadOnlyList<string> values)
        {
            if (values == null)
                return "null";
            return "new string[] { "
                   + string.Join(
                       ", ",
                       values.Select(
                           value =>
                               "\""
                               + StringLiteralEmitter
                                   .CSharpStringLiteral(value)
                               + "\""))
                   + " }";
        }

        internal static string NullableStringLiteral(string value)
            => value == null
                ? "null"
                : "\""
                  + StringLiteralEmitter.CSharpStringLiteral(value)
                  + "\"";

        internal static string CanonicalTopicShape(string topic, string schema, string encoding, IReadOnlyList<FoxgloveSourceEmitter.TopicMember> fields)
        {
            var sb = new StringBuilder();
            sb.Append("v2|topic=");
            TerunTypeShapeIdentityFormatter.AppendLengthPrefixed(
                sb,
                topic);
            sb.Append("|encoding=");
            TerunTypeShapeIdentityFormatter.AppendLengthPrefixed(
                sb,
                encoding);
            sb.Append("|schema=");
            TerunTypeShapeIdentityFormatter.AppendLengthPrefixed(
                sb,
                schema);
            var orderedFields = fields
                .OrderBy(
                    field => field.JsonFieldName,
                    StringComparer.Ordinal)
                .ThenBy(
                    field => field.MemberName,
                    StringComparer.Ordinal)
                .ToList();
            sb.Append("|fields=")
                .Append(
                    orderedFields.Count.ToString(
                        CultureInfo.InvariantCulture));
            foreach (var field in orderedFields)
            {
                sb.Append("|field|json=");
                TerunTypeShapeIdentityFormatter.AppendLengthPrefixed(
                    sb,
                    field.JsonFieldName);
                sb.Append("|member=");
                TerunTypeShapeIdentityFormatter.AppendLengthPrefixed(
                    sb,
                    field.MemberName);
                sb.Append("|canonical=");
                TerunTypeShapeIdentityFormatter.AppendLengthPrefixed(
                    sb,
                    field.CanonicalType);
                sb.Append("|shape=");
                var identity = TerunTypeShapeIdentityFormatter.Build(
                    field.TypeShape
                    ?? TerunTypeShape.Canonical(field.CanonicalType),
                    includeUsageTraits: true);
                TerunTypeShapeIdentityFormatter.AppendLengthPrefixed(
                    sb,
                    identity);
            }
            sb.Append("|end");
            return sb.ToString();
        }

        public static string Sha256Hex(string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
            byte[] hash;
            lock (Sha256Gate)
            {
                hash = SharedSha256.ComputeHash(bytes);
            }

            var sb = new StringBuilder(hash.Length * 2);
            foreach (var b in hash)
                sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }
    }
}
