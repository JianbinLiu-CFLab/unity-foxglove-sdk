// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Manager
// Purpose: Pure fan-out coordinator over one frozen Terun transport session.

using System.Collections.Generic;

namespace Unity.FoxgloveSDK.Components
{
    internal sealed class TerunTransportCoordinator
    {
        private readonly Dictionary<string, ulong> _channelSequences = new Dictionary<string, ulong>();
        private TerunTransportSessionSnapshot _session;
        private IReadOnlyList<TerunTransportId> _inherited;

        public void SetSession(
            TerunTransportSessionSnapshot session,
            IReadOnlyList<TerunTransportId> inherited = null)
        {
            _channelSequences.Clear();
            _session = session;
            _inherited = inherited ?? session?.PublishTransportIds;
            if (session != null)
                session.InheritedPublishIds = _inherited;
        }

        public void ClearSession()
            => SetSession(null);

        public bool SelectsOrdinary(TerunTransportId id)
            => TerunOrdinaryTransportFanout.IsSelected(id, _inherited);

        public TerunOrdinaryTransportFanoutResult PublishOrdinary(
            in TerunOrdinaryPayloadRequest request)
            => TerunOrdinaryTransportFanout.Publish(
                _session?.PublishTransports,
                _inherited,
                in request);

        public TerunGeneratedTransportFanoutResult PublishGenerated(
            ITerunGeneratedTransportSource source,
            int topicIndex,
            string topic,
            IReadOnlyList<string> explicitTransportIds,
            ulong logTimeNs,
            string suppressedTransportId = "",
            ulong suppressedGeneration = 0)
        {
            _channelSequences.TryGetValue(topic ?? string.Empty, out var sequence);
            var request = new TerunGeneratedTransportPublishRequest(
                source,
                topicIndex,
                topic,
                logTimeNs,
                sequence);
            if (_session != null)
                _channelSequences[topic] = checked(sequence + 1);
            return TerunGeneratedTransportFanout.Publish(
                _session?.PublishTransports,
                explicitTransportIds,
                _inherited,
                in request,
                suppressedTransportId,
                suppressedGeneration);
        }
    }
}
