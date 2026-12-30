// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: Runtime DTO for generated Terun schema field metadata.

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>Generated metadata for one field in a Terun topic contract.</summary>
    public sealed class TerunSchemaFieldInfo
    {
        public string JsonName { get; }
        public string MemberName { get; }
        public string MemberKind { get; }
        public string Type { get; }
        public bool Nullable { get; }
        public bool Array { get; }
        public bool Aggregate { get; }
        public int ProtobufFieldNumber { get; }
        public TerunTypeShapeInfo TypeShape { get; }
        public TerunNormalizedScheduleInfo NormalizedSchedule { get; }

        public TerunSchemaFieldInfo(
            string jsonName,
            string memberName,
            string memberKind,
            string type,
            bool nullable,
            bool array,
            bool aggregate = false,
            int protobufFieldNumber = 0,
            TerunTypeShapeInfo typeShape = null,
            TerunNormalizedScheduleInfo normalizedSchedule = null)
        {
            JsonName = jsonName ?? string.Empty;
            MemberName = memberName ?? string.Empty;
            MemberKind = memberKind ?? string.Empty;
            Type = type ?? string.Empty;
            Nullable = nullable;
            Array = array;
            Aggregate = aggregate;
            ProtobufFieldNumber = protobufFieldNumber;
            TypeShape = typeShape;
            NormalizedSchedule = normalizedSchedule;
        }
    }
}
