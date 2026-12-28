// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun/Transport
// Purpose: Canonical immutable Manager routing selection.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Unity.FoxgloveSDK.Components
{
    public sealed class TerunTransportSelection
    {
        private readonly TerunTransportId[] _publishTransportIds;
        private readonly IReadOnlyList<TerunTransportId> _publishView;

        public TerunTransportSelection(
            IEnumerable<string> publishTransportIds,
            bool subscriptionsEnabled,
            string subscribeTransportId)
        {
            var publishValues = publishTransportIds?.ToArray()
                                ?? Array.Empty<string>();
            var seen = new HashSet<TerunTransportId>();
            _publishTransportIds = new TerunTransportId[publishValues.Length];
            for (var i = 0; i < publishValues.Length; i++)
            {
                var id = new TerunTransportId(publishValues[i]);
                if (!seen.Add(id))
                    throw new ArgumentException(
                        "Publish transport IDs must be unique.",
                        nameof(publishTransportIds));
                _publishTransportIds[i] = id;
            }

            Array.Sort(
                _publishTransportIds,
                (left, right) => string.CompareOrdinal(left.Value, right.Value));
            _publishView = Array.AsReadOnly(_publishTransportIds);

            if (!string.IsNullOrWhiteSpace(subscribeTransportId))
                SubscribeTransportId = new TerunTransportId(subscribeTransportId);
            else if (subscriptionsEnabled)
                throw new ArgumentException(
                    "An enabled subscription selection requires exactly one transport ID.",
                    nameof(subscribeTransportId));

            SubscriptionsEnabled = subscriptionsEnabled;
        }

        public IReadOnlyList<TerunTransportId> PublishTransportIds => _publishView;
        public bool SubscriptionsEnabled { get; }
        public TerunTransportId? SubscribeTransportId { get; }

        internal static bool TryCreate(
            IEnumerable<string> publishTransportIds,
            bool subscriptionsEnabled,
            string subscribeTransportId,
            out TerunTransportSelection selection,
            out string reason)
        {
            try
            {
                selection = new TerunTransportSelection(
                    publishTransportIds,
                    subscriptionsEnabled,
                    subscribeTransportId);
                reason = string.Empty;
                return true;
            }
            catch (ArgumentException exception)
            {
                selection = null;
                reason = exception.Message;
                return false;
            }
        }

        public string DeterministicKey
        {
            get
            {
                var publish = string.Join(
                    ",",
                    _publishTransportIds.Select(id => id.Value));
                var subscribe = SubscriptionsEnabled
                    ? SubscribeTransportId.Value.Value
                    : string.Empty;
                return publish + "|" + (SubscriptionsEnabled ? "1" : "0") + "|" + subscribe;
            }
        }
    }
}
