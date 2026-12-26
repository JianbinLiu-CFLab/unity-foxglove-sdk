// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components
// Purpose: Integrates managed Rerun logging with Unity runtime components.

using System.Collections.Generic;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Transport.Grpc;
using UnityEngine;

namespace Unity.RerunSDK.Unity
{
    /// <summary>
    /// Coordinates recording lifecycle, timelines, file output, live transport, and public log APIs.
    /// </summary>
    [AddComponentMenu("Rerun/Rerun Manager")]
    public partial class RerunManager : MonoBehaviour
    {
        /// <summary>Polling interval for discovering generated log source components in active scenes.</summary>
        private const float GeneratedLogDiscoveryIntervalSeconds = 1f;

        [SerializeField, Tooltip("Application name shown in Rerun Viewer.")]
        private string _applicationId = "unity_app";

        [SerializeField, Tooltip("Output mode: file, live, or both.")]
        private RerunOutputMode _outputMode = RerunOutputMode.FileOnly;

        [SerializeField, Tooltip("Folder for .rrd files. Relative folders start at the Unity project; empty means Recordings. {PERSISTENT} and {TIMESTAMP} are replaced.")]
        private string _recordingDirectory = "";

        [SerializeField, Tooltip("Start of the .rrd file name. The UTC start time is added to every file.")]
        private string _recordingPrefix = RerunRecordingPath.DefaultPrefix;

        // Only read from older scenes; its value moves to the folder and the prefix.
        [SerializeField, HideInInspector]
        private string _outputPath = "";

        [SerializeField, Tooltip("Publish rate in Hz for publishers that follow the Manager. 0 or negative = every frame.")]
        private float _defaultPublishRateHz = 10f;

        [SerializeField, Tooltip("Compression for .rrd file recording only. Live gRPC output remains uncompressed.")]
        private RerunRecordingCompression _recordingCompression = RerunRecordingCompression.None;

        [SerializeField, Tooltip("Automatically start recording on Start.")]
        private bool _recordOnStart = true;

        [SerializeField, Tooltip("Keep Unity running while Rerun Viewer or sidecar browser has focus.")]
        private bool _runInBackground = true;

        [SerializeField, Tooltip("Write ViewCoordinates on world entity at recording start.")]
        private bool _writeViewCoordinates = true;

        // -- Live settings --

        [SerializeField, Tooltip("Rerun gRPC endpoint for live transport.")]
        private string _liveEndpoint = "rerun+http://127.0.0.1:9876/proxy";

        [SerializeField, Tooltip("Automatically launch Rerun Viewer if needed.")]
        private bool _autoLaunchViewer = true;

        [SerializeField, Tooltip("Full path to rerun executable. Empty = auto-detect from PATH.")]
        private string _viewerExecutablePath = "";

        [SerializeField, Tooltip("Connection timeout in milliseconds.")]
        private int _connectTimeoutMs = 3000;

        [SerializeField, Tooltip("Keep trying to reach the Viewer after a failed or lost connection.")]
        private bool _reconnect = true;

        [SerializeField, Tooltip("Reconnect delay in milliseconds.")]
        private int _reconnectDelayMs = 1000;

        [SerializeField, Tooltip("Maximum live message queue size before dropping.")]
        private int _maxLiveQueueMessages = 2048;

        [SerializeField, Tooltip("Maximum live message queue retained bytes before dropping.")]
        private long _maxLiveQueueBytes = RerunGrpcClient.DefaultMaxQueueBytes;

        [SerializeField, Tooltip("Maximum single live message size in bytes before dropping.")]
        private long _maxLiveSingleMessageBytes = RerunGrpcClient.DefaultMaxSingleMessageBytes;

        [SerializeField, Tooltip("Per-message live gRPC write deadline in milliseconds before reconnecting.")]
        private int _liveWriteTimeoutMs = RerunGrpcClient.DefaultWriteTimeoutMs;

