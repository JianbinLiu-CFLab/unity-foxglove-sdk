// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Publishing
// Purpose: Payload demand checks, publish helpers and their warnings.

using UnityEngine;

namespace Unity.FoxgloveSDK.Components
{
    public abstract partial class FoxglovePublisherBase
    {
        /// <summary>
        /// Return whether this publisher should prepare payload data for its effective encoding.
        /// </summary>
        protected bool ShouldPreparePublishPayload()
        {
            if (IsReplaySuppressed)
                return false;
            return TryPreparePublishPayload(out _);
        }

        /// <summary>
        /// Return whether this publisher should prepare payload data for the web
        /// socket output path using a pre-resolved encoding and return it to
        /// callers that need to reuse the same resolution.
        /// </summary>
        protected bool TryPreparePublishPayload(out PublisherEncodingResolution resolution)
        {
            resolution = default;
            if (IsReplaySuppressed || !EnsureManagerAvailable())
                return false;

            resolution = ResolvePublisherEncoding();
            return ShouldPreparePublishPayload(resolution, resolution.Effective);
        }

        /// <summary>
        /// Return whether any enabled output path needs this publisher to
        /// prepare payload data.
        /// </summary>
        protected bool ShouldPrepareAnyPublishPayload(
            out PublisherEncodingResolution encodingResolution)
        {
            return ShouldPrepareAnyPublishPayload(
                out _,
                out _,
                out encodingResolution);
        }

        /// <summary>
        /// Return whether this publisher should prepare payload data for any output path and
        /// return which paths are actually enabled, as well as the resolved output resolutions.
        /// </summary>
        protected bool ShouldPrepareAnyPublishPayload(
            out bool shouldPrepareWebSocket,
            out bool shouldPrepareOrdinaryTransport,
            out PublisherEncodingResolution encodingResolution)
        {
            shouldPrepareWebSocket = TryPreparePublishPayload(out encodingResolution);
            shouldPrepareOrdinaryTransport =
                ShouldPrepareOrdinaryTransportPayload();
            return shouldPrepareWebSocket
                   || shouldPrepareOrdinaryTransport;
        }

        /// <summary>
        /// Return whether this publisher should prepare payload data for an attempted encoding.
        /// </summary>
        protected bool ShouldPreparePublishPayload(PublisherEffectiveEncoding effectiveEncoding)
        {
            var resolution = ResolvePublisherEncoding();
            return ShouldPreparePublishPayload(resolution, effectiveEncoding);
        }

        private bool ShouldPreparePublishPayload(
            PublisherEncodingResolution resolution,
            PublisherEffectiveEncoding attemptedEncoding)
        {
            if (IsReplaySuppressed) return false;
            if (!EnsureManagerAvailable()) return false;
            if (!ValidateConfiguredTopic("publish")) return false;

            WarnIfEncodingFallback(resolution);
            if (!resolution.IsSupported) return false;
            if (resolution.Effective != attemptedEncoding)
            {
                WarnEncodingMismatch(resolution, PublisherEncodingPolicy.ToDisplayEncoding(attemptedEncoding));
                return false;
            }

            if (attemptedEncoding == PublisherEffectiveEncoding.MsgPack)
            {
                return TryPrepareMsgPackPublish(out _);
            }

            var wireEncoding = PublisherEncodingPolicy.ToProtocolEncoding(attemptedEncoding);
            return _manager.TryPrepareSchemaPublish(_topic, SchemaName, wireEncoding, out _, requireDemand: true);
        }

        /// <summary>
        /// Return whether any selected optional Provider needs an ordinary
        /// publisher value. The wire mapping remains Provider-owned.
        /// </summary>
        protected bool ShouldPrepareOrdinaryTransportPayload()
        {
            if (IsReplaySuppressed) return false;
            if (!EnsureManagerAvailable()) return false;
            if (!ValidateConfiguredTopic("Provider publish")) return false;
            return _manager.HasOrdinaryTransportDemand;
        }

        /// <summary>
        /// Return whether any enabled output path needs this publisher to prepare payload data.
        /// </summary>
        protected bool ShouldPrepareAnyPublishPayload()
        {
            return ShouldPrepareAnyPublishPayload(out _);
        }

