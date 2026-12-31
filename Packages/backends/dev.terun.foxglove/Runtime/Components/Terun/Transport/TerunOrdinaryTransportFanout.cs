// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun/Transport
// Purpose: Extracted from TerunTransportContributions.cs (TerunOrdinaryPayloadRequest, TerunOrdinaryPayloadContribution, ITerunOrdinaryPayloadMapper, ITerunOrdinaryValueSession, TerunOrdinaryTransportFanoutResult, TerunOrdinaryTransportFanout).

using System;
using System.Collections.Generic;
using Unity.FoxgloveSDK.IO;

namespace Unity.FoxgloveSDK.Components
{
    public readonly struct TerunOrdinaryPayloadRequest
    {
        public TerunOrdinaryPayloadRequest(
            string stablePublisherId,
            string topic,
            string logicalSchemaName,
            object value,
            ulong logTimeNs,
            ulong sequence,
            TerunDeliveryPolicy deliveryPolicy)
            : this(stablePublisherId, topic, logicalSchemaName, value, logTimeNs, sequence, deliveryPolicy, false)
        {
        }

        public TerunOrdinaryPayloadRequest(
            string stablePublisherId,
            string topic,
            string logicalSchemaName,
            object value,
            ulong logTimeNs,
            ulong sequence,
            TerunDeliveryPolicy deliveryPolicy,
            bool unityLeftHanded)
        {
            UnityLeftHanded = unityLeftHanded;
            if (string.IsNullOrWhiteSpace(stablePublisherId))
                throw new ArgumentException(
                    "Stable publisher ID cannot be empty.",
                    nameof(stablePublisherId));
            if (string.IsNullOrWhiteSpace(topic))
                throw new ArgumentException("Topic cannot be empty.", nameof(topic));

            StablePublisherId = stablePublisherId;
            Topic = topic;
            LogicalSchemaName = logicalSchemaName ?? string.Empty;
            Value = value ?? throw new ArgumentNullException(nameof(value));
            LogTimeNs = logTimeNs;
            Sequence = sequence;
            DeliveryPolicy = deliveryPolicy;
        }

        public string StablePublisherId { get; }
        public string Topic { get; }
        public string LogicalSchemaName { get; }
        public object Value { get; }
        public bool UnityLeftHanded { get; }
        public ulong LogTimeNs { get; }
        public ulong Sequence { get; }
        public TerunDeliveryPolicy DeliveryPolicy { get; }
    }

    public readonly struct TerunOrdinaryPayloadContribution
    {
        public TerunOrdinaryPayloadContribution(
            string logicalSchemaName,
            ReadOnlyMemory<byte> payload,
            string messageEncoding,
            string schemaEncoding)
        {
            LogicalSchemaName = logicalSchemaName ?? string.Empty;
            Payload = payload;
            MessageEncoding = messageEncoding ?? string.Empty;
            SchemaEncoding = schemaEncoding ?? string.Empty;
        }

        public string LogicalSchemaName { get; }
        public ReadOnlyMemory<byte> Payload { get; }
        public string MessageEncoding { get; }
        public string SchemaEncoding { get; }
    }

    public interface ITerunOrdinaryPayloadMapper
    {
        string StableMapperId { get; }

        bool TryMap(
            in TerunOrdinaryPayloadRequest request,
            out TerunOrdinaryPayloadContribution contribution,
            out string reason);
    }

    public interface ITerunOrdinaryValueSession : ITerunOrdinaryPayloadMapper
    {
        bool HasOrdinaryDemand(Type valueType);

        /// <summary>Consume the borrowed value synchronously. Return false to use normal payload mapping.</summary>
        bool TryPublishOrdinaryValue(
            in TerunOrdinaryPayloadRequest request,
            out TerunTransportPublishResult result);
    }

    /// <summary>Allocation-free aggregate for one ordinary-publisher Provider fanout.</summary>
    public readonly struct TerunOrdinaryTransportFanoutResult
    {
        internal TerunOrdinaryTransportFanoutResult(
            int matched,
            int accepted,
            int rejected,
            int unavailable,
            int failed)
        {
            Matched = matched;
            Accepted = accepted;
            Rejected = rejected;
            Unavailable = unavailable;
            Failed = failed;
        }

        public int Matched { get; }
        public int Accepted { get; }
        public int Rejected { get; }
        public int Unavailable { get; }
        public int Failed { get; }
        public bool AnyAccepted => Accepted > 0;
        public bool AllAccepted => Matched > 0 && Accepted == Matched;
    }

    internal static class TerunOrdinaryTransportFanout
    {
        internal static bool SelectsFoxglove(TerunTransportSessionSnapshot snapshot)
            => snapshot == null || IsSelected(FoxgloveWebSocketTransport.TransportId,
                snapshot.InheritedPublishIds ?? snapshot.PublishTransportIds);

