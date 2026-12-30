// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/TestHelpers
// Purpose: Test-only reader for Terun generation descriptor JSON equivalence checks.

using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;

namespace Unity.FoxgloveSDK.Tests
{
    internal static partial class TerunGenerationDescriptorJsonReader
    {
        public static TerunGenerationModel Read(string json)
        {
            var root = JObject.Parse(json ?? throw new ArgumentNullException(nameof(json)));
            var descriptorVersion = IntValue(root, "descriptorVersion");
            var generatorVersion = StringValue(root, "generatorVersion");
            ValidateVersionPair(descriptorVersion, generatorVersion);
            var modernV5 = descriptorVersion >= 5;
            var strictV6 =
                descriptorVersion
                == TerunGenerationDescriptorConstants.DescriptorVersion;
            var types = new List<TerunGenerationType>();
            foreach (var typeToken in ArrayValue(root, "types", required: modernV5))
            {
                var type = typeToken as JObject
                    ?? throw new InvalidOperationException("Terun generation descriptor 'types' entries must be JSON objects.");
                var ns = StringValue(type, "namespace");
                var className = StringValue(type, "className");
                var members = new List<TerunGenerationMember>();
                foreach (var memberToken in ArrayValue(type, "members", required: modernV5))
                {
                    var member = memberToken as JObject
                        ?? throw new InvalidOperationException("Terun generation descriptor 'members' entries must be JSON objects.");
                    var mode = ModeValue(member);
                    var encoding = StringValue(member, "encoding");
                    var typeShape = modernV5
                        ? TypeShapeValue(RequiredProperty(member, "typeShape"), "typeShape")
                        : null;
                    var encodingVariants = modernV5
                        ? EncodingVariantsValue(RequiredProperty(member, "encodingVariants"))
                        : LegacyEncodingVariants(encoding, mode);
                    if (modernV5
                        && typeShape == null
                        && ContainsMessagePackVariant(encodingVariants))
                    {
                        throw new InvalidOperationException(
                            "Terun generation descriptor v5 requires a non-null typeShape when a MessagePack variant is present.");
                    }
                    var protobufMetadata = modernV5
                        ? ProtobufMetadataValue(RequiredProperty(member, "protobuf"))
                        : null;
                    var normalizedSchedule = modernV5
                        ? NormalizedScheduleValue(RequiredProperty(member, "normalizedSchedule"))
                        : null;
                    members.Add(new TerunGenerationMember(
                        ns,
                        className,
                        StringValue(member, "memberName"),
                        StringValue(member, "memberKind"),
                        StringValue(member, "rawTypeName"),
                        StringValue(member, "emissionTypeName"),
                        StringValue(member, "canonicalType"),
                        isValueType: BoolValue(member, "isValueType"),
                        isArray: BoolValue(member, "isArray"),
                        elementTypeName: StringValue(member, "elementTypeName"),
                        topic: StringValue(member, "topic"),
                        hz: FloatValue(member, "hz"),
                        schemaName: StringValue(member, "schemaName"),
                        policy: PolicyValue(member),
                        tolerance: FloatValue(member, "tolerance"),
                        hostKind: StringValue(member, "hostKind"),
                        rawMemberOrder: IntValue(member, "rawMemberOrder"),
                        conditionalSymbols: StringValue(member, "conditionalSymbols"),
                        onlyIf: StringValue(member, "onlyIf"),
                        isAggregateMember: BoolValue(member, "isAggregateMember"),
                        jsonFieldName: StringValue(member, "jsonFieldName"),
                        mode: mode,
                        encoding: encoding,
                        protobufFieldNumber: modernV5
                            ? protobufMetadata?.FieldNumber ?? 0
                            : IntValue(member, "protobufFieldNumber"),
                        typeShape: typeShape,
                        generatesWebSocketCodec: BoolValue(member, "generatesWebSocketCodec"),
                        namedArgumentPresence:
                            ExplicitArgumentsValue(member, strictV6),
                        conditionMemberKind: ConditionMemberKindValue(member),
                        isStream: BoolValue(member, "isStream"),
                        encodingVariants: encodingVariants,
                        normalizedSchedule: normalizedSchedule,
                        protobufMetadata: protobufMetadata,
                        publishTransportIds: strictV6
                            ? NullableStringArrayValue(
                                member,
                                "publishTransportIds")
                            : LegacyPublishTransportIds(member, mode),
                        subscribeTransportId: strictV6
                            ? NullableStringValue(
                                member,
                                "subscribeTransportId")
                            : LegacySubscribeTransportId(member, mode),
                        reliability: strictV6
                            ? StringValue(member, "reliability")
                            : StringValue(member, "qosReliability"),
                        durability: strictV6
                            ? StringValue(member, "durability")
                            : StringValue(member, "qosDurability"),
                        history: strictV6
                            ? StringValue(member, "history")
                            : StringValue(member, "qosHistory"),
                        depth: strictV6
                            ? IntValue(member, "depth")
                            : IntValue(member, "qosDepth")));
                }
                types.Add(new TerunGenerationType(ns, className, members));
            }

            return new TerunGenerationModel(
                types,
                descriptorVersion,
                generatorVersion);
        }

