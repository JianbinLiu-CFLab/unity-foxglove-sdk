// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun/Transport
// Purpose: Narrow neutral extension points for schemas, ordinary payloads, and MCAP.

using System;
using System.Collections.Generic;
using Unity.FoxgloveSDK.IO;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>
    /// One captured generated topic handed to a Provider-owned physical
    /// emitter. The source exposes only deterministic direct accessors.
    /// </summary>
    public readonly struct TerunGeneratedTransportPublishRequest
    {
        public TerunGeneratedTransportPublishRequest(
            ITerunGeneratedTransportSource source,
            int topicIndex,
            string topic,
            ulong logTimeNs)
            : this(source, topicIndex, topic, logTimeNs, 0)
        {
        }

        internal TerunGeneratedTransportPublishRequest(
            ITerunGeneratedTransportSource source,
            int topicIndex,
            string topic,
            ulong logTimeNs,
            ulong channelSequence)
        {
            Source = source
                     ?? throw new ArgumentNullException(nameof(source));
            if (topicIndex < 0)
                throw new ArgumentOutOfRangeException(nameof(topicIndex));
            if (string.IsNullOrWhiteSpace(topic))
                throw new ArgumentException(
                    "Topic cannot be empty.",
                    nameof(topic));

            TopicIndex = topicIndex;
            Topic = topic;
            LogTimeNs = logTimeNs;
            _channelSequence = channelSequence;
            _captureSequence = 0;
            _sequenceResolved = false;
        }

        private TerunGeneratedTransportPublishRequest(
            in TerunGeneratedTransportPublishRequest request,
            ulong captureSequence)
        {
            Source = request.Source;
            TopicIndex = request.TopicIndex;
            Topic = request.Topic;
            LogTimeNs = request.LogTimeNs;
            _channelSequence = request._channelSequence;
            _captureSequence = captureSequence;
            _sequenceResolved = true;
        }

        public ulong CaptureSequence
            => _sequenceResolved ? _captureSequence : ReadCaptureSequence();

        private readonly ulong _channelSequence;
        private readonly ulong _captureSequence;
        private readonly bool _sequenceResolved;

        internal TerunGeneratedTransportPublishRequest WithResolvedCaptureSequence()
            => _sequenceResolved
                ? this
                : new TerunGeneratedTransportPublishRequest(in this, ReadCaptureSequence());

        private ulong ReadCaptureSequence()
        {
            var captured = Source.TerunTransport_GetCaptureSequence(TopicIndex);
            return captured == 0 ? _channelSequence : captured;
        }

        public ITerunGeneratedTransportSource Source { get; }
        public int TopicIndex { get; }
        public string Topic { get; }
        public ulong LogTimeNs { get; }
    }

    /// <summary>
    /// Optional session seam implemented only by Providers which consume
    /// generated member/type-shape access. The core never knows their wire
    /// representation.
    /// </summary>
    public interface ITerunGeneratedTransportSession
    {
        TerunTransportPublishResult PublishGenerated(
            in TerunGeneratedTransportPublishRequest request);
    }

    /// <summary>
    /// Optional filter for a generated session that owns a physical emitter
    /// for only some captured topics. Topics it does not own are skipped by
    /// the fanout: they are neither published nor reported as failures.
    /// </summary>
    public interface ITerunGeneratedTransportOwnership
    {
        bool OwnsGeneratedTopic(
            in TerunGeneratedTransportPublishRequest request);
    }

    public readonly struct TerunGeneratedTransportTargetResult
    {
        internal TerunGeneratedTransportTargetResult(
            TerunTransportId transportId,
            TerunTransportPublishResult result)
        {
            TransportId = transportId;
            State = result.State;
            Reason = result.Reason ?? string.Empty;
        }

        public TerunTransportId TransportId { get; }
        public TerunTransportRouteResultState State { get; }
        public string Reason { get; }
    }

    public readonly struct TerunGeneratedTransportFanoutResult
    {
        private readonly
            IReadOnlyList<TerunGeneratedTransportTargetResult>
            _targetResults;

        internal TerunGeneratedTransportFanoutResult(
            IReadOnlyList<TerunGeneratedTransportTargetResult> targetResults,
            int matched,
            int accepted,
            int rejected,
            int unavailable,
            int failed)
        {
            _targetResults = targetResults;
            Matched = matched;
            Accepted = accepted;
            Rejected = rejected;
            Unavailable = unavailable;
            Failed = failed;
        }

        public IReadOnlyList<TerunGeneratedTransportTargetResult>
            TargetResults =>
                _targetResults
                ?? Array.Empty<TerunGeneratedTransportTargetResult>();
        public int Matched { get; }
        public int Accepted { get; }
        public int Rejected { get; }
        public int Unavailable { get; }
        public int Failed { get; }
        public bool AnyAccepted => Accepted > 0;
        public bool AllAccepted => Matched > 0 && Accepted == Matched;
    }

    internal static class TerunGeneratedTransportFanout
    {
        private const int MaximumFailureReasonLength = 512;

        internal static string FormatFailure(
            in TerunGeneratedTransportFanoutResult result)
        {
            var message = "Generated Provider fanout failed: "
                          + result.Rejected
                          + " rejected, "
                          + result.Unavailable
                          + " unavailable, "
                          + result.Failed
                          + " failed.";
            var targetResults = result.TargetResults;
            for (var index = 0; index < targetResults.Count; index++)
            {
                var target = targetResults[index];
                if (target.State == TerunTransportRouteResultState.Accepted
                    || string.IsNullOrWhiteSpace(target.Reason))
                {
                    continue;
                }

                var reason = target.Reason.Length
                             <= MaximumFailureReasonLength
                    ? target.Reason
                    : target.Reason.Substring(
                        0,
                        MaximumFailureReasonLength);
                return message
                       + " First failure: "
                       + target.TransportId
                       + ": "
                       + reason;
            }

            return message;
        }

        internal static TerunGeneratedTransportFanoutResult Publish(
            IReadOnlyList<ITerunTransportSession> sessions,
            IReadOnlyList<string> explicitTransportIds,
            IReadOnlyList<TerunTransportId> inheritedTransportIds,
            in TerunGeneratedTransportPublishRequest request,
            string suppressedTransportId = "",
            ulong suppressedGeneration = 0)
        {
            var matched = 0;
            var accepted = 0;
            var rejected = 0;
            var unavailable = 0;
            var failed = 0;
            TerunGeneratedTransportTargetResult[] targetResults = null;
            var routed = request;
            var sessionCount = sessions?.Count ?? 0;
            for (var index = 0; index < sessionCount; index++)
            {
                var session = sessions[index];
                if (!(session is ITerunGeneratedTransportSession generated)
                    || IsSuppressed(
                        session,
                        suppressedTransportId,
                        suppressedGeneration)
                    || !Selects(
                        session.Id,
                        explicitTransportIds,
                        inheritedTransportIds)
                    || !OwnsTopic(session, in routed))
                {
                    continue;
                }

                matched++;
                TerunTransportPublishResult result;
                try
                {
                    routed = routed.WithResolvedCaptureSequence();
                    result = generated.PublishGenerated(in routed);
                }
                catch (Exception exception)
                {
                    if (session is ITerunTransportSession providerSession)
                        TerunProviderDiagnostics.Record(
                            providerSession.Id.Value,
                            "PublishGenerated",
                            exception,
                            providerSession.Generation,
                            request.Topic);
                    result = TerunTransportPublishResult.Failed(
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
                        result = TerunTransportPublishResult.Failed(
                            "Provider returned an invalid route result state.");
                        failed++;
                        break;
                }
                targetResults ??= new TerunGeneratedTransportTargetResult[sessionCount];
                targetResults[matched - 1] =
                    new TerunGeneratedTransportTargetResult(
                        session.Id,
                        result);
            }

            if (targetResults != null && targetResults.Length != matched)
                Array.Resize(ref targetResults, matched);
            return new TerunGeneratedTransportFanoutResult(
                targetResults,
                matched,
                accepted,
                rejected,
                unavailable,
                failed);
        }

        private static bool OwnsTopic(
            ITerunTransportSession session,
            in TerunGeneratedTransportPublishRequest request)
            => !(session is ITerunGeneratedTransportOwnership ownership)
               || ownership.OwnsGeneratedTopic(in request);

        private static bool IsSuppressed(
            ITerunTransportSession session,
            string transportId,
            ulong generation)
            => session != null
               && generation != 0
               && !string.IsNullOrEmpty(transportId)
               && session.Generation == generation
               && string.Equals(
                   session.Id.Value,
                   transportId,
                   StringComparison.Ordinal);

        private static bool Selects(
            TerunTransportId id,
            IReadOnlyList<string> explicitTransportIds,
            IReadOnlyList<TerunTransportId> inheritedTransportIds)
        {
            if (explicitTransportIds != null)
            {
                for (var index = 0;
                     index < explicitTransportIds.Count;
                     index++)
                {
                    if (string.Equals(
                            explicitTransportIds[index],
                            id.Value,
                            StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
                return false;
            }

            if (inheritedTransportIds == null)
                return false;
            for (var index = 0;
                 index < inheritedTransportIds.Count;
                 index++)
            {
                if (inheritedTransportIds[index] == id)
                    return true;
            }
            return false;
        }
    }

    public readonly struct TerunTransportSchemaRequest
    {
        public TerunTransportSchemaRequest(
            string logicalSchemaName,
            Type valueType)
        {
            LogicalSchemaName = logicalSchemaName ?? string.Empty;
            ValueType = valueType ?? throw new ArgumentNullException(nameof(valueType));
        }

        public string LogicalSchemaName { get; }
        public Type ValueType { get; }
    }

    public readonly struct TerunTransportSchemaContribution
    {
        public TerunTransportSchemaContribution(
            string stableSchemaId,
            string schemaName,
            string schemaEncoding,
            ReadOnlyMemory<byte> schemaData)
        {
            if (string.IsNullOrWhiteSpace(stableSchemaId))
                throw new ArgumentException("Stable schema ID cannot be empty.", nameof(stableSchemaId));
            StableSchemaId = stableSchemaId;
            SchemaName = schemaName ?? string.Empty;
            SchemaEncoding = schemaEncoding ?? string.Empty;
            SchemaData = schemaData;
        }

        public string StableSchemaId { get; }
        public string SchemaName { get; }
        public string SchemaEncoding { get; }
        public ReadOnlyMemory<byte> SchemaData { get; }
    }

    public interface ITerunTransportSchemaContributor
    {
        TerunTransportId Id { get; }

        bool TryResolveSchema(
            in TerunTransportSchemaRequest request,
            out TerunTransportSchemaContribution contribution,
            out string reason);
    }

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

    /// <summary>
    /// Provider-owned MCAP contribution copied into a caller/session-local
    /// decode-options snapshot. No static runtime decoder registry exists.
    /// </summary>
    public interface ITerunMcapDecoderContribution
    {
        string StableDecoderId { get; }
        IMcapMessageDecoderFactory CreateFactory();
    }
}
