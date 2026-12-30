// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: Read-only generated Terun topic policy summary for Inspector use.

using Terun;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>One generated Terun topic and the effective session wire contract.</summary>
    public readonly struct TerunTopicSummary
    {
        public TerunTopicSummary(
            string declaringType,
            string topic,
            string direction,
            TerunEncoding declaredEncoding,
            TerunEncoding effectiveEncoding,
            string schemaName,
            string logicalSchemaName = "",
            bool available = true,
            string unavailableDiagnosticId = "",
            string unavailableReason = "")
        {
            DeclaringType = declaringType ?? string.Empty;
            Topic = topic ?? string.Empty;
            Direction = direction ?? string.Empty;
            DeclaredEncoding = declaredEncoding;
            EffectiveEncoding = effectiveEncoding;
            SchemaName = schemaName ?? string.Empty;
            LogicalSchemaName = logicalSchemaName ?? string.Empty;
            Available = available;
            UnavailableDiagnosticId = unavailableDiagnosticId ?? string.Empty;
            UnavailableReason = unavailableReason ?? string.Empty;
        }

        public string DeclaringType { get; }
        public string Topic { get; }
        public string Direction { get; }
        public TerunEncoding DeclaredEncoding { get; }
        public TerunEncoding EffectiveEncoding { get; }
        public string SchemaName { get; }
        public string WireSchemaName => SchemaName;
        public string LogicalSchemaName { get; }
        public bool Available { get; }
        public string UnavailableDiagnosticId { get; }
        public string UnavailableReason { get; }
    }
}
