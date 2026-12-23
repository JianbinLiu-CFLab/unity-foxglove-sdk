// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Manager
// Purpose: Configures runtime services that are derived from FoxgloveManager inspector state.

using System.IO;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Transport;
using UnityEngine;

namespace Unity.FoxgloveSDK.Components
{
    public partial class FoxgloveManager
    {
        /// <summary>
        /// Converts seconds to milliseconds for playback-control windows.
        /// </summary>
        private const long PlaybackMillisecondsPerSecond = 1000L;

        /// <summary>
        /// Converts milliseconds to nanoseconds for playback-control timestamps.
        /// </summary>
        private const long NanosecondsPerMillisecond = 1_000_000L;

        /// <summary>
        /// Converts seconds to nanoseconds for playback-control durations.
        /// </summary>
        private const long NanosecondsPerSecond = 1_000_000_000L;

        /// <summary>
        /// Converts MCAP recording chunk sizes from kilobytes to bytes.
        /// </summary>
        private const int RecordingBytesPerKilobyte = 1024;

        /// <summary>
        /// Project-relative folder used when the recording directory is left empty.
        /// </summary>
        private const string DefaultRecordingDirectoryName = "Recordings";

        /// <summary>
        /// Timestamp format appended to generated recording file names.
        /// </summary>
        private const string RecordingTimestampFormat = "yyyyMMdd_HHmmss_fffffff'Z'";

        /// <summary>
        /// MCAP compression string for LZ4 output.
        /// </summary>
        private const string Lz4CompressionName = "lz4";

        /// <summary>
        /// MCAP compression string for Zstandard output.
        /// </summary>
        private const string ZstdCompressionName = "zstd";

        /// <summary>
        /// MCAP compression string for uncompressed output.
        /// </summary>
        private const string NoCompressionName = "";

        /// <summary>
        /// Unix epoch used for playback-control wall-clock conversion.
        /// </summary>
        private static readonly System.DateTime UnixEpochUtc = new System.DateTime(1970, 1, 1);

        /// <summary>
        /// Registers asset roots from the Inspector list with the runtime.
        /// </summary>
        private void RegisterAssetRoots()
        {
            if (_assetRoots == null)
            {
                return;
            }

            foreach (var ar in _assetRoots)
            {
                if (ar.uriPrefix == null || ar.localRoot == null
                    || string.IsNullOrEmpty(ar.uriPrefix) || string.IsNullOrEmpty(ar.localRoot))
                {
                    continue;
                }

                var absRoot = Path.IsPathRooted(ar.localRoot)
                    ? ar.localRoot
                    : Path.GetFullPath(Path.Combine(Application.dataPath, "..", ar.localRoot));
                _runtime.RegisterAssetRoot(ar.uriPrefix, absRoot, ar.MaxBytesOrDefault);
            }
        }

        /// <summary>
        /// Configures playback-control bounds when playback control is enabled.
        /// </summary>
        private void SetupPlaybackControl()
        {
            if (!_enablePlaybackControl)
            {
                return;
            }

            var nowMs = (long)(System.DateTime.UtcNow - UnixEpochUtc).TotalMilliseconds;
            if (_playbackDurationSeconds <= 0f || float.IsNaN(_playbackDurationSeconds) || float.IsInfinity(_playbackDurationSeconds))
            {
                Debug.LogWarning("[Foxglove] Playback control disabled because Playback Duration Seconds must be positive.");
                return;
            }

            if (float.IsNaN(_playbackStartOffsetSeconds) || float.IsInfinity(_playbackStartOffsetSeconds))
            {
                Debug.LogWarning("[Foxglove] Playback control disabled because Playback Start Offset Seconds must be finite.");
                return;
            }

            var startMs = nowMs + (long)(_playbackStartOffsetSeconds * PlaybackMillisecondsPerSecond);
            if (startMs < 0)
            {
                Debug.LogWarning("[Foxglove] Playback control disabled because the computed playback start is before Unix epoch.");
                return;
            }

            var startNs = (ulong)(startMs * NanosecondsPerMillisecond);
            var durationNsDouble = _playbackDurationSeconds * (double)NanosecondsPerSecond;
            if (durationNsDouble > ulong.MaxValue || durationNsDouble > ulong.MaxValue - startNs)
            {
                Debug.LogWarning("[Foxglove] Playback control disabled because the computed playback window is too large.");
                return;
            }

            var durationNs = (ulong)durationNsDouble;
            var endNs = startNs + durationNs;
            _runtime.EnablePlaybackControl(startNs, endNs);
        }

