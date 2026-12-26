// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Manager
// Purpose: Starts and stops the background output session and reports its state.

using System;
using System.Threading;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Transport;
using Unity.RerunSDK.Transport.Grpc;
using UnityEngine;

namespace Unity.RerunSDK.Unity
{
    public partial class RerunManager
    {
        private const int FileQueueMessages = 8192;
        private const long FileQueueBytes = 128L * 1024 * 1024;
        private const int StopTimeoutMilliseconds = 3000;

        /// <summary>
        /// Returns the current state of the live output, or of the last one after recording has stopped.
        /// </summary>
        public RerunTransportStatsSnapshot GetTransportStatsSnapshot()
        {
            return _session?.LiveDiagnostics ?? new RerunTransportStatsSnapshot(
                supported: _outputMode != RerunOutputMode.FileOnly,
                isRunning: false,
                liveState: RerunLiveState.Disabled,
                queueDepth: 0,
                droppedCount: 0,
                reconnectCount: 0,
                sentStoreInfoCount: 0,
                sentDataCount: 0,
                lastError: "");
        }

        /// <summary>
        /// Returns the current state of the file output, or of the last one after recording has stopped.
        /// </summary>
        public RerunOutputDiagnostics GetRecordingDiagnostics() => _session?.Diagnostics ?? default;

        /// <summary>
        /// Starts file and live output. Opening the file and starting the Viewer happen in the background. Does nothing
        /// during a replay.
        /// </summary>
        public void StartRecording()
        {
            if (IsRecording) return;
            if (IsReplaying)
            {
                Debug.LogWarning("[Rerun] Nothing is recorded during a replay. Stop the replay first.");
                return;
            }
            _replayError = "";
            StopRecording();

            _session = null;
            _startError = string.Empty;
            _fileProblemReported = _fileDropReported = _liveProblemReported = _timeProblemReported = false;
            _mainThreadId = Thread.CurrentThread.ManagedThreadId;
            _playing = Application.isPlaying;
            _timelines.Restart();
            Poses.Clear();
            try
            {
                _session = new RerunOutputSession(CreateSessionOptions());
                _sessionOpen = IsRecording;
                if (!_sessionOpen)
                {
                    _session.Stop();
                    ReportOutputProblems();
                    return;
                }
                _generatedLogDiscoveryTimer = 0f;
                DiscoverGeneratedLogSources();
                Debug.Log($"[Rerun] Recording started mode={_outputMode}" + PathForLog());
            }
            catch (Exception ex)
            {
                _startError = ex.Message;
                Debug.LogError($"[Rerun] Failed to start recording: {ex.Message}");
            }
        }

        /// <summary>
        /// Stops both outputs and waits at most 3 seconds until the recording file is complete.
        /// After a timeout the file may be incomplete; <see cref="LastError"/> then says so. With OpenGL and Metal, this can
        /// return later if the graphics card is still busy, but the file is complete within the 3 seconds.
        /// </summary>
        public void StopRecording()
        {
            if (!_sessionOpen) return;
            _sessionOpen = false;
            _generatedLogTimers.Clear();
            _session.Stop(StopTimeoutMilliseconds - FinishBackgroundRows());
            ReportOutputProblems();
            Debug.Log("[Rerun] Recording stopped" + PathForLog());
        }

        /// <summary>
        /// Describes the Viewer for this Manager. A user who asks for the Viewer gets one even without auto-launch.
        /// </summary>
        internal RerunViewerRequest CreateViewerRequest(bool openedByUser)
            => CreateViewerRequest(openedByUser, RerunGrpcEndpoint.Parse(_liveEndpoint));

        private RerunViewerRequest CreateViewerRequest(bool openedByUser, RerunGrpcEndpoint endpoint) => new RerunViewerRequest
        {
            Endpoint = endpoint,
            ExecutablePath = _viewerExecutablePath,
            AutoLaunch = _autoLaunchViewer || openedByUser,
            AllowAttach = _allowAttachToExistingViewer || !_autoLaunchViewer,
            ExpectedServerCertSha256 = _liveExpectedServerCertSha256
        };

        internal RerunOutputSessionOptions CreateSessionOptions() => new RerunOutputSessionOptions
        {
            OutputMode = _outputMode,
            ApplicationId = string.IsNullOrWhiteSpace(_applicationId) ? "unity_app" : _applicationId,
            RrdPath = _outputMode == RerunOutputMode.LiveOnly ? string.Empty : ResolvePath(),
            KeepExistingFiles = true,
            RecordingCompression = _recordingCompression,
            WriteViewCoordinates = _writeViewCoordinates,
            MaximumQueueMessages = FileQueueMessages,
            MaximumQueueBytes = FileQueueBytes,
            ShutdownTimeoutMilliseconds = StopTimeoutMilliseconds,
            GrpcEndpoint = _liveEndpoint,
            AuthToken = RerunGrpcClient.ResolveAuthToken(_liveAuthToken),
            ExpectedServerCertSha256 = _liveExpectedServerCertSha256,
            AllowInsecureRemoteEndpoint = _allowInsecureRemoteEndpoint,
            Reconnect = _reconnect,
            ConnectTimeoutMilliseconds = _connectTimeoutMs,
            ReconnectDelayMilliseconds = _reconnectDelayMs,
            WriteTimeoutMilliseconds = _liveWriteTimeoutMs,
            MaximumLiveQueueMessages = Math.Max(1, _maxLiveQueueMessages),
            MaximumLiveQueueBytes = Math.Max(1024L, _maxLiveQueueBytes),
            MaximumLiveMessageBytes = Math.Max(1024L, _maxLiveSingleMessageBytes),
            PrepareLiveEndpoint = _autoLaunchViewer ? CreateViewerPreparation() : null
        };

        private Func<CancellationToken, RerunGrpcEndpoint> CreateViewerPreparation()
        {
            // Runs in the background, so it gets copies. The session reports an invalid address and keeps the file.
            var address = _liveEndpoint;
            var request = CreateViewerRequest(openedByUser: false, endpoint: default);
            return token =>
            {
                request.Endpoint = RerunGrpcEndpoint.Parse(address);
                return new RerunViewerLauncher().EnsureReady(request, token);
            };
        }

        private string PathForLog() => string.IsNullOrEmpty(ResolvedOutputPath) ? string.Empty : $" -> {ResolvedOutputPath}";

        private void ReportOutputProblems()
        {
            if (_session == null) return;

            var file = _session.Diagnostics;
            if (file.IsFaulted && !_fileProblemReported)
            {
                _fileProblemReported = true;
                Debug.LogError($"[Rerun] Recording to {ResolvedOutputPath} failed: {file.LastError}");
            }
            if (file.Dropped > 0 && !file.IsFaulted && !_fileDropReported
                && _session.OutputMode != RerunOutputMode.LiveOnly)
            {
                _fileDropReported = true;
                Debug.LogWarning($"[Rerun] The recording is missing data: {file.LastError}");
            }

            var live = _session.LiveDiagnostics;
            if (live.LiveState == RerunLiveState.Failed && !_liveProblemReported)
            {
                _liveProblemReported = true;
                Debug.LogWarning($"[Rerun] Live output stopped: {live.LastError}");
            }
        }
    }
}