        [SerializeField, Tooltip("Allow attaching to an already-running Viewer on the configured endpoint instead of launching an owned ephemeral Viewer.")]
        private bool _allowAttachToExistingViewer = false;

        [SerializeField, Tooltip("Allow plaintext rerun+http:// endpoints for non-loopback hosts (disabled by default; require rerun+https:// for remote peers).")]
        private bool _allowInsecureRemoteEndpoint = false;

        [SerializeField, Tooltip("Optional hex SHA-256 server certificate fingerprint required for rerun+https:// peers.")]
        private string _liveExpectedServerCertSha256 = "";

        // Runtime-only bearer capability token (never serialized into scene/prefab YAML assets).
        private string _liveAuthToken = "";

        private readonly RerunTimelineClock _timelines = new RerunTimelineClock();
        private volatile RerunOutputSession _session;
        [System.NonSerialized] private bool _sessionOpen;
        private bool _startedOnce;
        private bool _playing;
        private int _mainThreadId;
        private bool _fileProblemReported;
        private bool _fileDropReported;
        private bool _liveProblemReported;
        private string _startError = "";
        private readonly Dictionary<IRerunGeneratedLogSource, float[]> _generatedLogTimers = new();
        private readonly List<IRerunGeneratedLogSource> _generatedLogSnapshot = new();
        private readonly List<IRerunGeneratedLogSource> _generatedLogStale = new();
        /// <summary>Shared registry populated by generated log sources as they become active.</summary>
        private static readonly List<IRerunGeneratedLogSource> GeneratedLogSources = new();
        private float _generatedLogDiscoveryTimer;
        private bool _warnedBoxes3DRotationLengthMismatch;
        private bool _warnedBoxes3DColorLengthMismatch;
        private bool _warnedPoints3DColorLengthMismatch;
        private bool _warnedPoints3DRadiusLengthMismatch;

        /// <summary>True while at least one output accepts data.</summary>
        public bool IsRecording => RunningSession != null;

        /// <summary>The session that accepts data, or null. Read it once per call: rows may be logged from any thread.</summary>
        internal RerunOutputSession RunningSession
        {
            get
            {
                var session = _session;
                return session != null && session.IsRunning ? session : null;
            }
        }

        private RerunPublishedPoses _poses;

        /// <summary>Where the Viewer shows the entities of this recording.</summary>
        internal RerunPublishedPoses Poses => _poses ??= new RerunPublishedPoses(this);

        public RerunLiveState LiveState => GetTransportStatsSnapshot().LiveState;

        /// <summary>
        /// The path of the current or last recording. Until its file is open, a number can be added to the name.
        /// </summary>
        public string ResolvedOutputPath => _session?.FilePath ?? string.Empty;

        /// <summary>The latest file or live problem of the current or last recording, or an empty string.</summary>
        public string LastError
        {
            get
            {
                var session = _session;
                if (session == null) return _startError;
                var file = session.Diagnostics.LastError;
                var live = session.LiveDiagnostics.LastError;
                return session.OutputMode == RerunOutputMode.LiveOnly
                    ? (live.Length > 0 ? live : file)
                    : (file.Length > 0 ? file : live);
            }
        }

        /// <summary>Publish rate in Hz for publishers that follow the Manager.</summary>
        public float DefaultPublishRateHz
        {
            get => _defaultPublishRateHz;
            set => _defaultPublishRateHz = value;
        }

        public RerunRecordingCompression RecordingCompression
        {
            get => _recordingCompression;
            set => _recordingCompression = value;
        }

        /// <summary>
        /// Sets an optional runtime-only Bearer capability token for live gRPC metadata.
        /// Tokens are never serialized into Unity scene or prefab assets; if unset, <c>UNITY2RERUN_LIVE_AUTH_TOKEN</c> is checked.
        /// </summary>
        public void SetLiveAuthToken(string token)
        {
            _liveAuthToken = string.IsNullOrWhiteSpace(token) ? "" : token.Trim();
        }
    }
}