        /// <summary>
        /// Configures MCAP recording, including output directory, file name, compression, and coordinate mode.
        /// </summary>
        private bool SetupRecording()
        {
            CleanupPendingRecordingSidecar();

            if (!_enableRecording)
            {
                _runtime.DisableRecording();
                return true;
            }

            var dir = string.IsNullOrEmpty(_recordingDirectory)
                ? Path.Combine(ProjectRoot, DefaultRecordingDirectoryName)
                : ResolveProjectPath(_recordingDirectory);
            Directory.CreateDirectory(dir);
            var timestamp = System.DateTime.UtcNow.ToString(RecordingTimestampFormat, System.Globalization.CultureInfo.InvariantCulture);
            var path = Path.Combine(dir, $"{_recordingPrefix}_{timestamp}.mcap");
            var identityMode = EffectiveSchemaIdentityMode;
            if (identityMode != SchemaIdentityMode.Off)
            {
                var evidenceRoot = string.IsNullOrWhiteSpace(_schemaEvidenceRoot)
                    ? Path.Combine(ProjectRoot, "Assets", "Generated")
                    : ResolveProjectPath(_schemaEvidenceRoot);
                var pendingSidecar = SchemaEvidenceSidecarWriter.StageSidecar(
                    path,
                    evidenceRoot,
                    identityMode,
                    requireComplete: identityMode == SchemaIdentityMode.Strict);
                _recordingState.PendingSidecar = pendingSidecar;

                foreach (var warning in pendingSidecar.Warnings)
                {
                    Debug.LogWarning("[Foxglove] Schema evidence: " + warning);
                }

                if (!pendingSidecar.Success)
                {
                    CleanupPendingRecordingSidecar();
                    Debug.LogError("[Foxglove] Recording startup aborted because complete schema evidence is required in Strict mode.");
                    return false;
                }
            }

            var comp = _recordingCompression switch
            {
                McapCompressionMode.Lz4 => Lz4CompressionName,
                McapCompressionMode.Zstd => ZstdCompressionName,
                _ => NoCompressionName
            };
            var outputCoordinateMode = CoordinateTransportPolicy.ToMcapCoordinateMode(ActiveOutputCoordinateMode);
            var inputCoordinateMode = CoordinateTransportPolicy.ToMcapCoordinateMode(ActiveInputCoordinateMode);
            try
            {
                var chunkSizeBytes = checked(Mathf.Clamp(_recordingChunkSizeKB, 1, MaxRecordingChunkSizeKB) * RecordingBytesPerKilobyte);
                _runtime.EnableRecording(
                    path,
                    chunkSizeBytes,
                    comp,
                    outputCoordinateMode,
                    inputCoordinateMode);
            }
            catch
            {
                CleanupPendingRecordingSidecar();
                throw;
            }

            return true;
        }

        private bool PublishPendingRecordingSidecar()
        {
            if (!_recordingState.HasPendingSidecar)
                return true;

            var sidecar = _recordingState.TakePendingSidecar();
            if (SchemaEvidenceSidecarWriter.PublishStagedSidecar(sidecar, out var publishWarning))
                return true;

            SchemaEvidenceSidecarWriter.CleanupStagedSidecar(sidecar);
            _runtime.DisableRecording();
            Debug.LogError("[Foxglove] Recording startup aborted because schema evidence sidecar publish failed: " + publishWarning);
            return false;
        }

