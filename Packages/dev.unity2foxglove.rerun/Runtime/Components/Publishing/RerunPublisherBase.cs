// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Publishing
// Purpose: Integrates managed Rerun logging with Unity runtime components.

using System;
using Unity.RerunSDK.Core;
using UnityEngine;

namespace Unity.RerunSDK.Unity
{
    internal enum RerunEntityPathResolutionSource
    {
        Explicit,
        DefaultOnEnable,
        DerivedFromTargetHierarchy,
    }

    /// <summary>
    /// Provides Rerun Publisher Base support for Unity2Rerun.
    /// </summary>
    public abstract class RerunPublisherBase : MonoBehaviour
    {
        [SerializeField, Tooltip("Target RerunManager. Leave empty to auto-detect in the scene.")]
        protected RerunManager _manager;

        [SerializeField, Tooltip("Entity path in the Rerun recording. Leave empty to derive from GameObject.")]
        protected string _entityPath;

        // A component that a script adds uses the rate that the script sets. Unity calls Reset only for components
        // added in the Editor, so only those follow the Manager from the start.
        [SerializeField, Tooltip("Follow the Manager's default publish rate, or use the rate of this component.")]
        protected RerunPublishRateSource _publishRateSource = RerunPublishRateSource.OverrideLocal;

        [SerializeField, Tooltip("Publish rate in Hz. 0 or negative = every frame.")]
        protected float _publishRateHz = 10f;

        [SerializeField, Tooltip("Start publishing automatically when enabled.")]
        protected bool _publishOnEnable = true;

        [SerializeField, Tooltip("Log a warning if no RerunManager is found.")]
        protected bool _warnIfManagerMissing = true;

        private RerunPublishRateLimiter _rateLimiter = new();
        private bool _hasWarnedManagerMissing;
        private int _publishedFrame = -1;
        private int _publishedPoseChanges;
        private RerunOutputs _publishedWithRoom;
        private RerunOutputSession _publishedRecording;

        protected bool IsPublishing { get; set; }

        private long _attempts;

        /// <summary>How often this component has published since it was loaded.</summary>
        internal long PublishedCount => Math.Max(0, _attempts - SkippedCount);

        /// <summary>What this component left out because earlier data was still being encoded.</summary>
        internal virtual long SkippedCount => 0;

        public RerunManager Manager
        {
            get => _manager;
            set => _manager = value;
        }

        public string EntityPath
        {
            get => _entityPath;
            set => _entityPath = value;
        }

        /// <summary>This component's own rate in Hz. Setting it stops following the Manager.</summary>
        public float PublishRateHz
        {
            get => _publishRateHz;
            set
            {
                _publishRateHz = value;
                _publishRateSource = RerunPublishRateSource.OverrideLocal;
                ResetRateLimiter();
            }
        }

        /// <summary>
        /// Selects the Manager's default rate or the rate of this component. Components added in the Editor follow
        /// the Manager. Components added by a script at runtime use their own rate until this is set to
        /// <see cref="RerunPublishRateSource.UseManagerDefault"/>.
        /// </summary>
        public RerunPublishRateSource PublishRateSource
        {
            get => _publishRateSource;
            set
            {
                _publishRateSource = value;
                ResetRateLimiter();
            }
        }

        /// <summary>The rate in Hz this component publishes at. 0 or negative = every frame.</summary>
        public float EffectivePublishRateHz => PublishRateFor(_manager != null ? _manager : FindManager());

        public bool PublishOnEnable
        {
            get => _publishOnEnable;
            set => _publishOnEnable = value;
        }

        public bool WarnIfManagerMissing
        {
            get => _warnIfManagerMissing;
            set => _warnIfManagerMissing = value;
        }

        protected virtual void Reset()
        {
            _publishRateSource = RerunPublishRateSource.UseManagerDefault;
        }

        protected virtual void OnEnable()
        {
            if (_publishOnEnable)
                IsPublishing = true;
        }

        protected virtual void OnDisable()
        {
            IsPublishing = false;
        }

        protected virtual void Update() => PublishIfDue(isNeeded: false);

        /// <summary>
        /// Publishes at this component's own rate, or right away if something else needs its data or if the recording is new.
        /// Publishes only once in a frame of a recording, unless it is needed again after a timeline or a clear of that frame,
        /// or for an output that had no room before.
        /// Returns whether it published.
        /// </summary>
        internal bool PublishIfDue(bool isNeeded)
        {
            if (!IsPublishing)
                return false;

            var manager = ResolveManager();
            var recording = manager != null ? manager.RunningSession : null;
            if (recording == null)
                return false;

            if (_publishedRecording != recording)
            {
                _publishedRecording = recording;
                _publishedFrame = -1;
                ResetRateLimiter();
            }
            var poseChanges = manager.PoseChanges;
            var withRoom = recording.OutputsWithRoom;
            if (Application.isPlaying && _publishedFrame == Time.frameCount)
            {
                if (!isNeeded)
                    return false;

                if (_publishedPoseChanges == poseChanges)
                {
                    if ((withRoom & ~_publishedWithRoom) == RerunOutputs.None)
                        return false;
                    withRoom |= _publishedWithRoom;
                }
            }

            if (!_rateLimiter.CanPublish(PublishRateFor(manager), Time.unscaledTimeAsDouble) && !isNeeded)
                return false;

            _publishedFrame = Time.frameCount;
            _publishedPoseChanges = poseChanges;
            _publishedWithRoom = withRoom;
            PublishNow(manager, ResolveEntityPath());
            return true;
        }