        /// <summary>Publish a message through the manager. Safe no-op if manager is null.</summary>
        protected void Publish(object message, ulong logTimeNs)
        {
            var resolution = ResolvePublisherEncoding();
            Publish(message, logTimeNs, resolution);
        }

        /// <summary>Publish a message using a previously resolved encoding. Safe no-op if manager is null.</summary>
        protected void Publish(object message, ulong logTimeNs, PublisherEncodingResolution resolution)
        {
            if (IsReplaySuppressed) return;
            if (!EnsureManagerAvailable()) return;
            if (!ValidateConfiguredTopic("publish")) return;

            WarnIfEncodingFallback(resolution);
            if (!resolution.IsSupported) return;
            if (resolution.Effective != PublisherEffectiveEncoding.Json)
            {
                WarnEncodingMismatch(resolution, "JSON");
                return;
            }

            _manager.PublishJson(_topic, SchemaName, message, logTimeNs);
        }

        /// <summary>Publish protobuf bytes through the manager. Safe no-op if manager is null.</summary>
        protected void PublishProto(byte[] payload, ulong logTimeNs)
        {
            var resolution = ResolvePublisherEncoding();
            PublishProto(payload, logTimeNs, resolution);
        }

        /// <summary>Publish protobuf bytes through the manager using an already resolved encoding. Safe no-op if manager is null.</summary>
        protected void PublishProto(byte[] payload, ulong logTimeNs, PublisherEncodingResolution resolution)
        {
            if (IsReplaySuppressed) return;
            if (!EnsureManagerAvailable()) return;
            if (!ValidateConfiguredTopic("publish")) return;

            WarnIfEncodingFallback(resolution);
            if (!resolution.IsSupported) return;
            if (resolution.Effective != PublisherEffectiveEncoding.Protobuf)
            {
                WarnEncodingMismatch(resolution, "Protobuf");
                return;
            }

            _manager.PublishProto(_topic, SchemaName, payload, logTimeNs);
        }

        /// <summary>Publish MessagePack bytes through the manager. Safe no-op if manager is null.</summary>
        protected void PublishMsgPack(byte[] payload, ulong logTimeNs)
        {
            var resolution = ResolvePublisherEncoding();
            PublishMsgPack(payload, logTimeNs, resolution);
        }

        /// <summary>Publish MessagePack bytes through the manager using an already resolved encoding. Safe no-op if manager is null.</summary>
        protected void PublishMsgPack(byte[] payload, ulong logTimeNs, PublisherEncodingResolution resolution)
        {
            if (IsReplaySuppressed) return;
            if (!EnsureManagerAvailable()) return;
            if (!ValidateConfiguredTopic("publish")) return;

            WarnIfEncodingFallback(resolution);
            if (!resolution.IsSupported) return;
            if (resolution.Effective != PublisherEffectiveEncoding.MsgPack)
            {
                WarnEncodingMismatch(resolution, "MsgPack");
                return;
            }

            PublishMsgPackToManager(payload, logTimeNs);
        }

        private bool TryPrepareMsgPackPublish(out uint channelId)
        {
            return _manager.TryPrepareMsgPackPublish(this, out channelId, requireDemand: true);
        }

