// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core
// Purpose: Defines core Rerun runtime concepts shared by encoding, transport, and Unity layers.

using System;

namespace Unity.RerunSDK.Core
{
    /// <summary>
    /// Provides Rerun Runtime support for Unity2Rerun.
    /// </summary>
    internal class RerunRuntime : IDisposable
    {
        public string ApplicationId { get; }
        public string RecordingId { get; }

        private readonly IRerunBackend _backend;
        private readonly RerunTimelineClock _timelines = new RerunTimelineClock();

        public bool IsRunning { get; private set; }

        public RerunRuntime(string applicationId, IRerunBackend backend)
            : this(applicationId, backend, Guid.NewGuid().ToString())
        {
        }

        internal RerunRuntime(string applicationId, IRerunBackend backend, string recordingId)
        {
            ApplicationId = applicationId;
            RecordingId = recordingId;
            _backend = backend;
        }
        /// <summary>
        /// Starts the component or service and prepares its runtime resources.
        /// </summary>
        public void Start()
        {
            if (IsRunning) return;
            _backend.Initialize(this);
            IsRunning = true;
        }
        /// <summary>
        /// Updates the active Rerun timeline state used by later log calls.
        /// </summary>
        public void SetTimeline(string name, long value, RerunTimelineKind kind)
        {
            if (!IsRunning) return;
            _timelines.Set(name, value, kind);
        }
        /// <summary>
        /// Updates the active Rerun timeline state used by later log calls.
        /// </summary>
        public void SetTime(RerunTimeline timeline, long value)
        {
            if (!IsRunning) return;
            _timelines.Set(timeline.Name, value, RerunTimelineKind.Sequence);
        }
        /// <summary>
        /// Returns the current runtime value or snapshot.
        /// </summary>
        public long GetTime(RerunTimeline timeline)
        {
            return _timelines.Get(timeline.Name);
        }
        /// <summary>
        /// Updates the active Rerun timeline state used by later log calls.
        /// </summary>
        public void ResetTime(string name)
        {
            _timelines.Reset(name);
        }
        /// <summary>
        /// Updates the active Rerun timeline state used by later log calls.
        /// </summary>
        public void ResetAllTimes()
        {
            _timelines.ResetAll();
        }

        /// Snapshot all active timelines plus auto-maintained log_tick / log_time.
        public RerunTimelineSnapshot CaptureTimelineSnapshot()
        {
            return _timelines.Capture();
        }
        /// <summary>
        /// Stops the component or service and releases owned runtime resources.
        /// </summary>
        public void Stop()
        {
            if (!IsRunning) return;
            IsRunning = false;
            try
            {
                _backend.Flush();
            }
            finally
            {
                _backend.Shutdown();
            }
        }
        /// <summary>
        /// Stops the component or service and releases owned runtime resources.
        /// </summary>
        public void Dispose()
        {
            if (IsRunning) Stop();
        }
    }
}