        internal void PublishNow(RerunManager manager, string entityPath)
        {
            PublishNowCore(manager, entityPath);
            CountAttempt();
        }

        internal void CountAttempt() => _attempts++;

        /// <summary>For ticks without anything to publish, so that the Inspector does not show a rate for them.</summary>
        internal void DoNotCountThisAttempt() => _attempts--;

        /// Override in derived publishers to perform the actual log call.
        protected abstract void PublishNowCore(RerunManager manager, string entityPath);

        /// Manual publish, e.g. from a UI button or sample script.
        public void PublishOnce()
        {
            if (TryGetRecording(out var manager, out var entityPath))
                PublishNow(manager, entityPath);
        }

        /// <summary>Finds the Manager and the entity path. Returns false while nothing is recorded.</summary>
        internal bool TryGetRecording(out RerunManager manager, out string entityPath)
        {
            manager = ResolveManager();
            var recording = manager != null && manager.IsRecording;
            entityPath = recording ? ResolveEntityPath() : null;
            return recording;
        }

        private float PublishRateFor(RerunManager manager)
        {
            return LimitPublishRate(_publishRateSource == RerunPublishRateSource.UseManagerDefault && manager != null
                ? manager.DefaultPublishRateHz
                : _publishRateHz);
        }

        internal virtual float LimitPublishRate(float hz) => hz;

        private RerunManager ResolveManager()
        {
            if (_manager != null)
                return _manager;

            var found = FindManager();
            if (found == null && _warnIfManagerMissing && !_hasWarnedManagerMissing)
            {
                Debug.LogWarning($"[Rerun] {GetType().Name}: No RerunManager found in scene. " +
                    "Add a RerunManager to the scene or assign it explicitly in the Inspector.");
                _hasWarnedManagerMissing = true;
            }
            return found;
        }

        internal bool PublishesAutomatically => IsPublishing;

        /// <summary>Returns null if the object has a name that gives no path. Such a component cannot publish.</summary>
        internal string CanonicalEntityPath()
        {
            try
            {
                return RerunEntityPath.Canonical(ResolveEntityPath());
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        internal static RerunManager FindManager()
        {
#if UNITY_2023_1_OR_NEWER
            return FindFirstObjectByType<RerunManager>();
#else
            return FindObjectOfType<RerunManager>();
#endif
        }

        /// <summary>The object whose pose this component writes to its entity path, or null.</summary>
        internal virtual Transform PosedObject => null;

        internal virtual string DefaultEntityPathOnEnable => null;

        internal string ResolveEntityPath()
        {
            if (!string.IsNullOrEmpty(_entityPath))
                return _entityPath;

            return RerunEntityPath.FromGameObject(ResolveDefaultEntityPathGameObject()).Value;
        }

        internal string ResolveEntityPathForInspector(
            string explicitEntityPath,
            Func<string, UnityEngine.Object> objectRefReader,
            Func<string, int> enumIntReader,
            out RerunEntityPathResolutionSource source)
        {
            if (!string.IsNullOrEmpty(explicitEntityPath))
            {
                source = RerunEntityPathResolutionSource.Explicit;
                return explicitEntityPath;
            }

            if ((!Application.isPlaying || !isActiveAndEnabled)
                && !string.IsNullOrEmpty(DefaultEntityPathOnEnable))
            {
                source = RerunEntityPathResolutionSource.DefaultOnEnable;
                return DefaultEntityPathOnEnable;
            }

            source = RerunEntityPathResolutionSource.DerivedFromTargetHierarchy;
            var targetGo = ResolveDefaultEntityPathGameObjectForInspector(objectRefReader, enumIntReader);
            return RerunEntityPath.FromGameObject(targetGo).Value;
        }

        protected virtual GameObject ResolveDefaultEntityPathGameObject()
        {
            return gameObject;
        }

        internal virtual GameObject ResolveDefaultEntityPathGameObjectForInspector(
            Func<string, UnityEngine.Object> objectRefReader,
            Func<string, int> enumIntReader)
        {
            return ResolveDefaultEntityPathGameObject();
        }

        protected void ResetRateLimiter()
        {
            _rateLimiter.Reset();
        }
    }
}
