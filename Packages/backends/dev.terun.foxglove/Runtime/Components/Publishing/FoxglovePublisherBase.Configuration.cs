// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Publishing
// Purpose: Settings, Manager lookup, encoding and rate resolution, and payload demand checks.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Unity.FoxgloveSDK.Components
{
    public abstract partial class FoxglovePublisherBase
    {
        /// <summary>
        /// True when this publisher can serialize JSON-compatible Foxglove messages.
        /// </summary>
        public virtual bool SupportsJsonEncoding => true;

        /// <summary>
        /// True when this publisher can serialize protobuf payload bytes.
        /// </summary>
        public virtual bool SupportsProtobufEncoding => false;

        /// <summary>
        /// True when this publisher can serialize pre-encoded MessagePack payload bytes.
        /// </summary>
        public virtual bool SupportsMsgPackEncoding => false;

        /// <summary>
        /// Return true when a fallback is the intentional product encoding for
        /// this publisher mode and should not be surfaced as a warning.
        /// </summary>
        protected virtual bool IsExpectedEncodingFallback(PublisherEncodingResolution resolution) => false;

        /// <summary>
        /// Publisher override selected in the Inspector.
        /// </summary>
        public PublisherEncodingOverride EncodingOverride => _encodingOverride;

        /// <summary>
        /// Configured Foxglove topic for this publisher.
        /// </summary>
        public string Topic => _topic;

        /// <summary>
        /// True when the configured topic can be advertised to Foxglove.
        /// </summary>
        public bool HasValidTopic => HasValidPublisherTopic(_topic);

        /// <summary>
        /// Return whether a publisher topic is valid for channel registration.
        /// </summary>
        public static bool HasValidPublisherTopic(string topic)
            => !string.IsNullOrWhiteSpace(topic);

        /// <summary>
        /// Source used to resolve this publisher's effective publish rate.
        /// </summary>
        public PublisherRateSource PublishRateSource => _publishRateSource;

        /// <summary>
        /// Publisher-local publish rate used when local override is selected
        /// or when no manager is available.
        /// </summary>
        public float LocalPublishRateHz => _publishRateHz;

        /// <summary>
        /// Resolved publish rate after applying manager default and local
        /// override policy.
        /// </summary>
        public float EffectivePublishRateHz => ResolvePublishRateHz();

        /// <summary>
        /// Manager explicitly assigned to this publisher, if any.
        /// </summary>
        public FoxgloveManager ConfiguredManager => _manager;

        internal FoxgloveManager ResolveManagerForComponentSession()
        {
            ResolveManager();
            return _manager;
        }

        protected void ResolveManager()
        {
            if (_manager != null)
            {
                _managerWasResolved = true;
                return;
            }

            var managers = FindObjectsByType<FoxgloveManager>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            _manager = ResolveManagerFromCandidates(managers);
            if (_manager != null)
            {
                _managerWasResolved = true;
                _warnedManagerMissing = false;
                return;
            }

            if (_manager == null && _warnIfManagerMissing && !_warnedManagerMissing)
            {
                var hasAmbiguousManagers = managers.Length > 1;
                Debug.LogWarning(hasAmbiguousManagers
                    ? $"[Foxglove] {GetType().Name}: Multiple FoxgloveManager instances found; assign Manager explicitly."
                    : $"[Foxglove] {GetType().Name}: No FoxgloveManager found in scene.");
                _warnedManagerMissing = true;
            }
        }

        private FoxgloveManager ResolveManagerFromCandidates(FoxgloveManager[] managers)
        {
            if (managers == null || managers.Length == 0)
            {
                return null;
            }

            var publisherScene = gameObject.scene;
            FoxgloveManager sameSceneManager = null;
            var sameSceneCount = 0;
            foreach (var candidate in managers)
            {
                if (candidate == null)
                {
                    continue;
                }

                if (publisherScene.IsValid()
                    && candidate.gameObject.scene.IsValid()
                    && candidate.gameObject.scene.handle == publisherScene.handle)
                {
                    sameSceneManager = candidate;
                    sameSceneCount++;
                }
            }

            if (sameSceneCount == 1)
            {
                return sameSceneManager;
            }

            return managers.Length == 1 ? managers[0] : null;
        }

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

        /// <summary>
        /// Return whether any enabled output path needs this publisher to prepare payload data.
        /// </summary>
        protected bool ShouldPrepareAnyPublishPayload()
        {
            return ShouldPrepareAnyPublishPayload(out _);
        }

        [NonSerialized] private bool _capturingComponentSessionEncoding;

        protected virtual PublisherEncodingResolution ResolvePublisherEncoding()
        {
            if (!_capturingComponentSessionEncoding
                && _manager != null
                && _manager.TryGetActiveComponentPublisherSessionEntry(this, out var frozen))
            {
                return new PublisherEncodingResolution(
                    frozen.RequestedEncoding,
                    frozen.EffectiveEncoding,
                    fellBack: false);
            }

            return ResolvePublisherEncodingFromConfiguration();
        }

        internal PublisherEncodingResolution ResolveComponentSessionEncoding()
        {
            _capturingComponentSessionEncoding = true;
            try
            {
                return ResolvePublisherEncoding();
            }
            finally
            {
                _capturingComponentSessionEncoding = false;
            }
        }

        private float ResolvePublishRateHz()
        {
            var manager = _manager;
#if UNITY_EDITOR
            if (manager == null && !Application.isPlaying)
                manager = FindAnyObjectByType<FoxgloveManager>();
#endif

            return PublisherRatePolicy.Resolve(
                _publishRateSource,
                manager != null ? manager.DefaultPublishRateHz : _publishRateHz,
                _publishRateHz,
                manager != null);
        }

        private float ResolveCachedPublishRateHz()
        {
            var manager = _manager;
#if UNITY_EDITOR
            if (manager == null && !Application.isPlaying)
                manager = FindAnyObjectByType<FoxgloveManager>();
#endif
            var hasManager = manager != null;
            var managerRateHz = hasManager ? manager.DefaultPublishRateHz : _publishRateHz;

            if (!_publishRateCacheValid
                || _cachedPublishRateSource != _publishRateSource
                || _cachedLocalPublishRateHz != _publishRateHz
                || _cachedManagerPublishRateHz != managerRateHz
                || _cachedPublishRateHasManager != hasManager)
            {
                _cachedPublishRateHz = PublisherRatePolicy.Resolve(
                    _publishRateSource,
                    managerRateHz,
                    _publishRateHz,
                    hasManager);
                _cachedPublishRateSource = _publishRateSource;
                _cachedLocalPublishRateHz = _publishRateHz;
                _cachedManagerPublishRateHz = managerRateHz;
                _cachedPublishRateHasManager = hasManager;
                _publishRateCacheValid = true;
            }

            return _cachedPublishRateHz;
        }

        private void InvalidatePublishRateCache()
        {
            _publishRateCacheValid = false;
        }

        private void InvalidateSupportedEncodingSummaryCache()
        {
            _supportedEncodingSummaryCache = null;
        }

        private string BuildSupportedEncodingSummary()
        {
            var labels = new List<string>(4);
            if (SupportsJsonEncoding) labels.Add("JSON");
            if (SupportsProtobufEncoding) labels.Add("Protobuf");
            if (SupportsMsgPackEncoding) labels.Add("MsgPack");
            return labels.Count == 0 ? "none" : string.Join(", ", labels);
        }
    }
}
