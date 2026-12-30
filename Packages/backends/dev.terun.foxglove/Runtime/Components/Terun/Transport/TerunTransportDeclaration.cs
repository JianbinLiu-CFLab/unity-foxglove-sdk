// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun/Transport
// Purpose: Direction-legal declaration routing and deterministic transport identity.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Terun;

namespace Unity.FoxgloveSDK.Components
{
    public sealed class TerunTransportDeclaration
    {
        private readonly string[] _publishTransportIds;

        public TerunTransportDeclaration(
            TerunFlow mode,
            string[] publishTransportIds,
            string subscribeTransportId,
            TerunEncoding? encoding = null)
        {
            if (mode != TerunFlow.Publish
                && mode != TerunFlow.Subscribe
                && mode != TerunFlow.PublishAndSubscribe)
            {
                throw new ArgumentOutOfRangeException(nameof(mode));
            }

            var publishes = mode == TerunFlow.Publish
                            || mode == TerunFlow.PublishAndSubscribe;
            var subscribes = mode == TerunFlow.Subscribe
                             || mode == TerunFlow.PublishAndSubscribe;
            if (!publishes && publishTransportIds != null)
                throw new ArgumentException(
                    "Subscribe-only declarations cannot set publish transport IDs.",
                    nameof(publishTransportIds));
            if (!subscribes && subscribeTransportId != null)
                throw new ArgumentException(
                    "Publish-only declarations cannot set a subscribe transport ID.",
                    nameof(subscribeTransportId));
            if (publishes
                && publishTransportIds != null
                && publishTransportIds.Length == 0)
            {
                throw new ArgumentException(
                    "An explicit publish transport array cannot be empty.",
                    nameof(publishTransportIds));
            }

            Mode = mode;
            _publishTransportIds = publishTransportIds == null
                ? null
                : Canonicalize(publishTransportIds, nameof(publishTransportIds));
            SubscribeTransportId = subscribeTransportId == null
                ? null
                : new TerunTransportId(subscribeTransportId);
            if (encoding.HasValue)
                TerunEncodingResolver.ValidateProfileDefault(encoding.Value);
            Encoding = encoding;
        }

        public TerunFlow Mode { get; }
        public IReadOnlyList<string> PublishTransportIds =>
            _publishTransportIds == null
                ? null
                : Array.AsReadOnly((string[])_publishTransportIds.Clone());
        public TerunTransportId? SubscribeTransportId { get; }
        public TerunEncoding? Encoding { get; }

        public TerunResolvedTransportTopology Resolve(
            TerunTransportSelection inherited,
            TerunEncoding publishDefaultEncoding,
            TerunEncoding subscribeDefaultEncoding)
        {
            if (inherited == null)
                throw new ArgumentNullException(nameof(inherited));

            var publishes = Mode == TerunFlow.Publish
                            || Mode == TerunFlow.PublishAndSubscribe;
            var subscribes = Mode == TerunFlow.Subscribe
                             || Mode == TerunFlow.PublishAndSubscribe;
            var publishIds = publishes
                ? _publishTransportIds == null
                    ? inherited.PublishTransportIds.ToArray()
                    : _publishTransportIds.Select(value => new TerunTransportId(value)).ToArray()
                : Array.Empty<TerunTransportId>();
            TerunTransportId? subscribeId = null;
            if (subscribes)
            {
                if (!inherited.SubscriptionsEnabled && !SubscribeTransportId.HasValue)
                    throw new InvalidOperationException(
                        "The inherited Manager selection has subscriptions disabled.");
                subscribeId = SubscribeTransportId ?? inherited.SubscribeTransportId;
                if (!subscribeId.HasValue)
                    throw new InvalidOperationException(
                        "A subscribe direction requires exactly one transport ID.");
            }

            var foxglovePublish = publishIds.Any(
                id => id == FoxgloveWebSocketTransport.TransportId);
            var foxgloveSubscribe =
                subscribeId == FoxgloveWebSocketTransport.TransportId;
            if (Encoding.HasValue && !foxglovePublish && !foxgloveSubscribe)
            {
                throw new InvalidOperationException(
                    "Terun Encoding requires an effective Foxglove WebSocket direction.");
            }

            var publishEncoding = foxglovePublish
                ? Encoding
                  ?? TerunEncodingResolver.ValidateProfileDefault(
                      publishDefaultEncoding)
                : (TerunEncoding)0;
            var subscribeEncoding = foxgloveSubscribe
                ? Encoding
                  ?? TerunEncodingResolver.ValidateProfileDefault(
                      subscribeDefaultEncoding)
                : (TerunEncoding)0;
            return new TerunResolvedTransportTopology(
                Mode,
                publishIds,
                subscribeId,
                publishEncoding,
                subscribeEncoding);
        }

        private static string[] Canonicalize(
            IEnumerable<string> values,
            string parameter)
        {
            var ids = values.Select(value => new TerunTransportId(value)).ToArray();
            if (ids.Distinct().Count() != ids.Length)
                throw new ArgumentException(
                    "Publish transport IDs must be unique.",
                    parameter);
            Array.Sort(
                ids,
                (left, right) => string.CompareOrdinal(left.Value, right.Value));
            return ids.Select(id => id.Value).ToArray();
        }
    }

    public sealed class TerunResolvedTransportTopology
    {
        private readonly IReadOnlyList<TerunTransportId> _publishTransportIds;

        internal TerunResolvedTransportTopology(
            TerunFlow mode,
            TerunTransportId[] publishTransportIds,
            TerunTransportId? subscribeTransportId,
            TerunEncoding publishEncoding,
            TerunEncoding subscribeEncoding)
        {
            Mode = mode;
            _publishTransportIds = Array.AsReadOnly(
                (TerunTransportId[])publishTransportIds.Clone());
            SubscribeTransportId = subscribeTransportId;
            PublishEncoding = publishEncoding;
            SubscribeEncoding = subscribeEncoding;
            DeterministicKey = BuildKey();
            DeterministicHash = Sha256(DeterministicKey);
        }

        public TerunFlow Mode { get; }
        public IReadOnlyList<TerunTransportId> PublishTransportIds =>
            _publishTransportIds;
        public TerunTransportId? SubscribeTransportId { get; }
        public TerunEncoding PublishEncoding { get; }
        public TerunEncoding SubscribeEncoding { get; }
        public string DeterministicKey { get; }
        public string DeterministicHash { get; }

        private string BuildKey()
            => ((int)Mode).ToString(System.Globalization.CultureInfo.InvariantCulture)
               + "|"
               + string.Join(",", _publishTransportIds.Select(id => id.Value))
               + "|"
               + (SubscribeTransportId?.Value ?? string.Empty)
               + "|"
               + ((int)PublishEncoding).ToString(
                   System.Globalization.CultureInfo.InvariantCulture)
               + "|"
               + ((int)SubscribeEncoding).ToString(
                   System.Globalization.CultureInfo.InvariantCulture);

        private static string Sha256(string value)
        {
            using var sha = SHA256.Create();
            var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(value));
            var result = new char[bytes.Length * 2];
            const string alphabet = "0123456789abcdef";
            for (var i = 0; i < bytes.Length; i++)
            {
                result[i * 2] = alphabet[bytes[i] >> 4];
                result[i * 2 + 1] = alphabet[bytes[i] & 0x0f];
            }

            return new string(result);
        }
    }
}