        private void CleanupPendingRecordingSidecar()
        {
            if (!_recordingState.HasPendingSidecar)
            {
                return;
            }

            SchemaEvidenceSidecarWriter.CleanupStagedSidecar(_recordingState.PendingSidecar);
            _recordingState.Clear();
        }

        /// <summary>
        /// Configures MCAP replay and disables live publishers when replay owns published data.
        /// </summary>
        private bool SetupReplay()
        {
            if (!_enableReplay || string.IsNullOrEmpty(_replayFilePath))
            {
                if (_runtime.ReplayEnabled)
                    _runtime.DisableReplay();
                RestoreLivePublishers();
                return true;
            }

            _runtime.SetReplayLiveSuppression(_disableLivePublishers);

            if (_disableLivePublishers && !_replayState.LivePublishersDisabled)
            {
                DisableLivePublishers();
            }

            var outputCoordinateMode = CoordinateTransportPolicy.ToMcapCoordinateMode(ActiveOutputCoordinateMode);
            var inputCoordinateMode = CoordinateTransportPolicy.ToMcapCoordinateMode(ActiveInputCoordinateMode);
            var identityMode = EffectiveSchemaIdentityMode;
            _runtime.EnableReplay(
                ResolveProjectPath(_replayFilePath),
                identityMode,
                outputCoordinateMode,
                inputCoordinateMode);
            if (!_runtime.ReplayEnabled)
            {
                _runtime.SetReplayLiveSuppression(false);
                if (_runtime.ReplayStartBlockedBySchemaMismatch)
                {
                    Debug.LogError("[Foxglove] Replay startup aborted because FoxRun schema mismatch blocked replay. Startup cleanup will restore live publishers.");
                    return false;
                }

                Debug.LogWarning(CreateReplayFallbackWarning(ResolveProjectPath(_replayFilePath)));
                RestoreLivePublishers();
                return true;
            }

            if (identityMode == SchemaIdentityMode.Warn
                && _runtime.ReplayStartHadSchemaMismatch
                && !_disableLivePublishers)
            {
                Debug.LogWarning("[Foxglove] FoxRun schema mismatch detected in Warn mode while live publishers are enabled; Foxglove may show mixed replay/live data.");
            }

            if (_replayAutoPlay && !_enableRemoteMcapFileServer)
            {
                _runtime.ReplayPlay();
            }
            else
            {
                if (_replayAutoPlay && _enableRemoteMcapFileServer)
                {
                    Debug.Log("[Foxglove] Replay Auto Play ignored because Foxglove Timeline Replay is enabled.");
                }

                _runtime.ReplayPause();
            }

            return true;
        }

        private string CreateReplayFallbackWarning(string resolvedReplayPath)
        {
            var failure = _runtime?.ReplayStartFailureMessage;
            if (string.IsNullOrWhiteSpace(failure))
            {
                failure = "No replay failure details were reported.";
            }

            return StatusTextBuilder.CreateReplayFallbackWarning(resolvedReplayPath, failure);
        }

        /// <summary>
        /// Syncs Inspector-configured browser origin allowlist to the runtime before starting.
        /// </summary>
        private void SetupAllowedOrigins()
        {
            _runtime.ClearAllowedOrigins();
            if (_allowHostedFoxgloveWeb)
            {
                _runtime.AddAllowedOrigin(FoxgloveAppUrl.HostedWebBaseUrl);
            }

            if (_allowedBrowserOrigins != null)
            {
                foreach (var origin in _allowedBrowserOrigins)
                {
                    _runtime.AddAllowedOrigin(origin);
                }
            }
        }

