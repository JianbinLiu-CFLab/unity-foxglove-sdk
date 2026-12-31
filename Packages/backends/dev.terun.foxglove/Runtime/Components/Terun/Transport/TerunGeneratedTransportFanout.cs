// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun/Transport
// Purpose: Extracted from TerunTransportContributions.cs (TerunGeneratedTransportPublishRequest, ITerunGeneratedTransportSession, ITerunGeneratedTransportOwnership, TerunGeneratedTransportTargetResult, TerunGeneratedTransportFanoutResult, TerunGeneratedTransportFanout).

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
}
