// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Shared/TerunManifest
// Purpose: Extracted from TerunManifestModel.cs (TerunManifestContract, TerunManifestField).

using System;
using System.Collections.Generic;
using System.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Unity.FoxgloveSDK.Editor
{
    public sealed class TerunManifestContract
    {
        public string DeclaringType { get; }
        public string Topic { get; }
        public string SchemaName { get; }
        public string WireSchemaName => SchemaName;
        public string LogicalSchemaName { get; }
        public string Encoding { get; }
        public bool IncludesTransportSelection { get; }
        public IReadOnlyList<string> PublishTransportIds { get; }
        public string SubscribeTransportId { get; }
        public string ContractHash { get; }
        public string BindingHash { get; }
        public string PolicyHash { get; }
        public string Flow { get; }
        public IReadOnlyList<TerunManifestField> Fields { get; }
        public TerunManifestPolicy Policy { get; }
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

        public TerunManifestContract(
            string declaringType,
            string topic,
            string schemaName,
            string encoding,
            string contractHash,
            string bindingHash,
            string policyHash,
            IReadOnlyList<TerunManifestField> fields,
            TerunManifestPolicy policy,
            string flow = "Publish",
            string logicalSchemaName = "",
            bool publishAvailable = true,
            bool subscribeAvailable = true,
            string unavailableDiagnosticId = "",
            string unavailableReason = "",
            string publishUnavailableDiagnosticId = null,
            string publishUnavailableReason = null,
            string subscribeUnavailableDiagnosticId = null,
            string subscribeUnavailableReason = null,
            bool includesTransportSelection = false,
            IReadOnlyList<string> publishTransportIds = null,
            string subscribeTransportId = null)
        {
            DeclaringType = declaringType ?? string.Empty;
            Topic = topic ?? string.Empty;
            SchemaName = schemaName ?? string.Empty;
            LogicalSchemaName = logicalSchemaName ?? string.Empty;
            Encoding = encoding ?? string.Empty;
            IncludesTransportSelection = includesTransportSelection;
            PublishTransportIds = publishTransportIds == null
                ? null
                : Array.AsReadOnly(
                    publishTransportIds
                        .OrderBy(
                            value => value,
                            StringComparer.Ordinal)
                        .ToArray());
            SubscribeTransportId = subscribeTransportId;
            ContractHash = contractHash ?? string.Empty;
            BindingHash = bindingHash ?? string.Empty;
            PolicyHash = policyHash ?? string.Empty;
            Flow = string.IsNullOrWhiteSpace(flow)
                ? "Publish"
                : flow;
            Fields = new List<TerunManifestField>(
                    fields
                    ?? Array.Empty<TerunManifestField>())
                .AsReadOnly();
            Policy =
                policy
                ?? throw new ArgumentNullException(nameof(policy));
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

        private static string SharedUnavailableValue(
            bool publishAvailable,
            string publishValue,
            bool subscribeAvailable,
            string subscribeValue)
        {
            if (publishAvailable)
                return subscribeAvailable
                    ? string.Empty
                    : subscribeValue;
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

    public sealed class TerunManifestField
    {
        public string JsonName { get; }
        public string MemberName { get; }
        public string MemberKind { get; }
        public string Type { get; }
        public bool Nullable { get; }
        public bool Array { get; }
        public bool Aggregate { get; }
        public TerunProtobufMetadata ProtobufMetadata { get; }
        public TerunTypeShape TypeShape { get; }
        public TerunNormalizedScheduleTuple NormalizedSchedule { get; }

        public TerunManifestField(
            string jsonName,
            string memberName,
            string memberKind,
            string type,
            bool nullable,
            bool array,
            bool aggregate = false,
            int protobufFieldNumber = 0,
            TerunTypeShape typeShape = null,
            TerunNormalizedScheduleTuple normalizedSchedule = null,
            TerunProtobufMetadata protobufMetadata = null)
        {
            JsonName = jsonName ?? string.Empty;
            MemberName = memberName ?? string.Empty;
            MemberKind = memberKind ?? string.Empty;
            Type = type ?? string.Empty;
            Nullable = nullable;
            Array = array;
            Aggregate = aggregate;
            TypeShape = typeShape;
            ProtobufMetadata =
                protobufMetadata
                ?? (protobufFieldNumber == 0
                    ? null
                    : TerunProtobufMetadata.FromTypeShape(
                        typeShape,
                        protobufFieldNumber));
            NormalizedSchedule = normalizedSchedule;
        }
    }
}
