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
        private static bool ContainsMessagePackVariant(
            IReadOnlyList<TerunEncodingVariantAvailability> variants)
        {
            foreach (var variant in variants ?? Array.Empty<TerunEncodingVariantAvailability>())
            {
                if (string.Equals(
                        variant.Encoding,
                        TerunGenerationDescriptorConstants.MessagePackEncoding,
                        StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static TerunTypeShape TypeShapeValue(JToken token, string path)
        {
            if (token.Type == JTokenType.Null)
                return null;
            var shape = token as JObject
                        ?? throw new InvalidOperationException(
                            "Terun type shape '" + path + "' must be a JSON object or null.");
            var kindName = RequiredStringValue(shape, "kind");
            if (!Enum.TryParse(kindName, ignoreCase: false, out TerunTypeShapeKind kind))
                throw new InvalidOperationException("Unknown Terun type-shape kind: " + kindName);

            var nullable = RequiredBoolValue(shape, "nullable");
            var canConstruct = RequiredBoolValue(shape, "canConstruct");
            var isValueType = RequiredBoolValue(shape, "isValueType");
            var collectionName = RequiredStringValue(shape, "collectionKind");
            if (!Enum.TryParse(collectionName, ignoreCase: false, out TerunCollectionKind collectionKind))
            {
                throw new InvalidOperationException(
                    "Unknown Terun collection kind: " + collectionName);
            }

            switch (kind)
            {
                case TerunTypeShapeKind.Canonical:
                    return RequireValueTypeIdentity(
                        TerunTypeShape.Canonical(
                            RequiredStringValue(shape, "canonicalType"),
                            nullable),
                        isValueType,
                        path);
                case TerunTypeShapeKind.Enum:
                {
                    var values = new List<TerunEnumValue>();
                    foreach (var valueToken in RequiredArrayValue(shape, "enumValues"))
                    {
                        var value = valueToken as JObject
                                    ?? throw new InvalidOperationException(
                                        "Terun enum values must be JSON objects.");
                        values.Add(new TerunEnumValue(
                            RequiredStringValue(value, "name"),
                            RequiredIntValue(value, "number")));
                    }
                    return RequireValueTypeIdentity(
                        TerunTypeShape.Enum(
                            RequiredStringValue(shape, "typeName"),
                            values,
                            nullable,
                            RequiredStringValue(shape, "canonicalType")),
                        isValueType,
                        path);
                }
                case TerunTypeShapeKind.Object:
                {
                    var fields = new List<TerunTypeField>();
                    foreach (var fieldToken in RequiredArrayValue(shape, "fields"))
                    {
                        var field = fieldToken as JObject
                                    ?? throw new InvalidOperationException(
                                        "Terun type-shape fields must be JSON objects.");
                        var repeatedKindName = RequiredStringValue(field, "collectionKind");
                        if (!Enum.TryParse(
                                repeatedKindName,
                                ignoreCase: false,
                                out TerunCollectionKind repeatedKind))
                        {
                            throw new InvalidOperationException(
                                "Unknown Terun field collection kind: " + repeatedKindName);
                        }

                        fields.Add(new TerunTypeField(
                            RequiredStringValue(field, "jsonName", allowEmpty: true),
                            RequiredStringValue(field, "memberName", allowEmpty: true),
                            TypeShapeValue(
                                RequiredProperty(field, "shape"),
                                path + ".fields[" + fields.Count + "].shape"),
                            RequiredBoolValue(field, "repeated"),
                            repeatedKind,
                            RequiredBoolValue(field, "canAssign"),
                            RequiredBoolValue(field, "nullable")));
                    }
                    return TerunTypeShape.Object(
                        RequiredStringValue(shape, "typeName"),
                        fields,
                        nullable,
                        canConstruct,
                        isValueType);
                }
                case TerunTypeShapeKind.Collection:
                {
                    if (collectionKind == TerunCollectionKind.None)
                    {
                        throw new InvalidOperationException(
                            "Terun collection shape requires a non-empty collection kind.");
                    }

                    return RequireValueTypeIdentity(
                        TerunTypeShape.Collection(
                            collectionKind,
                            TypeShapeValue(
                                RequiredProperty(shape, "elementShape"),
                                path + ".elementShape")
                            ?? throw new InvalidOperationException(
                                "Terun collection shape requires an element shape."),
                            nullable),
                        isValueType,
                        path);
                }
                default:
                    throw new InvalidOperationException(
                        "Unsupported Terun type-shape kind: " + kindName);
            }
        }

        private static TerunTypeShape RequireValueTypeIdentity(
            TerunTypeShape shape,
            bool isValueType,
            string path)
        {
            if (shape.IsValueType != isValueType)
            {
                throw new InvalidOperationException(
                    "Terun type shape '"
                    + path
                    + "' has an inconsistent isValueType value.");
            }
            return shape;
        }

        private static TerunProtobufMetadata ProtobufMetadataValue(JToken token)
        {
            if (token.Type == JTokenType.Null)
                return null;
            var metadata = token as JObject
                           ?? throw new InvalidOperationException(
                               "Terun generation descriptor 'protobuf' must be a JSON object or null.");
            return new TerunProtobufMetadata(
                RequiredIntValue(metadata, "fieldNumber"),
                ProtobufTypeMetadataValue(RequiredProperty(metadata, "type")));
        }

        private static TerunProtobufTypeMetadata ProtobufTypeMetadataValue(JToken token)
        {
            if (token.Type == JTokenType.Null)
                return null;
            var metadata = token as JObject
                           ?? throw new InvalidOperationException(
                               "Terun Protobuf type metadata must be a JSON object or null.");
            var fields = new List<TerunProtobufFieldMetadata>();
            foreach (var fieldToken in RequiredArrayValue(metadata, "fields"))
            {
                var field = fieldToken as JObject
                            ?? throw new InvalidOperationException(
                                "Terun Protobuf field metadata must be a JSON object.");
                fields.Add(new TerunProtobufFieldMetadata(
                    RequiredStringValue(field, "memberName", allowEmpty: true),
                    RequiredStringValue(field, "jsonName", allowEmpty: true),
                    RequiredIntValue(field, "fieldNumber"),
                    ProtobufTypeMetadataValue(RequiredProperty(field, "type")),
                    RequiredBoolValue(field, "presenceOnly"),
                    RequiredBoolValue(field, "presenceUsesHasValue")));
            }
            return new TerunProtobufTypeMetadata(
                RequiredStringValue(metadata, "typeName", allowEmpty: true),
                fields);
        }

        private static JArray RequiredArrayValue(JObject obj, string name)
            => ArrayValue(obj, name, required: true);

        private static string RequiredStringValue(
            JObject obj,
            string name,
            bool allowEmpty = false)
        {
            var token = RequiredProperty(obj, name);
            if (token.Type != JTokenType.String)
            {
                throw new InvalidOperationException(
                    "Terun generation descriptor '" + name + "' must be a JSON string.");
            }
            var value = token.Value<string>() ?? string.Empty;
            if (!allowEmpty && string.IsNullOrEmpty(value))
            {
                throw new InvalidOperationException(
                    "Terun generation descriptor '" + name + "' must not be empty.");
            }
            return value;
        }

        private static bool RequiredBoolValue(JObject obj, string name)
        {
            var token = RequiredProperty(obj, name);
            if (token.Type != JTokenType.Boolean)
            {
                throw new InvalidOperationException(
                    "Terun generation descriptor '" + name + "' must be a JSON boolean.");
            }
            return token.Value<bool>();
        }

        private static int RequiredIntValue(JObject obj, string name)
        {
            var token = RequiredProperty(obj, name);
            if (token.Type != JTokenType.Integer)
            {
                throw new InvalidOperationException(
                    "Terun generation descriptor '" + name + "' must be a JSON integer.");
            }
            return token.Value<int>();
        }

        private static float RequiredFloatValue(JObject obj, string name)
        {
            var token = RequiredProperty(obj, name);
            if (token.Type != JTokenType.Integer && token.Type != JTokenType.Float)
            {
                throw new InvalidOperationException(
                    "Terun generation descriptor '" + name + "' must be a JSON number.");
            }
            return token.Value<float>();
        }

        private static string StringValue(JObject obj, string name)
            => obj.TryGetValue(name, out var token) ? token.Value<string>() ?? string.Empty : string.Empty;

        private static int IntValue(JObject obj, string name)
            => obj.TryGetValue(name, out var token) ? token.Value<int>() : 0;

        private static bool BoolValue(JObject obj, string name)
            => obj.TryGetValue(name, out var token) && token.Value<bool>();

        private static float FloatValue(JObject obj, string name)
        {
            if (!obj.TryGetValue(name, out var token))
                return 0f;
            return token.Value<float>();
        }

        private static IReadOnlyList<string> LegacyPublishTransportIds(
            JObject member,
            int mode)
        {
            if (mode != (int)TerunFlow.Publish
                && mode != (int)TerunFlow.PublishAndSubscribe)
            {
                return null;
            }

            var targets = StringValue(member, "targets");
            if (string.IsNullOrWhiteSpace(targets))
                return null;

            var result = new List<string>();
            foreach (var value in targets.Split(','))
            {
                var mapped = LegacyTransportId(value.Trim());
                if (mapped != null && !result.Contains(mapped))
                    result.Add(mapped);
            }
            return result.AsReadOnly();
        }

        private static string LegacySubscribeTransportId(
            JObject member,
            int mode)
        {
            if (mode != (int)TerunFlow.Subscribe
                && mode != (int)TerunFlow.PublishAndSubscribe)
            {
                return null;
            }

            return LegacyTransportId(StringValue(member, "source"));
        }

        private static string LegacyTransportId(string value)
        {
            switch (value)
            {
                case "":
                case "inherit":
                    return null;
                case "Foxglove":
                    return FoxgloveWebSocketTransport.Id;
                case "Ros2Native":
                    return "unity2foxglove.r2fu";
                case "Ros2Bridge":
                    return "unity2foxglove.ros2bridge";
                default:
                    throw new InvalidOperationException(
                        "Unknown legacy Terun transport: " + value);
            }
        }

        private static int ModeValue(JObject member)
        {
            var mode = StringValue(member, "mode");
            switch (mode)
            {
                case "":
                case "Publish": return (int)TerunFlow.Publish;
                case "Subscribe": return (int)TerunFlow.Subscribe;
                case "PublishAndSubscribe": return (int)TerunFlow.PublishAndSubscribe;
                default: throw new InvalidOperationException("Unknown Terun mode: " + mode);
            }
        }

        private static TerunNamedArgumentPresence? ExplicitArgumentsValue(
            JObject member,
            bool strictV6)
        {
            if (!member.TryGetValue("explicitArguments", out var token))
                return null;

            var result = TerunNamedArgumentPresence.None;
            foreach (var name in (token.Value<string>() ?? string.Empty)
                         .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!Enum.TryParse(
                        name,
                        ignoreCase: false,
                        out TerunNamedArgumentPresence value)
                    || value == TerunNamedArgumentPresence.None)
                {
                    if (!strictV6
                        && (name == "Source"
                            || name == "Targets"
                            || name == "QoS"))
                    {
                        continue;
                    }
                    throw new InvalidOperationException("Unknown Terun explicit argument: " + name);
                }
                result |= value;
            }

            return result;
        }

        private static TerunConditionMemberKind ConditionMemberKindValue(JObject member)
        {
            var name = StringValue(member, "onlyIfMemberKind");
            if (string.IsNullOrEmpty(name))
                return TerunConditionMemberKind.None;
            if (Enum.TryParse(name, ignoreCase: false, out TerunConditionMemberKind value))
                return value;
            throw new InvalidOperationException("Unknown Terun OnlyIf member kind: " + name);
        }
    }
}