        internal static bool HasDemand(TerunTransportSessionSnapshot snapshot, Type valueType, bool typedOnly = false)
        {
            if (snapshot == null)
                return false;

            bool demand = false;
            var sessions = snapshot.PublishTransports;
            for (var index = 0; index < sessions.Count; index++)
            {
                var session = sessions[index];
                if (!(session is ITerunOrdinaryPayloadMapper)
                    || !IsSelected(session.Id, snapshot.InheritedPublishIds))
                    continue;
                try
                {
                    demand |= session is ITerunOrdinaryValueSession typed
                        ? typed.HasOrdinaryDemand(valueType)
                        : !typedOnly;
                }
                catch (Exception exception)
                {
                    TerunProviderDiagnostics.Record(session.Id.Value, "Demand", exception, session.Generation, "");
                }
            }
            return demand;
        }

        internal static TerunOrdinaryTransportFanoutResult Publish(
            IReadOnlyList<ITerunTransportSession> sessions,
            in TerunOrdinaryPayloadRequest request)
            => Publish(sessions, inheritedTransportIds: null, in request);

        internal static TerunOrdinaryTransportFanoutResult PublishTyped(
            TerunTransportSessionSnapshot snapshot, in TerunOrdinaryPayloadRequest request)
            => Publish(snapshot?.PublishTransports, snapshot?.InheritedPublishIds, in request, typedOnly: true);

        internal static TerunOrdinaryTransportFanoutResult Publish(
            IReadOnlyList<ITerunTransportSession> sessions,
            IReadOnlyList<TerunTransportId> inheritedTransportIds,
            in TerunOrdinaryPayloadRequest request,
            bool typedOnly = false)
        {
            var matched = 0;
            var accepted = 0;
            var rejected = 0;
            var unavailable = 0;
            var failed = 0;
            if (sessions == null)
            {
                return new TerunOrdinaryTransportFanoutResult(
                    0,
                    0,
                    0,
                    0,
                    0);
            }

            for (var index = 0; index < sessions.Count; index++)
            {
                var session = sessions[index];
                if (!(session is ITerunOrdinaryPayloadMapper mapper)
                    || (typedOnly && !(session is ITerunOrdinaryValueSession)))
                    continue;
                if (!IsSelected(session.Id, inheritedTransportIds))
                    continue;
                matched++;
                TerunTransportPublishResult result;
                try
                {
                    if (!(mapper is ITerunOrdinaryValueSession typed)
                        || !typed.TryPublishOrdinaryValue(in request, out result))
                    {
                        result = PublishPayload(session, mapper, in request);
                    }
                }
                catch (Exception exception)
                {
                    if (session is ITerunTransportSession providerSession)
                        TerunProviderDiagnostics.Record(
                            providerSession.Id.Value,
                            "Publish",
                            exception,
                            providerSession.Generation,
                            request.Topic);
                    result =
                        TerunTransportPublishResult.Failed(
                            exception.Message);
                }

                switch (result.State)
                {
                    case TerunTransportRouteResultState.Accepted:
                        accepted++;
                        break;
                    case TerunTransportRouteResultState.Rejected:
                        rejected++;
                        break;
                    case TerunTransportRouteResultState.Unavailable:
                        unavailable++;
                        break;
                    case TerunTransportRouteResultState.Failed:
                        failed++;
                        break;
                    default:
                        // Fail closed so the aggregate remains exhaustive and
                        // callers emit their bounded Provider-failure warning.
                        failed++;
                        break;
                }
            }

            return new TerunOrdinaryTransportFanoutResult(
                matched,
                accepted,
                rejected,
                unavailable,
                failed);
        }

        private static TerunTransportPublishResult PublishPayload(
            ITerunTransportSession session,
            ITerunOrdinaryPayloadMapper mapper,
            in TerunOrdinaryPayloadRequest request)
        {
            if (!mapper.TryMap(in request, out var contribution, out var reason))
                return TerunTransportPublishResult.Rejected(reason);

            var route = new TerunTransportPublishRoute(
                request.StablePublisherId,
                request.Topic,
                contribution.LogicalSchemaName,
                contribution.Payload,
                request.LogTimeNs,
                request.Sequence,
                request.DeliveryPolicy,
                contribution.MessageEncoding,
                contribution.SchemaEncoding);
            return session.Publish(in route);
        }

        /// <summary>
        /// Ordinary fan-out selection shared with demand checks: a null
        /// inherited list selects every mapper session.
        /// </summary>
        internal static bool IsSelected(
            TerunTransportId id,
            IReadOnlyList<TerunTransportId> inheritedTransportIds)
            => inheritedTransportIds == null
               || Selects(id, inheritedTransportIds);

        private static bool Selects(
            TerunTransportId id,
            IReadOnlyList<TerunTransportId> inheritedTransportIds)
        {
            for (var index = 0; index < inheritedTransportIds.Count; index++)
            {
                if (inheritedTransportIds[index] == id)
                    return true;
            }
            return false;
        }
    }
}
