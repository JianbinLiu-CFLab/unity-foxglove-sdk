// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Transport
// Purpose: Isolates live backend initialization failures so FileAndLive preserves file-first RRD recording.

#nullable disable

using System;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;

namespace Unity.RerunSDK.Transport
{
    /// <summary>
    /// Outcome of initializing the optional live transport backend under FileOnly, FileAndLive, or LiveOnly contracts.
    /// </summary>
    internal readonly struct RerunLiveBackendInitResult
    {
        public IRerunBackend LiveBackend { get; }
        public RerunLiveState LiveState { get; }
        public RerunPayloadTargets PayloadTargets { get; }
        public string FailureReason { get; }

        public RerunLiveBackendInitResult(
            IRerunBackend liveBackend,
            RerunLiveState liveState,
            RerunPayloadTargets payloadTargets,
            string failureReason)
        {
            LiveBackend = liveBackend;
            LiveState = liveState;
            PayloadTargets = payloadTargets;
            FailureReason = failureReason ?? "";
        }
    }

    /// <summary>
    /// Enforces the FileAndLive file-first failure boundary and LiveOnly fail-closed contract during backend setup.
    /// </summary>
    internal static class RerunLiveBackendInit
    {
        public const string LiveAuthTokenEnvVar = "UNITY2RERUN_LIVE_AUTH_TOKEN";

        /// <summary>
        /// Resolves a runtime-only live bearer token without serializing credentials into scene assets.
        /// </summary>
        public static string ResolveRuntimeAuthToken(string explicitRuntimeToken, Func<string, string> envReader = null)
        {
            if (!string.IsNullOrWhiteSpace(explicitRuntimeToken))
                return explicitRuntimeToken.Trim();

            var reader = envReader ?? Environment.GetEnvironmentVariable;
            var fromEnv = reader(LiveAuthTokenEnvVar);
            return string.IsNullOrWhiteSpace(fromEnv) ? null : fromEnv.Trim();
        }

        /// <summary>
        /// Initializes live transport inside an explicit fault boundary.
        /// In FileAndLive mode, any live setup error degrades cleanly to file-only RRD output;
        /// in LiveOnly mode, live setup failure propagates cleanly after resource cleanup.
        /// </summary>
        public static RerunLiveBackendInitResult Initialize(
            RerunOutputMode outputMode,
            Func<IRerunBackend> createLiveBackend,
            Action cleanupFailedLive,
            Action<string> logWarning)
        {
            if (outputMode == RerunOutputMode.FileOnly)
            {
                return new RerunLiveBackendInitResult(
                    liveBackend: null,
                    liveState: RerunLiveState.Disabled,
                    payloadTargets: RerunPayloadTargets.Rrd,
                    failureReason: "");
            }

            if (createLiveBackend == null)
                throw new ArgumentNullException(nameof(createLiveBackend));

            var cleanedUp = false;
            void RunCleanupOnce()
            {
                if (cleanedUp)
                    return;
                cleanedUp = true;
                try
                {
                    cleanupFailedLive?.Invoke();
                }
                catch (Exception cleanupEx)
                {
                    logWarning?.Invoke($"Live transport cleanup failed ({cleanupEx.Message}).");
                }
            }

            try
            {
                var liveBackend = createLiveBackend();
                if (liveBackend != null)
                {
                    var targets = outputMode == RerunOutputMode.LiveOnly
                        ? RerunPayloadTargets.Grpc
                        : RerunPayloadTargets.Both;
                    return new RerunLiveBackendInitResult(
                        liveBackend: liveBackend,
                        liveState: RerunLiveState.Connecting,
                        payloadTargets: targets,
                        failureReason: "");
                }

                RunCleanupOnce();
                const string unavailableMessage = "Verified HTTP/2 Viewer not available; live transport disabled for this session.";
                if (outputMode == RerunOutputMode.LiveOnly)
                {
                    logWarning?.Invoke(unavailableMessage);
                    throw new InvalidOperationException("Live-only mode requires a verified running Rerun Viewer");
                }

                logWarning?.Invoke(unavailableMessage + " .rrd path continues.");
                return new RerunLiveBackendInitResult(
                    liveBackend: null,
                    liveState: RerunLiveState.Failed,
                    payloadTargets: RerunPayloadTargets.Rrd,
                    failureReason: unavailableMessage);
            }
            catch (Exception ex)
            {
                RunCleanupOnce();
                if (outputMode == RerunOutputMode.LiveOnly)
                    throw;

                var reason = $"Live transport initialization failed ({ex.Message}); .rrd path continues.";
                logWarning?.Invoke(reason);
                return new RerunLiveBackendInitResult(
                    liveBackend: null,
                    liveState: RerunLiveState.Failed,
                    payloadTargets: RerunPayloadTargets.Rrd,
                    failureReason: reason);
            }
        }
    }
}
