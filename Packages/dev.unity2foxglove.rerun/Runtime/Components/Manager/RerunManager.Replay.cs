// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components
// Purpose: Replays a recording in the scene instead of recording.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.IO.Rrd;
using UnityEngine;

namespace Unity.RerunSDK.Unity
{
    public partial class RerunManager
    {
        private const int NamesInMessages = 5;

        /// <summary>Replays of all Managers. The control server reads it on its own thread.</summary>
        private static int _runningReplays;

        [SerializeField, Tooltip("Replay a recording when the scene starts. Nothing is recorded or sent then.")]
        private bool _enableReplay;

        [SerializeField, Tooltip("Recording to replay. Relative paths start at the Unity project. {PERSISTENT} is replaced.")]
        private string _replayFilePath = "";

        [SerializeField, Tooltip("Play as soon as the file is open. Otherwise the replay waits at the start.")]
        private bool _replayAutoPlay = true;

        [SerializeField, Min(0f), Tooltip("1 is the recorded speed.")]
        private float _replaySpeed = 1f;

        [SerializeField, Tooltip("Start again at the end.")]
        private bool _replayLoop;

        [SerializeField, Tooltip("Objects for entity paths that no publisher and no object name gives.")]
        private List<RerunReplayTarget> _replayTargets = new List<RerunReplayTarget>();

        private RrdReplayPlayer _replay;
        private RerunReplayScene _replayScene;
        private string _replayError = "";

        /// <summary>A replay is open or being opened. Nothing is recorded meanwhile.</summary>
        public bool IsReplaying => _replay != null;

        /// <summary>True while any Manager replays a recording: nothing else may change the scene then.</summary>
        internal static bool IsSceneReplayed => Volatile.Read(ref _runningReplays) > 0;

        public RerunReplayState ReplayState
        {
            get
            {
                if (_replay == null) return _replayError.Length > 0 ? RerunReplayState.Failed : RerunReplayState.Off;
                if (!_replay.IsOpen) return RerunReplayState.Opening;
                return _replay.IsPlaying ? RerunReplayState.Playing : RerunReplayState.Paused;
            }
        }

        /// <summary>Why the last replay failed, or an empty string.</summary>
        public string ReplayError => _replayError;

        /// <summary>Seconds since the start of the recording.</summary>
        public double ReplayTime => _replay?.Time ?? 0;

        /// <summary>Length of the recording in seconds. Zero until the file is open.</summary>
        public double ReplayDuration => _replay?.Length ?? 0;

        /// <summary>The recording that the next call of <see cref="StartReplay"/> opens.</summary>
        public string ReplayFilePath
        {
            get => _replayFilePath;
            set => _replayFilePath = value;
        }

        /// <summary>1 is the recorded speed.</summary>
        public float ReplaySpeed
        {
            get => _replaySpeed;
            set => _replaySpeed = value;
        }

        public bool ReplayLoop
        {
            get => _replayLoop;
            set => _replayLoop = value;
        }

        internal IReadOnlyList<RerunReplayTarget> ReplayTargets => _replayTargets;
        internal RerunReplayScene ReplayScene => _replayScene;
        internal bool IsReadingReplay => _replay != null && _replay.IsReading;

        /// <summary>
        /// Opens <see cref="ReplayFilePath"/> in the background and moves the recorded objects of the scene. Returns false during
        /// a recording and if this component is disabled. Problems with the file are reported by <see cref="ReplayState"/> and
        /// <see cref="ReplayError"/>.
        /// </summary>
        public bool StartReplay()
        {
            if (!isActiveAndEnabled)
            {
                Debug.LogWarning("[Rerun] Enable the RerunManager before you start a replay.");
                return false;
            }
            if (IsRecording)
            {
                Debug.LogWarning("[Rerun] Stop the recording before you start a replay.");
                return false;
            }
            StopRecording();
            StopReplay();

            var path = RerunRecordingPath.File(_replayFilePath, Path.Combine(Application.dataPath, ".."), Application.persistentDataPath);
            _replay = new RrdReplayPlayer(() => RerunRecordingPath.OpenRead(path));
            Interlocked.Increment(ref _runningReplays);
            if (_replayAutoPlay) _replay.Play();
            return true;
        }

        /// <summary>Closes the file and puts all objects back to where they were before the replay.</summary>
        public void StopReplay()
        {
            _replayError = "";
            if (_replay == null) return;
            CloseReplay();
            Debug.Log("[Rerun] Replay stopped");
        }

        /// <summary>Starts again if the replay is at its end.</summary>
        public void PlayReplay() => _replay?.Play();

        public void PauseReplay() => _replay?.Pause();

        /// <summary>Goes to a time in seconds since the start of the recording. The scene follows a moment later.</summary>
        public void SeekReplay(double seconds) => _replay?.Seek(seconds);

        /// <summary>
        /// Selects the object that follows an entity path, also during a replay. Without a target, the object is searched again.
        /// </summary>
        public void SetReplayTarget(string entityPath, Transform target)
        {
            _replayTargets.RemoveAll(other => RerunReplayTargets.PathOf(other.EntityPath) == RerunReplayTargets.PathOf(entityPath));
            if (target != null) _replayTargets.Add(new RerunReplayTarget { EntityPath = entityPath, Target = target });
            _replayScene?.Dispose();
            _replayScene = null;
        }

        private void LateUpdate()
        {
            // After scripts and animations, so that they do not move the objects away again.
            // A recording has real time, so Time.timeScale does not matter. A pause of the Editor counts as one frame.
            AdvanceReplay(Mathf.Min(Time.unscaledDeltaTime, Time.maximumDeltaTime));
        }

        internal void AdvanceReplay(double seconds)
        {
            if (_replay == null) return;
            _replay.Speed = _replaySpeed;
            _replay.Loop = _replayLoop;
            _replay.Advance(seconds);
            if (_replay.Error.Length > 0)
            {
                _replayError = _replay.Error;
                CloseReplay();
                Debug.LogError($"[Rerun] The replay of {_replayFilePath} failed: {_replayError}");
                return;
            }
            if (!_replay.IsOpen) return;

            if (_replayScene == null)
            {
                _replayScene = new RerunReplayScene(_replay.Entities, _replayTargets);
                Debug.Log($"[Rerun] Replay of {_replayFilePath}: {_replay.Length:0.0} s, {_replayScene.ObjectCount} objects"
                    + (_replayScene.MissingPaths.Count == 0 ? "" : $". Not in the scene: {NamesOf(_replayScene.MissingPaths)}"));
            }
            _replayScene.Show(_replay.Values);
        }

        /// <summary>A few names and the number of the others.</summary>
        internal static string NamesOf(IReadOnlyCollection<string> paths)
            => string.Join(", ", paths.Take(NamesInMessages)) + (paths.Count > NamesInMessages ? $" and {paths.Count - NamesInMessages} more" : "");

        /// <summary>Starts what the settings ask for. A replay comes first, because recording is on by default.</summary>
        internal void StartAutomatically()
        {
            if (_enableReplay) StartReplay();
            else if (_recordOnStart) StartRecording();
        }

        private void CloseReplay()
        {
            _replayScene?.Dispose();
            _replayScene = null;
            _replay.Dispose();
            _replay = null;
            Interlocked.Decrement(ref _runningReplays);
        }
    }
}
