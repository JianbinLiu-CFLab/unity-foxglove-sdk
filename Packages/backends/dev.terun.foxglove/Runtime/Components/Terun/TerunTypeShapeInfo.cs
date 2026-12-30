// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: Runtime DTOs for generated encoding-neutral Terun contract metadata.

using System;
using System.Collections.Generic;

namespace Unity.FoxgloveSDK.Components
{
    public enum TerunTypeShapeInfoKind
    {
        Canonical = 0,
        Object = 1,
        Enum = 2,
        Collection = 3
    }

    public enum TerunCollectionInfoKind
    {
        None = 0,
        Array = 1,
        List = 2,
        Binary = 3
    }

    /// <summary>One checked signed Int32 enum value in a generated Terun shape.</summary>
    public sealed class TerunEnumValueInfo
    {
        public TerunEnumValueInfo(string name, int number)
        {
            Name = name ?? string.Empty;
            Number = number;
        }

        public string Name { get; }
        public int Number { get; }
    }

    /// <summary>One ordered object field in a generated Terun shape.</summary>
    public sealed class TerunTypeFieldInfo
    {
        public TerunTypeFieldInfo(
            string jsonName,
            string memberName,
            TerunTypeShapeInfo typeShape,
            bool repeated = false,
            TerunCollectionInfoKind repeatedCollectionKind = TerunCollectionInfoKind.None,
            bool canAssign = true,
            bool nullable = false)
        {
            JsonName = jsonName ?? string.Empty;
            MemberName = memberName ?? string.Empty;
            Repeated = repeated;
            RepeatedCollectionKind = repeated
                ? repeatedCollectionKind == TerunCollectionInfoKind.None
                    ? TerunCollectionInfoKind.List
                    : repeatedCollectionKind
                : TerunCollectionInfoKind.None;
            if (typeShape == null)
                throw new ArgumentNullException(nameof(typeShape));
            TypeShape = repeated && typeShape.Kind != TerunTypeShapeInfoKind.Collection
                ? new TerunTypeShapeInfo(
                    TerunTypeShapeInfoKind.Collection,
                    string.Empty,
                    string.Empty,
                    false,
                    RepeatedCollectionKind,
                    typeShape,
                    Array.Empty<TerunTypeFieldInfo>(),
                    Array.Empty<TerunEnumValueInfo>())
                : typeShape;
            CanAssign = canAssign;
            Nullable = nullable;
        }

        public string JsonName { get; }
        public string MemberName { get; }
        public TerunTypeShapeInfo TypeShape { get; }
        public bool Repeated { get; }
        public TerunCollectionInfoKind RepeatedCollectionKind { get; }
        public bool CanAssign { get; }
        public bool Nullable { get; }
    }

    /// <summary>
    /// Encoding-neutral recursive shape generated at build time. It is
    /// metadata only and never enables runtime reflection serialization.
    /// </summary>
    public sealed class TerunTypeShapeInfo
    {
        public TerunTypeShapeInfo(
            TerunTypeShapeInfoKind kind,
            string typeName,
            string canonicalType,
            bool nullable,
            TerunCollectionInfoKind collectionKind,
            TerunTypeShapeInfo elementShape,
            IReadOnlyList<TerunTypeFieldInfo> fields,
            IReadOnlyList<TerunEnumValueInfo> enumValues,
            bool canConstruct = true,
            bool isValueType = false)
        {
            Kind = kind;
            TypeName = typeName ?? string.Empty;
            CanonicalType = canonicalType ?? string.Empty;
            Nullable = nullable;
            CollectionKind = collectionKind;
            ElementShape = elementShape;
            Fields = new List<TerunTypeFieldInfo>(
                fields ?? Array.Empty<TerunTypeFieldInfo>()).AsReadOnly();
            EnumValues = new List<TerunEnumValueInfo>(
                enumValues ?? Array.Empty<TerunEnumValueInfo>()).AsReadOnly();
            CanConstruct = canConstruct;
            IsValueType = isValueType;
        }

        public TerunTypeShapeInfoKind Kind { get; }
        public string TypeName { get; }
        public string CanonicalType { get; }
        public bool Nullable { get; }
        public TerunCollectionInfoKind CollectionKind { get; }
        public TerunTypeShapeInfo ElementShape { get; }
        public IReadOnlyList<TerunTypeFieldInfo> Fields { get; }
        public IReadOnlyList<TerunEnumValueInfo> EnumValues { get; }
        public bool CanConstruct { get; }
        public bool IsValueType { get; }
        public bool IsBinary => CollectionKind == TerunCollectionInfoKind.Binary;
    }

    /// <summary>One normalized generated scheduling tuple.</summary>
    public sealed class TerunNormalizedScheduleInfo
    {
        public TerunNormalizedScheduleInfo(
            int policy,
            bool hasExplicitHz,
            float hz,
            float tolerance,
            string onlyIf,
            int conditionMemberKind)
        {
            Policy = policy;
            HasExplicitHz = hasExplicitHz;
            Hz = hz;
            Tolerance = tolerance;
            OnlyIf = onlyIf ?? string.Empty;
            ConditionMemberKind = conditionMemberKind;
        }

        public int Policy { get; }
        public bool HasExplicitHz { get; }
        public float Hz { get; }
        public float Tolerance { get; }
        public string OnlyIf { get; }
        public int ConditionMemberKind { get; }
    }
}
