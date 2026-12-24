// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Publishing
// Purpose: Abstract base for all publisher MonoBehaviour components.
// Provides FoxgloveManager auto-resolution, publish-rate throttling,
// frame ID sanitization, encoding override, and publish helpers.

using System;
using Unity.FoxgloveSDK.Util;
using UnityEngine;
#if UNITY_2020_3_OR_NEWER
using Unity.Profiling;
#endif

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>
    /// Base class for all Foxglove publisher components.
    /// Handles manager resolution, FPS throttling, frame ID sanitization,
    /// encoding override policy, and publish helpers.
    /// </summary>
    public abstract partial class FoxglovePublisherBase : MonoBehaviour
    {
#if UNITY_2020_3_OR_NEWER
        private static readonly ProfilerMarker PublisherTickMarker = new ProfilerMarker("FoxglovePublisher.Tick");
#endif

        [Header("General")]
        [SerializeField] protected FoxgloveManager _manager;
        [SerializeField] protected string _topic = "";
        [SerializeField] protected PublisherRateSource _publishRateSource = PublisherRateSource.UseManagerDefault;
        [SerializeField] protected float _publishRateHz = 10f;
        [Tooltip("When true, this publisher sends data on each scheduled tick. Disable to pause publishing without removing the component.")]
        [SerializeField] protected bool _publishOnEnable = true;
        [SerializeField] protected bool _warnIfManagerMissing = true;

        [Header("Encoding")]
        [Tooltip("Override the global default encoding for this publisher.")]
        [SerializeField] protected PublisherEncodingOverride _encodingOverride = PublisherEncodingOverride.UseManager;
        [System.NonSerialized]
        private string _ordinaryTransportPublisherId;

        private FixedRatePublishState _publishRateState;
        private FixedRatePublishState _publishRateStateFixed;
        private bool _warnedManagerMissing;
        private bool _publishRateCacheValid;
        private PublisherRateSource _cachedPublishRateSource;
        private float _cachedLocalPublishRateHz;
        private float _cachedManagerPublishRateHz;
        private bool _cachedPublishRateHasManager;
        private float _cachedPublishRateHz;
        private int _lastEncodingFallbackWarningKey;
        private int _lastEncodingMismatchWarningKey;
        private string _lastPublishTopicWarningKey;
        private string _lastOrdinaryTransportWarningKey;
        private string _supportedEncodingSummaryCache;
        private bool _managerWasResolved;
        private volatile bool _replaySuppressed;
        private readonly ReplayDisableOwnershipState _replayDisableOwnership =
            new ReplayDisableOwnershipState();
        private double _nextManagerResolveTime;
        private ulong _ordinaryTransportSequence;

        protected FoxgloveManager Manager => _manager;
        protected abstract string SchemaName { get; }
        /// <summary>Logical schema identity used by the immutable Component contract snapshot.</summary>
        public string ContractSchemaName => SchemaName ?? string.Empty;

        /// <summary>
        /// CLR message type used by the generated MessagePack codec, when this
        /// publisher has a typed MessagePack contract.
        /// </summary>
        public virtual Type ComponentMessagePackMessageType => null;
        protected ulong CurrentLogTimeNs
        {
            get
            {
                if (_manager == null)
                    return Schemas.FoxgloveTimeUtil.NowUnixTimeNs();

                return _manager.NowNs;
            }
        }

        /// <summary>
        /// Resolved effective encoding for this publisher.
        /// Reads global default, override permission, publisher override, and capabilities.
        /// This property resolves on each access; cache the value locally before
        /// using it more than once in a hot path.
        /// </summary>
        public PublisherEffectiveEncoding EffectiveEncoding => EncodingResolution.Effective;

        /// <summary>
        /// Full encoding resolution used by Inspector UI and publish helpers.
        /// This property resolves on each access; cache the value locally before
        /// using it more than once in a hot path.
        /// </summary>
        public PublisherEncodingResolution EncodingResolution => ResolvePublisherEncoding();

        protected bool IsReplaySuppressed =>
            _replaySuppressed || _manager?.SuppressLivePublishersForReplay == true;

        /// <summary>
        /// Human-readable capability summary for custom Inspectors.
        /// </summary>
        public string SupportedEncodingSummary
        {
            get { return _supportedEncodingSummaryCache ??= BuildSupportedEncodingSummary(); }
        }

        protected virtual void Reset()
        {
            _publishRateSource = PublisherRateSource.UseManagerDefault;
        }

        protected virtual void OnEnable()
        {
            // Re-enable starts a fresh cadence window, so the first scheduled
            // tick can publish immediately instead of waiting one full period.
            _publishRateState = default;
            _publishRateStateFixed = default;
            InvalidatePublishRateCache();
            InvalidateSupportedEncodingSummaryCache();
            _warnedManagerMissing = false;
            _lastEncodingFallbackWarningKey = 0;
            _lastEncodingMismatchWarningKey = 0;
            _lastPublishTopicWarningKey = null;
            _lastOrdinaryTransportWarningKey = null;
            ResolveManager();
        }

        /// <remarks>
        /// Derived publishers overriding this callback must call the base implementation
        /// so future base lifecycle hooks remain composable. Replay suppression is owned
        /// by the Manager and is cleared only by its RestoreAfterReplay path.
        /// </remarks>
        protected virtual void OnDisable()
        {
        }

        internal bool TryDisableForReplay()
            => _replayDisableOwnership.TryAcquire(
                () => enabled,
                () => _replaySuppressed = true);

        internal void RestoreAfterReplay()
            => _replayDisableOwnership.TryRestoreOwned(
                () => _replaySuppressed = false);

        protected virtual void OnValidate()
        {
            InvalidatePublishRateCache();
            InvalidateSupportedEncodingSummaryCache();
        }

        protected bool EnsureManagerAvailable()
        {
            if (_manager != null)
                return true;

            if (_managerWasResolved)
            {
                _managerWasResolved = false;
                _warnedManagerMissing = false;
            }

            var now = Time.realtimeSinceStartupAsDouble;
            if (now < _nextManagerResolveTime)
                return false;

            _nextManagerResolveTime = now + 1.0;
            ResolveManager();
            return _manager != null;
        }

        /// <summary>True if enough time has elapsed since last publish.</summary>
        protected bool ShouldPublishNow()
        {
            if (!_publishOnEnable || IsReplaySuppressed)
                return false;

#if UNITY_2020_3_OR_NEWER
            using (PublisherTickMarker.Auto())
            {
#endif
            return FixedRatePublishScheduler.ShouldPublish(
                SelectPublishTime(Time.unscaledTimeAsDouble, ref _publishRateState),
                ResolveCachedPublishRateHz(),
                ref _publishRateState,
                nonPositivePublishesEveryFrame: true);
#if UNITY_2020_3_OR_NEWER
            }
#endif
        }

        /// <summary>Gives a publish schedule game time if the Manager follows it, otherwise real time.</summary>
        private protected double SelectPublishTime(double realTimeSeconds, ref FixedRatePublishState state)
            => FixedRatePublishScheduler.SelectTime(
                _manager != null && _manager.FollowsGameTime, Time.timeAsDouble, realTimeSeconds, ref state);

        /// <summary>
        /// True if enough fixed-time scheduler time has elapsed since last publish.
        /// This is drift-only for physics-clock publishers; WebSocket arrival cadence
        /// still follows when the publisher enqueues payloads.
        /// </summary>
        protected bool ShouldPublishNowFixed()
        {
            if (!_publishOnEnable || IsReplaySuppressed)
                return false;

#if UNITY_2020_3_OR_NEWER
            using (PublisherTickMarker.Auto())
            {
#endif
            return FixedRatePublishScheduler.ShouldPublish(
                Time.fixedTimeAsDouble,
                ResolveCachedPublishRateHz(),
                ref _publishRateStateFixed,
                nonPositivePublishesEveryFrame: true);
#if UNITY_2020_3_OR_NEWER
            }
#endif
        }

        /// <summary>Replace spaces with underscores. Use fallback if empty.</summary>
        protected static string SanitizeFrameId(string raw, string fallback)
        {
            var sanitized = string.IsNullOrEmpty(raw) ? fallback : raw;
            return sanitized.Contains(' ') ? sanitized.Replace(' ', '_') : sanitized;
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

        private PublisherEncodingResolution ResolvePublisherEncodingFromConfiguration()
        {
            var managerDefault = _manager != null ? _manager.DefaultPublisherEncoding : GlobalEncoding.Json;
            var allowPublisherOverride = _manager == null || _manager.AllowPublisherOverride;
            return PublisherEncodingPolicy.Resolve(
                managerDefault,
                allowPublisherOverride,
                _encodingOverride,
                SupportsJsonEncoding,
                SupportsProtobufEncoding,
                SupportsMsgPackEncoding);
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