        private static void ValidateVersionPair(int descriptorVersion, string generatorVersion)
        {
            if (descriptorVersion == 4
                && string.Equals(generatorVersion, "4.0.0", StringComparison.Ordinal))
            {
                return;
            }

            if (descriptorVersion == 5
                && string.Equals(
                    generatorVersion,
                    "5.0.0",
                    StringComparison.Ordinal))
            {
                return;
            }

            if (descriptorVersion == TerunGenerationDescriptorConstants.DescriptorVersion
                && string.Equals(
                    generatorVersion,
                    TerunGenerationDescriptorConstants.GeneratorVersion,
                    StringComparison.Ordinal))
            {
                return;
            }

            throw new InvalidOperationException(
                "Unsupported Terun generation descriptor version pair: "
                + descriptorVersion
                + "/"
                + (generatorVersion ?? string.Empty)
                + ".");
        }

        private static JArray ArrayValue(JObject obj, string name, bool required)
        {
            if (!obj.TryGetValue(name, out var token))
            {
                if (!required)
                    return new JArray();
                throw new InvalidOperationException(
                    "Terun generation descriptor v5 requires '" + name + "'.");
            }

            return token as JArray
                   ?? throw new InvalidOperationException(
                       "Terun generation descriptor '" + name + "' must be a JSON array.");
        }

        private static IReadOnlyList<string> NullableStringArrayValue(
            JObject obj,
            string name)
        {
            var token = RequiredProperty(obj, name);
            if (token.Type == JTokenType.Null)
                return null;
            if (!(token is JArray array))
            {
                throw new InvalidOperationException(
                    "Terun generation descriptor '"
                    + name
                    + "' must be an array or null.");
            }

            var values = new List<string>(array.Count);
            foreach (var item in array)
            {
                if (item.Type != JTokenType.String)
                {
                    throw new InvalidOperationException(
                        "Terun generation descriptor '"
                        + name
                        + "' entries must be strings.");
                }
                values.Add(item.Value<string>() ?? string.Empty);
            }
            return values.AsReadOnly();
        }

        private static string NullableStringValue(JObject obj, string name)
        {
            var token = RequiredProperty(obj, name);
            if (token.Type == JTokenType.Null)
                return null;
            if (token.Type != JTokenType.String)
            {
                throw new InvalidOperationException(
                    "Terun generation descriptor '"
                    + name
                    + "' must be a string or null.");
            }
            return token.Value<string>();
        }

        private static JToken RequiredProperty(JObject obj, string name)
        {
            if (!obj.TryGetValue(name, out var token))
            {
                throw new InvalidOperationException(
                    "Terun generation descriptor v5 requires '" + name + "'.");
            }

            return token;
        }

