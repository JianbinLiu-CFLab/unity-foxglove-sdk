// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Manager
// Purpose: Pure fan-out coordinator over one frozen FoxRun transport session.

using System.Collections.Generic;

namespace Unity.FoxgloveSDK.Components
{
    internal sealed class FoxRunTransportCoordinator
    {
        private readonly Dictionary<string, ulong> _channelSequences = new Dictionary<string, ulong>();
        private FoxRunTransportSessionSnapshot _session;
        private IReadOnlyList<FoxRunTransportId> _inherited;

        public void SetSession(
            FoxRunTransportSessionSnapshot session,
            IReadOnlyList<FoxRunTransportId> inherited = null)
        {
            _channelSequences.Clear();
            _session = session;
            _inherited = inherited ?? session?.PublishTransportIds;
            if (session != null)
                session.InheritedPublishIds = _inherited;
        }

        public void ClearSession()
            => SetSession(null);

        public bool SelectsOrdinary(FoxRunTransportId id)
            => FoxRunOrdinaryTransportFanout.IsSelected(id, _inherited);

        public FoxRunOrdinaryTransportFanoutResult PublishOrdinary(
            in FoxRunOrdinaryPayloadRequest request)
            => FoxRunOrdinaryTransportFanout.Publish(
                _session?.PublishTransports,
                _inherited,
                in request);

        public FoxRunGeneratedTransportFanoutResult PublishGenerated(
            IFoxRunGeneratedTransportSource source,
            int topicIndex,
            string topic,
            IReadOnlyList<string> explicitTransportIds,
            ulong logTimeNs,
            string suppressedTransportId = "",
            ulong suppressedGeneration = 0)
        {
            _channelSequences.TryGetValue(topic ?? string.Empty, out var sequence);
            var request = new FoxRunGeneratedTransportPublishRequest(
                source,
                topicIndex,
                topic,
                logTimeNs,
                sequence);
            if (_session != null)
                _channelSequences[topic] = checked(sequence + 1);
            return FoxRunGeneratedTransportFanout.Publish(
                _session?.PublishTransports,
                explicitTransportIds,
                _inherited,
                in request,
                suppressedTransportId,
                suppressedGeneration);
        }
    }
}
