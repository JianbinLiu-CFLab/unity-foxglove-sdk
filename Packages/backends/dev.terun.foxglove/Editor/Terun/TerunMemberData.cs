// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Terun
// Purpose: Provider-neutral reflection member data for physical generation.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Unity.FoxgloveSDK.Editor
{
    public static partial class TerunCodeGenerator
    {
        public sealed class MemberData
        {
            public readonly string MemberName;
            public readonly string MemberKind;
            public readonly string RawTypeName;
            public readonly string EmissionTypeName;
            public readonly bool IsValueType;
            public readonly bool IsArray;
            public readonly string ElementTypeName;
            public readonly string Topic;
            public readonly string SchemaName;
            public readonly string ClassName;
            public readonly string Ns;
            public readonly float Hz;
            public readonly int Policy;
            public readonly int Mode;
            public readonly int Encoding;
            public readonly IReadOnlyList<string> PublishTransportIds;
            public readonly string SubscribeTransportId;
            public readonly int Reliability;
            public readonly int Durability;
            public readonly int History;
            public readonly int Depth;
            public readonly int ProtobufFieldNumber;
            public readonly TerunTypeShape TypeShape;
            public readonly float Tolerance;
            public readonly int RawMemberOrder;
            public readonly string ConditionalSymbols;
            public readonly string OnlyIf;
            public readonly TerunConditionMemberKind ConditionMemberKind;
            public readonly TerunNamedArgumentPresence NamedArgumentPresence;
            public readonly bool IsAggregateMember;
            public readonly string JsonFieldName;
            public readonly bool IsStream;
            public readonly bool GeneratesWebSocketCodec;

            public MemberData(
                string name,
                Type type,
                string memberKind,
                string ns,
                string className,
                string topic,
                float hz,
                string schema,
                int policy = 1,
                float tolerance = 0f,
                int rawMemberOrder = -1,
                string conditionalSymbols = "",
                string onlyIf = "",
                bool isAggregateMember = false,
                string jsonFieldName = "",
                int mode = 1,
                int encoding = 0,
                int protobufFieldNumber = 0,
                TerunNamedArgumentPresence namedArgumentPresence =
                    TerunNamedArgumentPresence.None,
                TerunConditionMemberKind conditionMemberKind =
                    TerunConditionMemberKind.None,
                int reliability = 0,
                int durability = 0,
                int history = 0,
                int depth = 0,
                IReadOnlyList<string> publishTransportIds = null,
                string subscribeTransportId = null)
            {
                IsStream = IsTerunStreamType(type);
                if (IsStream)
                    type = type.GetGenericArguments()[0];
                MemberName = name ?? string.Empty;
                MemberKind = memberKind ?? "field";
                RawTypeName = type?.FullName ?? type?.Name ?? string.Empty;
                EmissionTypeName =
                    TerunEmissionTypeNameFormatter.FromReflectionType(
                        type);
                IsValueType = type?.IsValueType == true;
                IsArray = TryGetArrayElementType(
                    type,
                    out var elementType);
                ElementTypeName =
                    elementType == null
                        ? string.Empty
                        : TerunEmissionTypeNameFormatter
                            .ReflectionIdentityName(elementType);
                Ns = ns ?? string.Empty;
                ClassName = className ?? string.Empty;
                Topic = topic ?? string.Empty;
                Hz = hz;
                SchemaName = schema ?? string.Empty;
                Policy = policy;
                Mode = mode;
                Encoding = encoding;
                PublishTransportIds = CopyTransportIds(
                    publishTransportIds);
                SubscribeTransportId = subscribeTransportId;
                Reliability = reliability;
                Durability = durability;
                History = history;
                Depth = depth;
                ProtobufFieldNumber = protobufFieldNumber;
                TypeShape = TryBuildTypeShape(type);
                Tolerance = tolerance;
                RawMemberOrder = rawMemberOrder;
                ConditionalSymbols = conditionalSymbols ?? string.Empty;
                OnlyIf = onlyIf ?? string.Empty;
                ConditionMemberKind = conditionMemberKind;
                NamedArgumentPresence = namedArgumentPresence;
                IsAggregateMember = isAggregateMember;
                JsonFieldName = jsonFieldName ?? string.Empty;
                GeneratesWebSocketCodec =
                    ResolvesAnyDirectionToWebSocket(
                        mode,
                        PublishTransportIds,
                        SubscribeTransportId);
            }

            public MemberData(
                string name,
                string rawType,
                string topic,
                float hz,
                string schema,
                int policy = 1,
                float tolerance = 0f,
                int rawMemberOrder = -1,
                string conditionalSymbols = "",
                string onlyIf = "",
                bool isAggregateMember = false,
                string jsonFieldName = "",
                int mode = 1,
                int encoding = 0,
                int protobufFieldNumber = 0,
                TerunNamedArgumentPresence namedArgumentPresence =
                    TerunNamedArgumentPresence.None,
                TerunConditionMemberKind conditionMemberKind =
                    TerunConditionMemberKind.None,
                int reliability = 0,
                int durability = 0,
                int history = 0,
                int depth = 0,
                IReadOnlyList<string> publishTransportIds = null,
                string subscribeTransportId = null)
            {
                if (LooksLikeArrayType(rawType))
                {
                    throw new ArgumentException(
                        "Raw collection type strings are ambiguous; use the Type-based constructor.",
                        nameof(rawType));
                }

                MemberName = name ?? string.Empty;
                MemberKind = "field";
                RawTypeName = rawType ?? string.Empty;
                EmissionTypeName =
                    TerunEmissionTypeNameFormatter
                        .NormalizeCSharpTypeName(rawType);
                IsValueType = false;
                IsArray = false;
                ElementTypeName = string.Empty;
                Topic = topic ?? string.Empty;
                Hz = hz;
                SchemaName = schema ?? string.Empty;
                Ns = string.Empty;
                ClassName = string.Empty;
                Policy = policy;
                Mode = mode;
                Encoding = encoding;
                PublishTransportIds = CopyTransportIds(
                    publishTransportIds);
                SubscribeTransportId = subscribeTransportId;
                Reliability = reliability;
                Durability = durability;
                History = history;
                Depth = depth;
                ProtobufFieldNumber = protobufFieldNumber;
                TypeShape = null;
                Tolerance = tolerance;
                RawMemberOrder = rawMemberOrder;
                ConditionalSymbols = conditionalSymbols ?? string.Empty;
                OnlyIf = onlyIf ?? string.Empty;
                ConditionMemberKind = conditionMemberKind;
                NamedArgumentPresence = namedArgumentPresence;
                IsAggregateMember = isAggregateMember;
                JsonFieldName = jsonFieldName ?? string.Empty;
                IsStream = false;
                GeneratesWebSocketCodec =
                    ResolvesAnyDirectionToWebSocket(
                        mode,
                        PublishTransportIds,
                        SubscribeTransportId);
            }

            public TerunManifestMember ToManifestMember()
            {
                var model =
                    TerunReflectionGenerationModelLowerer.Lower(
                        new[] { ToReflectionMember() });
                if (model.Types.Count != 1
                    || model.Types[0].Members.Count != 1)
                {
                    throw new InvalidOperationException(
                        "Expected one normalized Terun member.");
                }

                return TerunManifestMember.FromGenerationMember(
                    model.Types[0].Members[0]);
            }

            public TerunReflectionGenerationMember ToReflectionMember()
                => new TerunReflectionGenerationMember(
                    Ns,
                    ClassName,
                    MemberName,
                    MemberKind,
                    RawTypeName,
                    EmissionTypeName,
                    IsValueType,
                    IsArray,
                    ElementTypeName,
                    Topic,
                    SchemaName,
                    Hz,
                    Policy,
                    Tolerance,
                    RawMemberOrder,
                    ConditionalSymbols,
                    OnlyIf,
                    IsAggregateMember,
                    JsonFieldName,
                    Mode,
                    Encoding,
                    ProtobufFieldNumber,
                    TypeShape,
                    GeneratesWebSocketCodec,
                    NamedArgumentPresence,
                    ConditionMemberKind,
                    IsStream,
                    PublishTransportIds,
                    SubscribeTransportId,
                    Reliability,
                    Durability,
                    History,
                    Depth);

            private static bool IsTerunStreamType(Type type)
                => type != null
                   && type.IsGenericType
                   && type.GetGenericTypeDefinition()
                   == typeof(TerunStream<>);
        }

        private static bool TryGetArrayElementType(
            Type type,
            out Type elementType)
        {
            if (type != null
                && type.IsArray
                && type.GetArrayRank() == 1)
            {
                elementType = type.GetElementType();
                return elementType != null;
            }

            if (type?.IsGenericType == true)
            {
                var definition = type.GetGenericTypeDefinition();
                if (definition == typeof(List<>)
                    || definition == typeof(IReadOnlyList<>)
                    || definition == typeof(IList<>))
                {
                    elementType = type.GetGenericArguments()[0];
                    return true;
                }
            }

            elementType = null;
            return false;
        }

        private static bool LooksLikeArrayType(string rawType)
        {
            var text = rawType ?? string.Empty;
            return text.EndsWith("[]", StringComparison.Ordinal)
                   || text.IndexOf(
                       "List<",
                       StringComparison.Ordinal) >= 0
                   || text.IndexOf(
                       "IList<",
                       StringComparison.Ordinal) >= 0
                   || text.IndexOf(
                       "IReadOnlyList<",
                       StringComparison.Ordinal) >= 0;
        }

        private static IReadOnlyList<TerunAttributeSnapshot>
            ReadTerunAttributeSnapshots(MemberInfo member)
        {
            var result = new List<TerunAttributeSnapshot>();
            foreach (var data in
                     CustomAttributeData.GetCustomAttributes(member))
            {
                if (data.AttributeType != typeof(TerunAttribute))
                    continue;
                var snapshot = new TerunAttributeSnapshot(
                    ReadConstructorString(data, 0),
                    (int)TerunFlow.Publish);
                ApplyNamedArguments(data, snapshot);
                result.Add(snapshot);
            }

            return result;
        }

        private static TerunMessageAttributeSnapshot
            ReadTerunMessageAttributeSnapshot(Type type)
        {
            foreach (var data in
                     CustomAttributeData.GetCustomAttributes(type))
            {
                if (data.AttributeType
                    != typeof(TerunMessageAttribute))
                    continue;
                var snapshot =
                    new TerunMessageAttributeSnapshot(
                        ReadConstructorString(data, 0));
                ApplyNamedArguments(data, snapshot);
                return snapshot;
            }

            return null;
        }

        private static TerunNamedArgumentPresence
            ReadTerunFieldPresence(MemberInfo member)
        {
            foreach (var data in
                     CustomAttributeData.GetCustomAttributes(member))
            {
                if (data.AttributeType
                    != typeof(TerunFieldAttribute))
                    continue;
                if (data.NamedArguments.Any(
                        argument => string.Equals(
                            argument.MemberName,
                            "ProtobufFieldNumber",
                            StringComparison.Ordinal)))
                {
                    return TerunNamedArgumentPresence
                        .ProtobufFieldNumber;
                }
            }

            return TerunNamedArgumentPresence.None;
        }

        private static void ApplyNamedArguments(
            CustomAttributeData data,
            TerunAttributeSnapshot snapshot)
        {
            foreach (var argument in data.NamedArguments)
            {
                switch (argument.MemberName)
                {
                    case "Hz":
                        snapshot.Hz =
                            Convert.ToSingle(
                                argument.TypedValue.Value);
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence.Hz;
                        break;
                    case "Tolerance":
                        snapshot.Tolerance =
                            Convert.ToSingle(
                                argument.TypedValue.Value);
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence.Tolerance;
                        break;
                    case "OnlyIf":
                        snapshot.OnlyIf =
                            argument.TypedValue.Value as string
                            ?? string.Empty;
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence.OnlyIf;
                        break;
                    case "SchemaName":
                        snapshot.SchemaName =
                            argument.TypedValue.Value as string
                            ?? string.Empty;
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence.SchemaName;
                        break;
                    case "Policy":
                        snapshot.Policy =
                            Convert.ToInt32(
                                argument.TypedValue.Value);
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence.Policy;
                        break;
                    case "Mode":
                        snapshot.Mode =
                            Convert.ToInt32(
                                argument.TypedValue.Value);
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence.Mode;
                        break;
                    case "Encoding":
                        snapshot.Encoding =
                            Convert.ToInt32(
                                argument.TypedValue.Value);
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence.Encoding;
                        break;
                    case "PublishTransportIds":
                        snapshot.PublishTransportIds =
                            ReadStringArray(argument.TypedValue);
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence
                                .PublishTransportIds;
                        break;
                    case "SubscribeTransportId":
                        snapshot.SubscribeTransportId =
                            argument.TypedValue.Value as string;
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence
                                .SubscribeTransportId;
                        break;
                    case "Reliability":
                        snapshot.Reliability =
                            Convert.ToInt32(
                                argument.TypedValue.Value);
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence.Reliability;
                        break;
                    case "Durability":
                        snapshot.Durability =
                            Convert.ToInt32(
                                argument.TypedValue.Value);
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence.Durability;
                        break;
                    case "History":
                        snapshot.History =
                            Convert.ToInt32(
                                argument.TypedValue.Value);
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence.History;
                        break;
                    case "Depth":
                        snapshot.Depth =
                            Convert.ToInt32(
                                argument.TypedValue.Value);
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence.Depth;
                        break;
                    case "ProtobufFieldNumber":
                        snapshot.ProtobufFieldNumber =
                            Convert.ToInt32(
                                argument.TypedValue.Value);
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence
                                .ProtobufFieldNumber;
                        break;
                }
            }
        }

        private static void ApplyNamedArguments(
            CustomAttributeData data,
            TerunMessageAttributeSnapshot snapshot)
        {
            foreach (var argument in data.NamedArguments)
            {
                switch (argument.MemberName)
                {
                    case "Hz":
                        snapshot.Hz =
                            Convert.ToSingle(
                                argument.TypedValue.Value);
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence.Hz;
                        break;
                    case "Tolerance":
                        snapshot.Tolerance =
                            Convert.ToSingle(
                                argument.TypedValue.Value);
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence.Tolerance;
                        break;
                    case "OnlyIf":
                        snapshot.OnlyIf =
                            argument.TypedValue.Value as string
                            ?? string.Empty;
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence.OnlyIf;
                        break;
                    case "SchemaName":
                        snapshot.SchemaName =
                            argument.TypedValue.Value as string
                            ?? string.Empty;
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence.SchemaName;
                        break;
                    case "Policy":
                        snapshot.Policy =
                            Convert.ToInt32(
                                argument.TypedValue.Value);
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence.Policy;
                        break;
                    case "Encoding":
                        snapshot.Encoding =
                            Convert.ToInt32(
                                argument.TypedValue.Value);
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence.Encoding;
                        break;
                    case "PublishTransportIds":
                        snapshot.PublishTransportIds =
                            ReadStringArray(argument.TypedValue);
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence
                                .PublishTransportIds;
                        break;
                    case "Reliability":
                        snapshot.Reliability =
                            Convert.ToInt32(
                                argument.TypedValue.Value);
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence.Reliability;
                        break;
                    case "Durability":
                        snapshot.Durability =
                            Convert.ToInt32(
                                argument.TypedValue.Value);
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence.Durability;
                        break;
                    case "History":
                        snapshot.History =
                            Convert.ToInt32(
                                argument.TypedValue.Value);
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence.History;
                        break;
                    case "Depth":
                        snapshot.Depth =
                            Convert.ToInt32(
                                argument.TypedValue.Value);
                        snapshot.NamedArgumentPresence |=
                            TerunNamedArgumentPresence.Depth;
                        break;
                }
            }
        }

        private static string ReadConstructorString(
            CustomAttributeData data,
            int index)
            => data.ConstructorArguments.Count > index
                ? data.ConstructorArguments[index].Value as string
                  ?? string.Empty
                : string.Empty;

        private static string[] ReadStringArray(
            CustomAttributeTypedArgument argument)
        {
            if (argument.Value == null)
                return null;
            if (!(argument.Value
                  is IList<CustomAttributeTypedArgument> values))
                return Array.Empty<string>();
            var result = new string[values.Count];
            for (var index = 0; index < result.Length; index++)
                result[index] = values[index].Value as string;
            return result;
        }

        private sealed class TerunAttributeSnapshot
        {
            public TerunAttributeSnapshot(string topic, int mode)
            {
                Topic = topic ?? string.Empty;
                Mode = mode;
            }

            public readonly string Topic;
            public float Hz = -1f;
            public float Tolerance;
            public string OnlyIf = string.Empty;
            public string SchemaName = string.Empty;
            public int Policy = (int)TerunPolicy.FixedRate;
            public int Mode;
            public int Encoding;
            public string[] PublishTransportIds;
            public string SubscribeTransportId;
            public int Reliability;
            public int Durability;
            public int History;
            public int Depth;
            public int ProtobufFieldNumber;
            public TerunNamedArgumentPresence NamedArgumentPresence;
        }

        private sealed class TerunMessageAttributeSnapshot
        {
            public TerunMessageAttributeSnapshot(string topic)
            {
                Topic = topic ?? string.Empty;
            }

            public readonly string Topic;
            public float Hz = -1f;
            public float Tolerance;
            public string OnlyIf = string.Empty;
            public string SchemaName = string.Empty;
            public int Policy = (int)TerunPolicy.FixedRate;
            public int Encoding;
            public string[] PublishTransportIds;
            public int Reliability;
            public int Durability;
            public int History;
            public int Depth;
            public TerunNamedArgumentPresence NamedArgumentPresence;
        }

        private static TerunTypeShape TryBuildTypeShape(Type type)
        {
            try
            {
                return type == null
                    ? null
                    : TerunReflectionTypeShapeBuilder.Build(type);
            }
            catch (ArgumentException)
            {
                return null;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        private static IReadOnlyList<string> CopyTransportIds(
            IReadOnlyList<string> values)
            => values == null
                ? null
                : Array.AsReadOnly(
                    values
                        .Select(
                            value =>
                                new TerunTransportId(value).Value)
                        .OrderBy(
                            value => value,
                            StringComparer.Ordinal)
                        .ToArray());

        private static bool ResolvesAnyDirectionToWebSocket(
            int mode,
            IReadOnlyList<string> publishTransportIds,
            string subscribeTransportId)
        {
            var publishes = mode == 1 || mode == 3;
            var subscribes = mode == 2 || mode == 3;
            var publishUsesWebSocket =
                publishes
                && (publishTransportIds == null
                    || publishTransportIds.Contains(
                        FoxgloveWebSocketTransport.Id,
                        StringComparer.Ordinal));
            var subscribeUsesWebSocket =
                subscribes
                && (subscribeTransportId == null
                    || string.Equals(
                        subscribeTransportId,
                        FoxgloveWebSocketTransport.Id,
                        StringComparison.Ordinal));
            return publishUsesWebSocket || subscribeUsesWebSocket;
        }
    }
}