        private static IReadOnlyList<TerunEncodingVariantAvailability> LegacyEncodingVariants(
            string encoding,
            int mode)
        {
            var publish = mode == (int)TerunFlow.Publish
                          || mode == (int)TerunFlow.PublishAndSubscribe;
            var subscribe = mode == (int)TerunFlow.Subscribe
                            || mode == (int)TerunFlow.PublishAndSubscribe;
            var values = new List<TerunEncodingVariantAvailability>();
            if (string.Equals(
                    encoding,
                    TerunGenerationDescriptorConstants.InheritEncoding,
                    StringComparison.Ordinal))
            {
                values.Add(new TerunEncodingVariantAvailability(
                    TerunGenerationDescriptorConstants.JsonEncoding,
                    publish,
                    subscribe));
                values.Add(new TerunEncodingVariantAvailability(
                    TerunGenerationDescriptorConstants.ProtobufEncoding,
                    publish,
                    subscribe));
                return values;
            }

            if (!string.Equals(
                    encoding,
                    TerunGenerationDescriptorConstants.JsonEncoding,
                    StringComparison.Ordinal)
                && !string.Equals(
                    encoding,
                    TerunGenerationDescriptorConstants.ProtobufEncoding,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Terun generation descriptor v4 contains an unsupported encoding: "
                    + (encoding ?? string.Empty)
                    + ".");
            }

            values.Add(new TerunEncodingVariantAvailability(encoding, publish, subscribe));
            return values;
        }

        private static IReadOnlyList<TerunEncodingVariantAvailability> EncodingVariantsValue(
            JToken token)
        {
            var array = token as JArray
                        ?? throw new InvalidOperationException(
                            "Terun generation descriptor 'encodingVariants' must be a JSON array.");
            if (array.Count == 0)
            {
                throw new InvalidOperationException(
                    "Terun generation descriptor v5 requires at least one encoding variant.");
            }

            var values = new List<TerunEncodingVariantAvailability>(array.Count);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var valueToken in array)
            {
                var value = valueToken as JObject
                            ?? throw new InvalidOperationException(
                                "Terun encoding variants must be JSON objects.");
                var encoding = RequiredStringValue(value, "encoding");
                if (!seen.Add(encoding))
                {
                    throw new InvalidOperationException(
                        "Terun generation descriptor contains duplicate encoding variant '"
                        + encoding
                        + "'.");
                }

                values.Add(new TerunEncodingVariantAvailability(
                    encoding,
                    RequiredBoolValue(value, "publishAvailable"),
                    RequiredBoolValue(value, "subscribeAvailable"),
                    publishUnavailableDiagnosticId: RequiredStringValue(
                        value,
                        "publishUnavailableDiagnosticId",
                        allowEmpty: true),
                    publishUnavailableReason: RequiredStringValue(
                        value,
                        "publishUnavailableReason",
                        allowEmpty: true),
                    subscribeUnavailableDiagnosticId: RequiredStringValue(
                        value,
                        "subscribeUnavailableDiagnosticId",
                        allowEmpty: true),
                    subscribeUnavailableReason: RequiredStringValue(
                        value,
                        "subscribeUnavailableReason",
                        allowEmpty: true)));
            }

            return values;
        }

        private static TerunNormalizedScheduleTuple NormalizedScheduleValue(JToken token)
        {
            var schedule = token as JObject
                           ?? throw new InvalidOperationException(
                               "Terun generation descriptor 'normalizedSchedule' must be a JSON object.");
            var conditionName = RequiredStringValue(
                schedule,
                "conditionMemberKind",
                allowEmpty: true);
            var conditionKind = TerunConditionMemberKind.None;
            if (!string.IsNullOrEmpty(conditionName)
                && !Enum.TryParse(conditionName, ignoreCase: false, out conditionKind))
            {
                throw new InvalidOperationException(
                    "Unknown Terun normalized schedule condition kind: " + conditionName);
            }

            return new TerunNormalizedScheduleTuple(
                RequiredIntValue(schedule, "policy"),
                RequiredBoolValue(schedule, "hasExplicitHz"),
                RequiredFloatValue(schedule, "hz"),
                RequiredFloatValue(schedule, "tolerance"),
                RequiredStringValue(schedule, "onlyIf", allowEmpty: true),
                conditionKind);
        }

        private static int PolicyValue(JObject member)
        {
            var mode = StringValue(member, "policy");
            switch (mode)
            {
                case "":
                case "FixedRate": return (int)TerunPolicy.FixedRate;
                case "Change": return (int)TerunPolicy.Change;
                case "Trigger": return (int)TerunPolicy.Trigger;
                default: throw new InvalidOperationException("Unknown Terun policy: " + mode);
            }
        }
}
}
