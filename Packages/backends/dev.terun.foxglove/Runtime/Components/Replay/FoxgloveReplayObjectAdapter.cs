// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Replay
// Purpose: Drives Unity GameObjects from MCAP replay messages via behavior-based pose ownership.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using UnityEngine;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>
    /// Drives Unity GameObjects from MCAP replay messages.
    /// Searches scene for GameObjects matching frame_id / entity_id by name.
    /// Manual FrameMapping / EntityMapping arrays override automatic lookup.
    /// Scene entities map one target Transform per entity; when an entity has
    /// multiple primitives, the adapter applies the first cube/model primitive.
    /// </summary>
    public partial class FoxgloveReplayObjectAdapter : MonoBehaviour
    {
        [Header("Manager")]
        /// <summary>Reference to the scene's FoxgloveManager. Auto-resolved if null.</summary>
        [SerializeField] private FoxgloveManager _manager;

        [Header("Auto-Lookup (by name)")]
        /// <summary>When true, resolve frame/entity IDs by <c>GameObject.Find</c>.</summary>
        [SerializeField] private bool _autoLookup = true;

        [Header("Manual Overrides")]
        /// <summary>Explicit frame_id to Transform mappings.</summary>
        [SerializeField] private FrameMapping[] _frameOverrides = Array.Empty<FrameMapping>();
        /// <summary>Explicit entity_id to Transform mappings.</summary>
        [SerializeField] private EntityMapping[] _entityOverrides = Array.Empty<EntityMapping>();

        [Header("Topics")]
        /// <summary>Process frame-transform pose messages, regardless of topic name.</summary>
        [SerializeField] private bool _driveTf = true;
        /// <summary>Process scene update messages, regardless of topic name.</summary>
        [SerializeField] private bool _driveScene = true;

        /// <summary>Maps a frame_id string to a Unity Transform.</summary>
        [System.Serializable]
        public struct FrameMapping
        {
            /// <summary>Foxglove frame_id (child frame).</summary>
            public string ChildFrameId;
            /// <summary>Target Transform in the scene.</summary>
            public Transform Target;
        }

        /// <summary>Maps an entity_id string to a Unity Transform.</summary>
        [System.Serializable]
        public struct EntityMapping
        {
            /// <summary>Foxglove entity ID.</summary>
            public string EntityId;
            /// <summary>Target Transform in the scene.</summary>
            public Transform Target;
        }

        // ── Internal state ──
        /// <summary>Lookup cache for frame_id to Transform.</summary>
        private readonly Dictionary<string, Transform> _frameCache = new();
        /// <summary>Lookup cache for entity_id to Transform.</summary>
        private readonly Dictionary<string, Transform> _entityCache = new();
        /// <summary>Per-session negative cache for frame IDs that failed auto-lookup.</summary>
        private readonly HashSet<string> _missedFrames = new();
        /// <summary>Per-session negative cache for entity IDs that failed auto-lookup.</summary>
        private readonly HashSet<string> _missedEntities = new();
        /// <summary>Transform instance lookup used when deferred poses resolve after the init window.</summary>
        private readonly Dictionary<int, Transform> _transformByPoseKey = new();
        /// <summary>Local channel overrides used when heuristic topic fallback fails to decode.</summary>
        private readonly Dictionary<ushort, ReplayChannelBehavior> _channelBehaviorOverrides = new();
        /// <summary>Renderer cache for replay colour application hot paths.</summary>
        private readonly Dictionary<int, Renderer> _rendererCache = new();
        private readonly Dictionary<Renderer, ReplayModelColorOverride> _modelColorOverrides = new();
        /// <summary>Pure pose ownership state for the active replay session.</summary>
        private readonly ReplayPoseOwnershipArbiter _poseArbiter = new();
        /// <summary>Suppresses duplicate warnings for missing frames.</summary>
        private readonly HashSet<string> _warnedFrames = new();
        /// <summary>Suppresses duplicate warnings for missing entities.</summary>
        private readonly HashSet<string> _warnedEntities = new();
        /// <summary>Suppresses duplicate warnings for unparseable topics.</summary>
        private readonly HashSet<string> _warnedTopics = new();
        /// <summary>Reusable MaterialPropertyBlock for colour application.</summary>
        private MaterialPropertyBlock _propBlock;
        /// <summary>Whether this adapter is currently subscribed to replay messages.</summary>
        private bool _subscribed;
        private bool _hasReplaySession;
        private ulong _activeReplayStartTimeNs;
        private ulong _activeReplaySessionId;
        /// <summary>Disabled trace hook used only for manual before/after replay pose investigations.</summary>
        private const bool ReplayPoseTraceEnabled = false;

        /// <summary>
        /// Resolves the FoxgloveManager and loads manual FrameMapping and
        /// EntityMapping overrides into the lookup cache.
        /// </summary>
        private void Awake()
        {
            ResolveManager();
            LoadManualOverrides();
        }

        private void Start()
        {
            EnsureMappingArrays();
            foreach (var fm in _frameOverrides)
                LoadFrameOverride(fm);
            foreach (var em in _entityOverrides)
                LoadEntityOverride(em);
            SubscribeReplay();
        }

        private void OnValidate()
        {
            EnsureMappingArrays();
        }

        /// <summary>Subscribes to replay messages while the component is enabled.</summary>
        private void OnEnable()
        {
            ResolveManager();
            LoadManualOverrides();
            SubscribeReplay();
        }

        /// <summary>Unsubscribes from replay messages when the component is disabled.</summary>
        private void OnDisable()
        {
            UnsubscribeReplay();
            ResetPoseOwnershipSession();
        }

        /// <summary>Ensures replay messages are detached during object destruction.</summary>
        private void OnDestroy()
        {
            UnsubscribeReplay();
            ResetPoseOwnershipSession();
        }

        private void ResolveManager()
        {
            if (_manager == null)
                _manager = FindFirstObjectByType<FoxgloveManager>();
        }

        private void EnsureMappingArrays()
        {
            if (_frameOverrides == null)
                _frameOverrides = Array.Empty<FrameMapping>();
            if (_entityOverrides == null)
                _entityOverrides = Array.Empty<EntityMapping>();
        }

        private void LoadManualOverrides()
        {
            EnsureMappingArrays();
            foreach (var fm in _frameOverrides)
            {
                LoadFrameOverride(fm);
            }

            foreach (var em in _entityOverrides)
            {
                LoadEntityOverride(em);
            }
        }

        private void LoadFrameOverride(FrameMapping mapping)
        {
            if (string.IsNullOrEmpty(mapping.ChildFrameId) || mapping.Target == null)
                return;

            _frameCache[mapping.ChildFrameId] = mapping.Target;
            _missedFrames.Remove(mapping.ChildFrameId);
            _warnedFrames.Remove(mapping.ChildFrameId);
        }

        private void LoadEntityOverride(EntityMapping mapping)
        {
            if (string.IsNullOrEmpty(mapping.EntityId) || mapping.Target == null)
                return;

            _entityCache[mapping.EntityId] = mapping.Target;
            _missedEntities.Remove(mapping.EntityId);
            _warnedEntities.Remove(mapping.EntityId);
        }

        private void SubscribeReplay()
        {
            if (_subscribed || _manager == null) return;
            _manager.OnReplayMessageContext += OnReplayMessage;
            _manager.OnReplayBatchCompleted += OnReplayBatchCompleted;
            _subscribed = true;
        }

        private void UnsubscribeReplay()
        {
            if (!_subscribed) return;
            if (_manager != null)
            {
                _manager.OnReplayMessageContext -= OnReplayMessage;
                _manager.OnReplayBatchCompleted -= OnReplayBatchCompleted;
            }
            _subscribed = false;
        }

        /// <summary>
        /// Receives replay messages with source context and routes pose-capable
        /// payloads through behavior-based ownership arbitration.
        /// </summary>
        private void OnReplayMessage(ReplayMessageContext context)
        {
            if (context.Payload == null) return;

            try
            {
                EnsureReplaySession(context);

                var encoding = context.MessageEncoding;
                var legacyEncoding = string.IsNullOrEmpty(encoding);
                if (string.Equals(encoding, "json", StringComparison.OrdinalIgnoreCase)
                    || (legacyEncoding && ReplayPoseReader.LooksLikeJsonObject(context.Payload)))
                {
                    var json = ReplayPoseReader.ParseJsonObject(context.Payload);
                    var behavior = ResolveBehavior(context, json);
                    if (behavior == ReplayChannelBehavior.FrameTransformPose && _driveTf)
                        HandleFrameTransform(json, context);
                    else if (behavior == ReplayChannelBehavior.ScenePrimitivePose && _driveScene)
                        HandleSceneUpdate(json, context);
                    return;
                }

                if (!legacyEncoding && !string.Equals(encoding, "protobuf", StringComparison.OrdinalIgnoreCase))
                    return;

                var protobufBehavior = ResolveBehavior(context, null);
                if (protobufBehavior == ReplayChannelBehavior.FrameTransformPose && _driveTf)
                    HandleFrameTransform(ReplayPoseReader.ParseProtobuf(ReplayPoseReader.GetFrameTransformProtoTypeName(context.SchemaName), context.Payload), context);
                else if (protobufBehavior == ReplayChannelBehavior.ScenePrimitivePose && _driveScene)
                    HandleSceneUpdate(ReplayPoseReader.ParseProtobuf("Foxglove.SceneUpdate", context.Payload), context);
            }
            catch (Exception ex) when (ReplayPoseReader.IsRecoverableReplayException(ex))
            {
                var warningKey = string.IsNullOrEmpty(context.Topic) ? context.SchemaName : context.Topic;
                if (_warnedTopics.Add(warningKey ?? string.Empty))
                    Debug.LogWarning($"[Foxglove Replay] Failed to process replay channel {context.ChannelId} ({warningKey}): {ReplayPoseReader.FormatReplayException(ex)}");
            }
        }

        private ReplayChannelBehavior ResolveBehavior(ReplayMessageContext context, JObject json)
        {
            if (_channelBehaviorOverrides.TryGetValue(context.ChannelId, out var overrideBehavior))
                return overrideBehavior;

            var behavior = _manager != null
                ? _manager.GetReplayChannelBehavior(context.ChannelId)
                : ReplayChannelBehavior.NotLoaded;
            if (behavior == ReplayChannelBehavior.NonPose)
                return behavior;

            if (behavior != ReplayChannelBehavior.NotLoaded
                && behavior != ReplayChannelBehavior.Unclassified)
                return behavior;

            if (json != null)
            {
                var jsonBehavior = ReplayChannelBehaviorClassifier.ClassifyJsonObject(json);
                if (jsonBehavior != ReplayChannelBehavior.NonPose)
                {
                    CacheResolvedBehavior(context.ChannelId, jsonBehavior);
                    return jsonBehavior;
                }
            }

            var classified = behavior == ReplayChannelBehavior.NotLoaded
                ? ReplayChannelBehaviorClassifier.ClassifyChannel(context.MessageEncoding, context.SchemaName, context.SchemaEncoding, context.Topic)
                : behavior;
            CacheResolvedBehavior(context.ChannelId, classified);
            return classified;
        }

        private void CacheResolvedBehavior(ushort channelId, ReplayChannelBehavior behavior)
        {
            if (behavior != ReplayChannelBehavior.NonPose
                && behavior != ReplayChannelBehavior.Unclassified
                && behavior != ReplayChannelBehavior.NotLoaded)
                _channelBehaviorOverrides[channelId] = behavior;
        }

        private void OnReplayBatchCompleted(ReplayBatchContext context)
        {
            if (!_hasReplaySession || !IsSameReplaySession(context))
                return;

            FlushDeferredScenePoses(context);
        }

        private void EnsureReplaySession(ReplayMessageContext context)
        {
            if (_hasReplaySession && IsSameReplaySession(context))
                return;

            ResetPoseOwnershipSession();
            _activeReplayStartTimeNs = context.ReplayStartTimeNs;
            _activeReplaySessionId = context.ReplaySessionId;
            _hasReplaySession = true;
        }

        private bool IsSameReplaySession(ReplayMessageContext context)
        {
            if (context.ReplaySessionId != 0UL || _activeReplaySessionId != 0UL)
                return _activeReplaySessionId == context.ReplaySessionId;

            return _activeReplayStartTimeNs == context.ReplayStartTimeNs;
        }

        private bool IsSameReplaySession(ReplayBatchContext context)
        {
            if (context.ReplaySessionId != 0UL || _activeReplaySessionId != 0UL)
                return _activeReplaySessionId == context.ReplaySessionId;

            return _activeReplayStartTimeNs == context.ReplayStartTimeNs;
        }

        private void ResetPoseOwnershipSession()
        {
            _poseArbiter.Reset();
            _transformByPoseKey.Clear();
            _channelBehaviorOverrides.Clear();
            foreach (var entry in _modelColorOverrides)
                entry.Value.Restore(entry.Key, _propBlock);
            _modelColorOverrides.Clear();
            _rendererCache.Clear();
            _missedFrames.Clear();
            _missedEntities.Clear();
            _warnedFrames.Clear();
            _warnedEntities.Clear();
            _warnedTopics.Clear();
            _hasReplaySession = false;
            _activeReplayStartTimeNs = 0;
            _activeReplaySessionId = 0;
        }

        private void FlushDeferredScenePoses(ReplayBatchContext context)
        {
            if (!_poseArbiter.IsDeferralActive)
                return;

            foreach (var decision in _poseArbiter.EndInitDeferral())
            {
                if (TryGetLivePoseTarget(decision.TransformKey, out var target))
                {
                    ApplyPoseSample(target, decision.Pose);
                    TracePoseWrite("held-scene", context, decision.OwnerChannelId.ToString(), target);
                }
            }
        }

        private bool TryGetLivePoseTarget(int transformKey, out Transform target)
        {
            if (_transformByPoseKey.TryGetValue(transformKey, out target) && target != null)
                return true;

            RemoveStalePoseTarget(transformKey);
            target = null;
            return false;
        }

        private void RemoveStalePoseTarget(int transformKey)
            => _transformByPoseKey.Remove(transformKey);

        /// <summary>
        /// Source-shape anchor for Phase115GValidation check 115G-C8. Keep this with
        /// _channelBehaviorOverrides unless that validation is intentionally updated.
        /// </summary>
        private static bool IsTopicFallbackBehavior(ReplayMessageContext context)
        {
            if (!string.IsNullOrWhiteSpace(context.SchemaName))
                return false;

            if (!(string.IsNullOrEmpty(context.MessageEncoding)
                  || string.Equals(context.MessageEncoding, "protobuf", StringComparison.OrdinalIgnoreCase)))
                return false;

            return string.Equals(context.Topic, "/tf", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(context.Topic, "/tf_static", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(context.Topic, "/scene", StringComparison.OrdinalIgnoreCase);
        }
    }
}