        /// <summary>
        /// Disables live publishers so replay-driven data and live publisher data do not collide.
        /// </summary>
        private void DisableLivePublishers()
        {
            if (_replayState.LivePublishersDisabled)
            {
                return;
            }

            var pubs = FindObjectsByType<FoxglovePublisherBase>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var managers = FindObjectsByType<FoxgloveManager>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var hasSingleLoadedManager = managers.Length <= 1;
            _disabledPublishers.Clear();
            foreach (var pub in pubs)
            {
                if (ShouldDisableLivePublisherForReplay(pub, hasSingleLoadedManager)
                    && pub.TryDisableForReplay())
                {
                    _disabledPublishers.Add(pub);
                }
            }

            _replayState.LivePublishersDisabled = true;
            Debug.Log($"[Foxglove] Disabled {_disabledPublishers.Count} live publisher(s)");
        }

        private bool ShouldDisableLivePublisherForReplay(FoxglovePublisherBase publisher, bool hasSingleLoadedManager)
        {
            if (publisher == null)
            {
                return false;
            }

            var configuredManager = publisher.ConfiguredManager;
            if (configuredManager != null)
            {
                return configuredManager == this;
            }

            if (hasSingleLoadedManager)
            {
                return true;
            }

            return publisher.gameObject.scene.IsValid()
                   && gameObject.scene.IsValid()
                   && publisher.gameObject.scene.handle == gameObject.scene.handle;
        }

        /// <summary>
        /// Restores publishers that were disabled while replay owned the data stream.
        /// </summary>
        private void RestoreLivePublishers()
        {
            _runtime?.SetReplayLiveSuppression(false);
            if (!_replayState.LivePublishersDisabled)
            {
                return;
            }

            foreach (var publisher in _disabledPublishers)
                (publisher as FoxglovePublisherBase)?.RestoreAfterReplay();

            _disabledPublishers.Clear();
            _replayState.LivePublishersDisabled = false;
            Debug.Log("[Foxglove] Restored live publishers");
        }

        /// <summary>
        /// Applies the Inspector profiler toggle before runtime work starts.
        /// </summary>
        private void ConfigureProfiler()
        {
            if (_profilingEnabled)
            {
                FoxgloveProfiler.SetGlobal(this, UnityProfilerAdapter.Instance);
                return;
            }

            FoxgloveProfiler.ResetGlobal(this);
        }

        /// <summary>
        /// Absolute path to the Unity project root that contains the Assets directory.
        /// </summary>
        private static string ProjectRoot => System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, ".."));

        /// <summary>
        /// Resolves a project-relative path against <see cref="ProjectRoot"/>.
        /// </summary>
        /// <param name="path">Absolute path, project-relative path, or an empty path.</param>
        /// <returns>The original absolute/empty path, or an absolute project-root path.</returns>
        private static string ResolveProjectPath(string path)
        {
            if (string.IsNullOrEmpty(path) || System.IO.Path.IsPathRooted(path))
            {
                return path;
            }

            return System.IO.Path.GetFullPath(System.IO.Path.Combine(ProjectRoot, path));
        }

        /// <summary>
        /// Captures the first observed runtime output-mode state.
        /// </summary>
        private void InitializeOutputModeWatchers()
        {
            _connectionState.LastFoxgloveOutputEnabled = _foxgloveOutputEnabled;
            _connectionState.OutputModeWatchInitialized = true;
        }

        /// <summary>
        /// Applies live WebSocket output changes without recreating the runtime.
        /// </summary>
        private void ApplyLiveOutputModeWatchers()
        {
            if (!_connectionState.OutputModeWatchInitialized)
            {
                InitializeOutputModeWatchers();
                return;
            }

            if (_connectionState.LastFoxgloveOutputEnabled != _foxgloveOutputEnabled)
            {
                if (_foxgloveOutputEnabled)
                {
                    StartServer();
                }
                else
                {
                    StopServer(restoreLivePublishers: true);
                }
            }

            _connectionState.LastFoxgloveOutputEnabled = _foxgloveOutputEnabled;
        }
    }
}
