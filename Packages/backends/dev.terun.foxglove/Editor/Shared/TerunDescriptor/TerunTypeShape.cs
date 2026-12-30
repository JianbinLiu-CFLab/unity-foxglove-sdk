// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Shared/TerunDescriptor
// Purpose: Represents the encoding-neutral recursive Terun field and DTO contract.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Unity.FoxgloveSDK.Editor
{
    public enum TerunTypeShapeKind
    {
        Canonical = 0,
        Object = 1,
        Enum = 2,
        Collection = 3
    }

    public enum TerunCollectionKind
    {
        None = 0,
        Array = 1,
        List = 2,
        Binary = 3
    }

    public sealed class TerunTypeShape
    {
        private TerunTypeShape(
            TerunTypeShapeKind kind,
            string typeName,
            string canonicalType,
            IReadOnlyList<TerunTypeField> fields,
            IReadOnlyList<TerunEnumValue> enumValues,
            bool nullable,
            TerunCollectionKind collectionKind,
            TerunTypeShape elementShape,
            bool canConstruct,
            bool isValueType)
        {
            Kind = kind;
            TypeName = typeName ?? string.Empty;
            CanonicalType = canonicalType ?? string.Empty;
            Fields = NormalizeObjectFields(
                typeName,
                fields ?? Array.Empty<TerunTypeField>());
            EnumValues = new List<TerunEnumValue>(enumValues ?? Array.Empty<TerunEnumValue>()).AsReadOnly();
            Nullable = nullable;
            CollectionKind = collectionKind;
            ElementShape = elementShape;
            CanConstruct = canConstruct;
            IsValueType = isValueType;
        }

        private static IReadOnlyList<TerunTypeField> NormalizeObjectFields(
            string typeName,
            IEnumerable<TerunTypeField> fields)
        {
            var materialized = fields.ToList();
            var duplicateJsonName = materialized
                .Where(field => field != null)
                .GroupBy(
                    field => field.JsonName ?? string.Empty,
                    StringComparer.Ordinal)
                .FirstOrDefault(group => group.Count() > 1);
            if (duplicateJsonName != null)
            {
                throw new InvalidOperationException(
                    "TERUN616: Terun DTO type '"
                    + (typeName ?? string.Empty)
                    + "' contains duplicate JSON field name '"
                    + duplicateJsonName.Key
                    + "'.");
            }

            return materialized
                .OrderBy(
                    field => UnityComponentOrder(typeName, field?.JsonName),
                    Comparer<int>.Default)
                .ThenBy(field => field?.JsonName ?? string.Empty, StringComparer.Ordinal)
                .ThenBy(field => field?.MemberName ?? string.Empty, StringComparer.Ordinal)
                .ToList()
                .AsReadOnly();
        }

        private static int UnityComponentOrder(string typeName, string jsonName)
        {
            switch (typeName ?? string.Empty)
            {
                case "UnityEngine.Vector2":
                    return ComponentOrder(jsonName, "x", "y");
                case "UnityEngine.Vector3":
                    return ComponentOrder(jsonName, "x", "y", "z");
                case "UnityEngine.Quaternion":
                    return ComponentOrder(jsonName, "x", "y", "z", "w");
                case "UnityEngine.Color":
                    return ComponentOrder(jsonName, "r", "g", "b", "a");
                default:
                    return int.MaxValue;
            }
        }

        private static int ComponentOrder(string value, params string[] orderedNames)
        {
            for (var index = 0; index < orderedNames.Length; index++)
            {
                if (string.Equals(value, orderedNames[index], StringComparison.Ordinal))
                    return index;
            }
            return orderedNames.Length;
        }

        public TerunTypeShapeKind Kind { get; }
        public string TypeName { get; }
        public string CanonicalType { get; }
        public IReadOnlyList<TerunTypeField> Fields { get; }
        public IReadOnlyList<TerunEnumValue> EnumValues { get; }
        public bool Nullable { get; }
        public TerunCollectionKind CollectionKind { get; }
        public TerunTypeShape ElementShape { get; }
        /// <summary>
        /// Whether generated inbound code can create a fresh instance of this
        /// object shape. This is direction-neutral capability evidence; only
        /// Subscribe consumes it.
        /// </summary>
        public bool CanConstruct { get; }
        /// <summary>
        /// Whether the logical CLR value is a non-reference value type.
        /// MessagePack nil legality cannot be inferred from an object-shaped
        /// type name in schema-only clients.
        /// </summary>
        public bool IsValueType { get; }
        public bool IsBinary => CollectionKind == TerunCollectionKind.Binary;

        public static TerunTypeShape Canonical(string canonicalType, bool nullable = false)
        {
            if (string.IsNullOrWhiteSpace(canonicalType))
                throw new ArgumentException("A canonical Terun field type is required.", nameof(canonicalType));
            return new TerunTypeShape(
                TerunTypeShapeKind.Canonical,
                canonicalType,
                canonicalType,
                Array.Empty<TerunTypeField>(),
                Array.Empty<TerunEnumValue>(),
                nullable,
                TerunCollectionKind.None,
                null,
                canConstruct: true,
                isValueType: !string.Equals(
                    canonicalType,
                    "string",
                    StringComparison.Ordinal));
        }

        public static TerunTypeShape Object(
            string typeName,
            IReadOnlyList<TerunTypeField> fields,
            bool nullable = false,
            bool canConstruct = true,
            bool isValueType = false)
        {
            if (string.IsNullOrWhiteSpace(typeName))
                throw new ArgumentException("A Terun DTO type name is required.", nameof(typeName));
            return new TerunTypeShape(
                TerunTypeShapeKind.Object,
                typeName,
                string.Empty,
                fields,
                Array.Empty<TerunEnumValue>(),
                nullable,
                TerunCollectionKind.None,
                null,
                canConstruct,
                isValueType);
        }

        public static TerunTypeShape Enum(
            string typeName,
            IReadOnlyList<TerunEnumValue> values,
            bool nullable = false,
            string underlyingCanonicalType = "int32")
        {
            if (string.IsNullOrWhiteSpace(typeName))
                throw new ArgumentException("A Terun enum type name is required.", nameof(typeName));
            if (string.IsNullOrWhiteSpace(underlyingCanonicalType))
                underlyingCanonicalType = "int32";
            switch (underlyingCanonicalType)
            {
                case "int8":
                case "uint8":
                case "int16":
                case "uint16":
                case "int32":
                case "uint32":
                case "int64":
                case "uint64":
                    break;
                default:
                    throw new ArgumentException(
                        "A Terun enum requires an integer canonical underlying type.",
                        nameof(underlyingCanonicalType));
            }
            return new TerunTypeShape(
                TerunTypeShapeKind.Enum,
                typeName,
                underlyingCanonicalType,
                Array.Empty<TerunTypeField>(),
                values,
                nullable,
                TerunCollectionKind.None,
                null,
                canConstruct: true,
                isValueType: true);
        }

        public static TerunTypeShape Collection(
            TerunCollectionKind collectionKind,
            TerunTypeShape elementShape,
            bool nullable = false)
        {
            if (collectionKind == TerunCollectionKind.None)
                throw new ArgumentOutOfRangeException(nameof(collectionKind));
            if (elementShape == null)
                throw new ArgumentNullException(nameof(elementShape));
            return new TerunTypeShape(
                TerunTypeShapeKind.Collection,
                string.Empty,
                string.Empty,
                Array.Empty<TerunTypeField>(),
                Array.Empty<TerunEnumValue>(),
                nullable,
                collectionKind,
                elementShape,
                canConstruct: true,
                isValueType: false);
        }

        public TerunTypeShape WithNullable(bool nullable = true)
        {
            if (Nullable == nullable)
                return this;
            return new TerunTypeShape(
                Kind,
                TypeName,
                CanonicalType,
                Fields,
                EnumValues,
                nullable,
                CollectionKind,
                ElementShape,
                CanConstruct,
                IsValueType);
        }
    }

    public sealed class TerunTypeField
    {
        public TerunTypeField(
            string jsonName,
            string memberName,
            TerunTypeShape typeShape,
            bool repeated = false,
            TerunCollectionKind repeatedCollectionKind = TerunCollectionKind.None,
            bool canAssign = true,
            bool isNullable = false)
        {
            JsonName = jsonName ?? string.Empty;
            MemberName = memberName ?? string.Empty;
            Repeated = repeated;
            RepeatedCollectionKind = repeated
                ? repeatedCollectionKind == TerunCollectionKind.None
                    ? TerunCollectionKind.List
                    : repeatedCollectionKind
                : TerunCollectionKind.None;
            if (typeShape == null)
                throw new ArgumentNullException(nameof(typeShape));
            TypeShape = repeated && typeShape.Kind != TerunTypeShapeKind.Collection
                ? TerunTypeShape.Collection(
                    RepeatedCollectionKind,
                    typeShape.WithNullable(isNullable))
                : typeShape;
            CanAssign = canAssign;
            IsNullable = isNullable;
        }

        public string JsonName { get; }
        public string MemberName { get; }
        public TerunTypeShape TypeShape { get; }
        public bool Repeated { get; }
        public TerunCollectionKind RepeatedCollectionKind { get; }
        /// <summary>Whether generated inbound code can assign this DTO member.</summary>
        public bool CanAssign { get; }
        /// <summary>Whether this value-type field or repeated element may be absent.</summary>
        public bool IsNullable { get; }
    }

    public sealed class TerunEnumValue
    {
        public TerunEnumValue(string name, int number)
        {
            Name = name ?? string.Empty;
            Number = number;
        }

        public string Name { get; }
        public int Number { get; }
    }

    /// <summary>
    /// Protobuf-only member metadata kept outside the encoding-neutral type
    /// shape. The root override and all nested tag/presence decisions live
    /// here so changing a Protobuf tag cannot change another codec's shape.
    /// </summary>
    public sealed class TerunProtobufMetadata
    {
        public TerunProtobufMetadata(
            int fieldNumber,
            TerunProtobufTypeMetadata typeMetadata = null)
        {
            FieldNumber = fieldNumber;
            TypeMetadata = typeMetadata;
        }

        public int FieldNumber { get; }
        public TerunProtobufTypeMetadata TypeMetadata { get; }

        public static TerunProtobufMetadata FromTypeShape(
            TerunTypeShape shape,
            int fieldNumber = 0)
            => new TerunProtobufMetadata(
                fieldNumber,
                TerunProtobufTypeMetadata.FromTypeShape(shape));
    }

    public sealed class TerunProtobufTypeMetadata
    {
        public TerunProtobufTypeMetadata(
            string typeName,
            IReadOnlyList<TerunProtobufFieldMetadata> fields)
        {
            TypeName = typeName ?? string.Empty;
            Fields = new List<TerunProtobufFieldMetadata>(
                fields ?? Array.Empty<TerunProtobufFieldMetadata>()).AsReadOnly();
        }

        public string TypeName { get; }
        public IReadOnlyList<TerunProtobufFieldMetadata> Fields { get; }

        public TerunProtobufFieldMetadata Find(
            string memberName,
            string jsonName = null)
        {
            foreach (var field in Fields)
            {
                if (string.Equals(field.MemberName, memberName, StringComparison.Ordinal)
                    && (jsonName == null
                        || string.Equals(field.JsonName, jsonName, StringComparison.Ordinal)))
                    return field;
            }
            return null;
        }

        public static TerunProtobufTypeMetadata FromTypeShape(TerunTypeShape shape)
        {
            while (shape != null && shape.Kind == TerunTypeShapeKind.Collection)
                shape = shape.ElementShape;
            if (shape == null || shape.Kind != TerunTypeShapeKind.Object)
                return null;

            var fields = new List<TerunProtobufFieldMetadata>(shape.Fields.Count);
            foreach (var field in shape.Fields)
            {
                fields.Add(new TerunProtobufFieldMetadata(
                    field.MemberName,
                    field.JsonName,
                    fieldNumber: 0,
                    typeMetadata: TerunProtobufTypeMetadata.FromTypeShape(field.TypeShape)));
            }
            return new TerunProtobufTypeMetadata(shape.TypeName, fields);
        }
    }

    public sealed class TerunProtobufFieldMetadata
    {
        public TerunProtobufFieldMetadata(
            string memberName,
            string jsonName = "",
            int fieldNumber = 0,
            TerunProtobufTypeMetadata typeMetadata = null,
            bool presenceOnly = false,
            bool presenceUsesHasValue = false)
        {
            MemberName = memberName ?? string.Empty;
            JsonName = jsonName ?? string.Empty;
            FieldNumber = fieldNumber;
            TypeMetadata = typeMetadata;
            PresenceOnly = presenceOnly;
            PresenceUsesHasValue = presenceUsesHasValue;
        }

        public string MemberName { get; }
        public string JsonName { get; }
        public int FieldNumber { get; }
        public TerunProtobufTypeMetadata TypeMetadata { get; }
        public bool PresenceOnly { get; }
        public bool PresenceUsesHasValue { get; }
    }

    /// <summary>
    /// Projects encoding-neutral Unity object shapes back onto their existing
    /// canonical Protobuf wire contracts. MessagePack and JSON continue to see
    /// the original recursive object shape.
    /// </summary>
    internal static class TerunProtobufTypeShapeProjection
    {
        public static TerunTypeShape ProjectValue(TerunTypeShape shape)
        {
            if (shape == null || shape.Kind != TerunTypeShapeKind.Object)
                return shape;

            string canonicalType;
            switch (shape.TypeName)
            {
                case "UnityEngine.Vector2":
                    canonicalType = "unity.vector2.float32";
                    break;
                case "UnityEngine.Vector3":
                    canonicalType = "unity.vector3.float32";
                    break;
                case "UnityEngine.Quaternion":
                    canonicalType = "unity.quaternion.float32";
                    break;
                case "UnityEngine.Color":
                    canonicalType = "unity.color.float32";
                    break;
                default:
                    return shape;
            }

            return TerunTypeShape.Canonical(canonicalType, shape.Nullable);
        }
    }

    /// <summary>
    /// Stable encoding-neutral shape identity. Callers choose whether
    /// usage-only traits participate: MessagePack reader/writer method
    /// signatures require them, while Protobuf wire identity deliberately
    /// excludes them.
    /// </summary>
    internal static class TerunTypeShapeIdentityFormatter
    {
        public static string Build(
            TerunTypeShape shape,
            bool includeUsageTraits)
        {
            if (TerunTypeShapeDepth.MaximumRelativeDepth(shape)
                > TerunServiceDtoRules.MaxDepth)
            {
                throw new InvalidOperationException(
                    "TERUN616: Terun DTO graph exceeds the maximum supported depth of "
                    + TerunServiceDtoRules.MaxDepth.ToString(
                        CultureInfo.InvariantCulture)
                    + ".");
            }

            var sb = new StringBuilder();
            AppendShape(sb, shape, includeUsageTraits);
            return sb.ToString();
        }

        private static void AppendShape(
            StringBuilder sb,
            TerunTypeShape shape,
            bool includeUsageTraits)
        {
            if (shape == null)
            {
                sb.Append("N");
                return;
            }

            sb.Append("S|kind=")
                .Append(((int)shape.Kind).ToString(CultureInfo.InvariantCulture))
                .Append("|type=");
            AppendLengthPrefixed(sb, shape.TypeName);
            sb.Append("|canonical=");
            AppendLengthPrefixed(sb, shape.CanonicalType);
            sb.Append("|collection=")
                .Append(((int)shape.CollectionKind).ToString(CultureInfo.InvariantCulture));
            if (includeUsageTraits)
            {
                sb.Append("|nullable=")
                    .Append(shape.Nullable ? '1' : '0')
                    .Append("|constructible=")
                    .Append(shape.CanConstruct ? '1' : '0')
                    .Append("|valueType=")
                    .Append(shape.IsValueType ? '1' : '0');
            }
            sb.Append("|fields=")
                .Append(shape.Fields.Count.ToString(CultureInfo.InvariantCulture));
            foreach (var field in shape.Fields)
            {
                sb.Append("|field|json=");
                AppendLengthPrefixed(sb, field.JsonName);
                sb.Append("|member=");
                AppendLengthPrefixed(sb, field.MemberName);
                sb.Append("|repeated=")
                    .Append(field.Repeated ? '1' : '0')
                    .Append("|repeatedCollection=")
                    .Append(((int)field.RepeatedCollectionKind).ToString(CultureInfo.InvariantCulture))
                    .Append("|assignable=")
                    .Append(field.CanAssign ? '1' : '0')
                    .Append("|fieldNullable=")
                    .Append(field.IsNullable ? '1' : '0')
                    .Append("|shape=");
                AppendShape(sb, field.TypeShape, includeUsageTraits);
            }
            sb.Append("|enumValues=")
                .Append(shape.EnumValues.Count.ToString(CultureInfo.InvariantCulture));
            foreach (var value in shape.EnumValues
                         .OrderBy(candidate => candidate.Number)
                         .ThenBy(candidate => candidate.Name, StringComparer.Ordinal))
            {
                sb.Append("|enum|name=");
                AppendLengthPrefixed(sb, value.Name);
                sb.Append("|number=")
                    .Append(value.Number.ToString(CultureInfo.InvariantCulture));
            }
            if (shape.ElementShape != null)
            {
                sb.Append("|element=");
                AppendShape(sb, shape.ElementShape, includeUsageTraits);
            }
            else
            {
                sb.Append("|element=N");
            }
            sb.Append("|end");
        }

        internal static void AppendLengthPrefixed(
            StringBuilder sb,
            string value)
        {
            var normalized = value ?? string.Empty;
            sb.Append(
                    normalized.Length.ToString(
                        CultureInfo.InvariantCulture))
                .Append('#')
                .Append(normalized);
        }
    }

    /// <summary>
    /// Computes the deepest descendant edge below one immutable shape. This
    /// lets memoized builders reapply an absolute graph-depth limit at each
    /// use site instead of trusting the depth where a subtree was first seen.
    /// </summary>
    internal static class TerunTypeShapeDepth
    {
        public static int MaximumRelativeDepth(TerunTypeShape shape)
        {
            if (shape == null)
                return 0;

            var maximum = 0;
            var visits = new Stack<KeyValuePair<TerunTypeShape, int>>();
            var greatestDepth =
                new Dictionary<TerunTypeShape, int>();
            visits.Push(
                new KeyValuePair<TerunTypeShape, int>(shape, 0));
            while (visits.Count > 0)
            {
                var visit = visits.Pop();
                var current = visit.Key;
                var depth = visit.Value;
                if (current == null)
                    continue;
                if (depth > TerunServiceDtoRules.MaxDepth)
                    return depth;
                if (greatestDepth.TryGetValue(current, out var seenDepth)
                    && seenDepth >= depth)
                {
                    continue;
                }

                greatestDepth[current] = depth;
                maximum = Math.Max(maximum, depth);
                if (IsUnityValueShape(current))
                    continue;
                foreach (var field in current.Fields)
                {
                    if (field?.TypeShape != null)
                    {
                        visits.Push(
                            new KeyValuePair<TerunTypeShape, int>(
                                field.TypeShape,
                                depth + 1));
                    }
                }
                if (current.ElementShape != null)
                {
                    visits.Push(
                        new KeyValuePair<TerunTypeShape, int>(
                            current.ElementShape,
                            depth + 1));
                }
            }
            return maximum;
        }

        public static bool IsUnityValueShape(TerunTypeShape shape)
        {
            if (shape == null
                || shape.Kind != TerunTypeShapeKind.Object)
            {
                return false;
            }

            string[] components;
            switch (shape.TypeName)
            {
                case "UnityEngine.Vector2":
                    components = new[] { "x", "y" };
                    break;
                case "UnityEngine.Vector3":
                    components = new[] { "x", "y", "z" };
                    break;
                case "UnityEngine.Quaternion":
                    components = new[] { "x", "y", "z", "w" };
                    break;
                case "UnityEngine.Color":
                    components = new[] { "r", "g", "b", "a" };
                    break;
                default:
                    return false;
            }

            if (shape.Fields.Count != components.Length)
                return false;
            for (var index = 0; index < components.Length; index++)
            {
                var field = shape.Fields[index];
                if (field == null
                    || !string.Equals(
                        field.JsonName,
                        components[index],
                        StringComparison.Ordinal)
                    || !string.Equals(
                        field.MemberName,
                        components[index],
                        StringComparison.Ordinal)
                    || field.Repeated
                    || field.TypeShape == null
                    || field.TypeShape.Kind
                    != TerunTypeShapeKind.Canonical
                    || field.TypeShape.Nullable
                    || !string.Equals(
                        field.TypeShape.CanonicalType,
                        "float32",
                        StringComparison.Ordinal))
                {
                    return false;
                }
            }
            return true;
        }
    }

    /// <summary>
    /// Stable MessagePack code-generation identity. Nullable and
    /// constructibility traits affect generated reader/writer signatures and
    /// therefore cannot share the Protobuf wire identity.
    /// </summary>
    internal static class TerunMessagePackTypeShapeIdentity
    {
        public static string Build(TerunTypeShape shape)
            => TerunTypeShapeIdentityFormatter.Build(
                shape,
                includeUsageTraits: true);
    }

    /// <summary>
    /// Stable Protobuf object identity shared by descriptor and generated-code
    /// emission. Reusing one CLR type name with a different nested wire shape
    /// must fail closed rather than silently reusing the first definition.
    /// </summary>
    internal static class TerunProtobufObjectShapeIdentity
    {
        public static string Build(
            TerunTypeShape shape,
            TerunProtobufTypeMetadata metadata)
        {
            var sb = new StringBuilder();
            sb.Append(TerunTypeShapeIdentityFormatter.Build(
                shape,
                includeUsageTraits: false));
            sb.Append("|protobuf:");
            AppendMetadata(sb, metadata);
            return sb.ToString();
        }

        private static void AppendMetadata(
            StringBuilder sb,
            TerunProtobufTypeMetadata metadata)
        {
            if (metadata == null)
            {
                sb.Append("N");
                return;
            }

            sb.Append("M|type=");
            TerunTypeShapeIdentityFormatter.AppendLengthPrefixed(
                sb,
                metadata.TypeName);
            sb.Append("|fields=")
                .Append(
                    metadata.Fields.Count.ToString(
                        CultureInfo.InvariantCulture));
            foreach (var field in metadata.Fields
                         .OrderBy(candidate => candidate.JsonName, StringComparer.Ordinal)
                         .ThenBy(candidate => candidate.MemberName, StringComparer.Ordinal))
            {
                sb.Append("|field|json=");
                TerunTypeShapeIdentityFormatter.AppendLengthPrefixed(
                    sb,
                    field.JsonName);
                sb.Append("|member=");
                TerunTypeShapeIdentityFormatter.AppendLengthPrefixed(
                    sb,
                    field.MemberName);
                sb.Append("|number=")
                    .Append(field.FieldNumber.ToString(CultureInfo.InvariantCulture))
                    .Append("|presenceOnly=")
                    .Append(field.PresenceOnly ? '1' : '0')
                    .Append("|presenceHasValue=")
                    .Append(field.PresenceUsesHasValue ? '1' : '0')
                    .Append("|type=");
                AppendMetadata(sb, field.TypeMetadata);
            }
            sb.Append("|end");
        }
    }

    /// <summary>
    /// Directional legality rules for the shared type shape. Publish only
    /// needs a readable bounded shape; Subscribe additionally needs every
    /// object to be constructible and every member to be writable.
    /// </summary>
    internal static class TerunMessagePackTypeShapeRules
    {
        public static bool IsPublishSupported(
            TerunTypeShape shape,
            string canonicalType)
            => IsSupported(shape, canonicalType, requireInbound: false, new HashSet<TerunTypeShape>());

        public static bool IsSubscribeSupported(
            TerunTypeShape shape,
            string canonicalType)
            => IsSupported(shape, canonicalType, requireInbound: true, new HashSet<TerunTypeShape>());

        public static bool IsCanonicalSupported(string canonicalType)
        {
            switch (canonicalType)
            {
                case "bool":
                case "int8":
                case "uint8":
                case "int16":
                case "uint16":
                case "int32":
                case "uint32":
                case "int64":
                case "uint64":
                case "float32":
                case "float64":
                case "string":
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsSupported(
            TerunTypeShape shape,
            string canonicalType,
            bool requireInbound,
            ISet<TerunTypeShape> visited)
        {
            if (shape == null)
                return IsCanonicalSupported(canonicalType);
            if (TerunTypeShapeDepth.MaximumRelativeDepth(shape)
                > TerunServiceDtoRules.MaxDepth)
            {
                return false;
            }
            if (!visited.Add(shape))
                return true;

            switch (shape.Kind)
            {
                case TerunTypeShapeKind.Canonical:
                    return IsCanonicalSupported(shape.CanonicalType);
                case TerunTypeShapeKind.Enum:
                    return !string.IsNullOrWhiteSpace(shape.TypeName)
                           && shape.EnumValues.Count > 0;
                case TerunTypeShapeKind.Collection:
                    if (shape.ElementShape == null)
                        return false;
                    if (shape.CollectionKind == TerunCollectionKind.Binary)
                    {
                        return shape.ElementShape.Kind
                               == TerunTypeShapeKind.Canonical
                               && !shape.ElementShape.Nullable
                               && string.Equals(
                                   shape.ElementShape.CanonicalType,
                                   "uint8",
                                   StringComparison.Ordinal);
                    }
                    if (shape.CollectionKind != TerunCollectionKind.Array
                        && shape.CollectionKind != TerunCollectionKind.List)
                    {
                        return false;
                    }
                    if (shape.CollectionKind == TerunCollectionKind.Array
                        && shape.ElementShape.Kind
                        == TerunTypeShapeKind.Canonical
                        && !shape.ElementShape.Nullable
                        && string.Equals(
                            shape.ElementShape.CanonicalType,
                            "uint8",
                            StringComparison.Ordinal))
                    {
                        // byte[] is the locked Binary family. Accepting an
                        // equivalent manual Array<uint8> shape would emit an
                        // array header for the same CLR type.
                        return false;
                    }
                    return shape.ElementShape.Kind
                           != TerunTypeShapeKind.Collection
                           && IsSupported(
                               shape.ElementShape,
                               shape.ElementShape.CanonicalType,
                               requireInbound,
                               visited);
                case TerunTypeShapeKind.Object:
                    if (string.IsNullOrWhiteSpace(shape.TypeName)
                        || IsUnsupportedPrimitiveObject(
                            shape.TypeName)
                        || (IsUnityValueTypeName(shape.TypeName)
                            && (!shape.IsValueType
                                || !TerunTypeShapeDepth.IsUnityValueShape(
                                    shape)))
                        || (requireInbound && !shape.CanConstruct))
                        return false;
                    foreach (var field in shape.Fields)
                    {
                        if (field == null
                            || (requireInbound && !field.CanAssign)
                            || !IsSupported(
                                field.TypeShape,
                                field.TypeShape?.CanonicalType,
                                requireInbound,
                                visited))
                        {
                            return false;
                        }
                    }
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsUnsupportedPrimitiveObject(
            string typeName)
        {
            var name = (typeName ?? string.Empty).Trim();
            const string globalPrefix = "global::";
            if (name.StartsWith(
                    globalPrefix,
                    StringComparison.Ordinal))
            {
                name = name.Substring(globalPrefix.Length);
            }

            switch (name)
            {
                case "char":
                case "Char":
                case "System.Char":
                case "decimal":
                case "Decimal":
                case "System.Decimal":
                case "object":
                case "Object":
                case "System.Object":
                case "DateTime":
                case "System.DateTime":
                case "DateTimeOffset":
                case "System.DateTimeOffset":
                case "Guid":
                case "System.Guid":
                case "TimeSpan":
                case "System.TimeSpan":
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsUnityValueTypeName(string typeName)
        {
            switch (typeName ?? string.Empty)
            {
                case "UnityEngine.Vector2":
                case "UnityEngine.Vector3":
                case "UnityEngine.Quaternion":
                case "UnityEngine.Color":
                    return true;
                default:
                    return false;
            }
        }
    }

    internal static class TerunLogicalSchemaNameResolver
    {
        internal static string ResolveMember(
            string schemaName,
            TerunTypeShape shape)
        {
            var explicitName = (schemaName ?? string.Empty).Trim();
            if (explicitName.Length > 0)
                return explicitName;
            while (shape != null
                   && shape.Kind == TerunTypeShapeKind.Collection)
            {
                shape = shape.ElementShape;
            }
            return (shape?.TypeName ?? string.Empty).Trim();
        }
    }
}