        private void PublishMsgPackToManager(byte[] payload, ulong logTimeNs)
        {
            _manager.PublishMsgPack(this, payload, logTimeNs);
        }
        /// <summary>
        /// Publish one already captured logical value through every selected
        /// ordinary-payload Provider.
        /// </summary>
        protected FoxRunOrdinaryTransportFanoutResult PublishOrdinaryTransport(
            object value,
            string logicalSchemaName,
            ulong logTimeNs)
        {
            if (IsReplaySuppressed)
                return default;
            if (!EnsureManagerAvailable()
                || !ValidateConfiguredTopic("Provider publish"))
            {
                return default;
            }
            if (value == null)
                throw new System.ArgumentNullException(nameof(value));
            if (_ordinaryTransportSequence == ulong.MaxValue)
                throw new System.InvalidOperationException(
                    "Ordinary Provider sequence is exhausted.");

            var request = new FoxRunOrdinaryPayloadRequest(
                EnsureOrdinaryTransportPublisherId(),
                _topic,
                logicalSchemaName,
                value,
                logTimeNs,
                ++_ordinaryTransportSequence,
                FoxRunDeliveryPolicy.ProviderDefault,
                OrdinaryTransportUsesUnityCoordinates);
            var result = _manager.PublishOrdinaryTransports(in request);
            if (result.Matched > 0
                && result.Accepted == 0
                && result.Failed + result.Rejected > 0)
            {
                var key = logicalSchemaName + ":"
                          + result.Rejected + ":"
                          + result.Failed;
                if (!string.Equals(
                        _lastOrdinaryTransportWarningKey,
                        key,
                        System.StringComparison.Ordinal))
                {
                    _lastOrdinaryTransportWarningKey = key;
                    Debug.LogWarning(
                        $"[Foxglove] {GetType().Name} Provider fanout rejected "
                        + $"logical schema '{logicalSchemaName}'.");
                }
            }
            return result;
        }

        protected virtual bool OrdinaryTransportUsesUnityCoordinates => false;

        private string EnsureOrdinaryTransportPublisherId()
        {
            if (string.IsNullOrWhiteSpace(_ordinaryTransportPublisherId))
            {
                _ordinaryTransportPublisherId =
                    "ordinary-" + System.Guid.NewGuid().ToString("N");
            }

            return _ordinaryTransportPublisherId;
        }

        private void WarnIfEncodingFallback(PublisherEncodingResolution resolution)
        {
            if (!resolution.FellBack) return;
            if (resolution.IsSupported && IsExpectedEncodingFallback(resolution)) return;

            var key = EncodingWarningKey(resolution.Requested, resolution.Effective);
            if (_lastEncodingFallbackWarningKey == key) return;
            _lastEncodingFallbackWarningKey = key;

            if (resolution.Effective == PublisherEffectiveEncoding.Unsupported)
            {
                Debug.LogWarning($"[Foxglove] {GetType().Name} does not support JSON, Protobuf, or MsgPack; dropping messages.");
                return;
            }

            Debug.LogWarning(
                $"[Foxglove] {GetType().Name} does not support {resolution.RequestedLabel}; publishing {resolution.EffectiveLabel}.");
        }

        private bool ValidateConfiguredTopic(string operation)
        {
            if (HasValidPublisherTopic(_topic))
                return true;

            var key = "invalid-topic";
            if (_lastPublishTopicWarningKey != key)
            {
                _lastPublishTopicWarningKey = key;
                Debug.LogWarning(
                    $"[Foxglove] {GetType().Name} cannot {operation}: Topic is empty. Configure a non-empty topic before publishing.");
            }

            return false;
        }

        private void WarnEncodingMismatch(PublisherEncodingResolution resolution, string attemptedEncoding)
        {
            var key = EncodingWarningKey(AttemptedEncodingWarningKey(attemptedEncoding), resolution.Effective);
            if (_lastEncodingMismatchWarningKey == key) return;
            _lastEncodingMismatchWarningKey = key;

            Debug.LogWarning(
                $"[Foxglove] {GetType().Name} resolved to {resolution.EffectiveLabel} but attempted to publish {attemptedEncoding}; dropping message.");
        }

        private static int EncodingWarningKey(PublisherEffectiveEncoding requested, PublisherEffectiveEncoding effective)
            => (((int)requested + 1) << 8) | ((int)effective + 1);

        private static int EncodingWarningKey(int attemptedEncoding, PublisherEffectiveEncoding effective)
            => (attemptedEncoding << 8) | ((int)effective + 1);

        private static int AttemptedEncodingWarningKey(string attemptedEncoding)
        {
            if (string.Equals(attemptedEncoding, "JSON", System.StringComparison.Ordinal))
                return 1;
            if (string.Equals(attemptedEncoding, "Protobuf", System.StringComparison.Ordinal))
                return 2;
            if (string.Equals(attemptedEncoding, "MsgPack", System.StringComparison.Ordinal))
                return 3;
            return 4;
        }
    }
}
