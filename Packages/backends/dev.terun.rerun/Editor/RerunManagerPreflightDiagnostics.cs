// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor
// Purpose: Evaluates edit-time preflight diagnostics for RerunManager.

using System;
using System.Collections.Generic;
using System.IO;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Transport.Grpc;
using Unity.RerunSDK.Unity;
using UnityEditor;
using UnityEngine;

namespace Unity.RerunSDK.Editor
{
    internal static class RerunManagerPreflightDiagnostics
    {
        private static readonly char[] InvalidPrefixCharacters = "/\\:*?\"<>|".ToCharArray();

        public static IReadOnlyList<RerunInspectorDiagnostic> Collect(
            SerializedObject serializedObject,
            RerunManager manager)
        {
            var diagnostics = new List<RerunInspectorDiagnostic>();

            var applicationId = RerunInspectorDiagnostics.StringValue(serializedObject, "_applicationId");
            if (string.IsNullOrWhiteSpace(applicationId))
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    "Application Id is blank. Rerun Viewer recordings are easier to identify when this has a stable value."));
            }

            var outputMode = RerunInspectorDiagnostics.EnumValue<RerunOutputMode>(serializedObject, "_outputMode");
            var hasFileOutput = outputMode == RerunOutputMode.FileOnly ||
                                outputMode == RerunOutputMode.FileAndLive;
            var hasLiveOutput = outputMode == RerunOutputMode.LiveOnly ||
                                outputMode == RerunOutputMode.FileAndLive;

            AddFileOutputDiagnostics(serializedObject, hasFileOutput, diagnostics);
            AddLiveOutputDiagnostics(serializedObject, hasLiveOutput, diagnostics);
            AddReplayDiagnostics(serializedObject, diagnostics);

            var autoLaunchViewer = RerunInspectorDiagnostics.BoolValue(serializedObject, "_autoLaunchViewer");
            var viewerExecutablePath = RerunInspectorDiagnostics.StringValue(serializedObject, "_viewerExecutablePath");
            if (hasLiveOutput && autoLaunchViewer &&
                !string.IsNullOrWhiteSpace(viewerExecutablePath) &&
                !File.Exists(viewerExecutablePath))
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    "Viewer Executable Path does not exist. Clear it to let the SDK search PATH.",
                    RerunInspectorRepairAction.ClearViewerExecutablePath,
                    "Clear Viewer Path"));
            }

            if (hasLiveOutput)
                AddLiveNumericDiagnostics(serializedObject, diagnostics);

            if ((hasLiveOutput || HasSceneControlBridge()) &&
                !RerunInspectorDiagnostics.BoolValue(serializedObject, "_runInBackground"))
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    "Run In Background is disabled. Live Viewer and sidecar workflows can stall when Unity loses focus.",
                    RerunInspectorRepairAction.EnableRunInBackground,
                    "Enable Run In Background"));
            }

            if (diagnostics.Count == 0 && manager != null)
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Info,
                    RerunInspectorDiagnostics.NoIssues));
            }

            return diagnostics;
        }

        private static void AddFileOutputDiagnostics(
            SerializedObject serializedObject,
            bool hasFileOutput,
            List<RerunInspectorDiagnostic> diagnostics)
        {
            if (!hasFileOutput)
                return;

            var directory = RerunInspectorDiagnostics.StringValue(serializedObject, "_recordingDirectory");
            if (PathLooksInsidePackage(directory))
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    "Recording Directory is inside the Unity2Rerun package. Recordings would be lost when the package is updated.",
                    RerunInspectorRepairAction.ResetRecordingPath,
                    "Use Recordings Folder"));
            }

            var prefix = RerunInspectorDiagnostics.StringValue(serializedObject, "_recordingPrefix");
            if (prefix.IndexOfAny(InvalidPrefixCharacters) >= 0)
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    "Recording Prefix contains a character that cannot be used in a file name.",
                    RerunInspectorRepairAction.ResetRecordingPath,
                    "Use Default Name"));
            }
        }

        private static void AddReplayDiagnostics(
            SerializedObject serializedObject, List<RerunInspectorDiagnostic> diagnostics)
        {
            if (!RerunInspectorDiagnostics.BoolValue(serializedObject, "_enableReplay"))
                return;

            var file = RerunRecordingPath.File(
                RerunInspectorDiagnostics.StringValue(serializedObject, "_replayFilePath"),
                Path.Combine(Application.dataPath, ".."), Application.persistentDataPath);
            if (!File.Exists(file))
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    file.Length == 0
                        ? "Enable Replay is on, but Replay File Path is empty."
                        : $"Enable Replay is on, but '{file}' does not exist."));
            if (RerunInspectorDiagnostics.BoolValue(serializedObject, "_recordOnStart"))
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Info,
                    "Enable Replay is on, so nothing is recorded or sent when the scene starts."));
        }

        private static void AddLiveOutputDiagnostics(
            SerializedObject serializedObject,
            bool hasLiveOutput,
            List<RerunInspectorDiagnostic> diagnostics)
        {
            if (!hasLiveOutput)
                return;

            var compression = RerunInspectorDiagnostics.EnumValue<RerunRecordingCompression>(
                serializedObject, "_recordingCompression");
            if (compression == RerunRecordingCompression.Lz4)
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Info,
                    "Recording Compression affects .rrd file output only. Live gRPC output remains uncompressed."));
            }

            var liveEndpoint = RerunInspectorDiagnostics.StringValue(serializedObject, "_liveEndpoint");
            if (string.IsNullOrWhiteSpace(liveEndpoint))
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    "Live output is enabled but Live Endpoint is blank."));
                return;
            }

            if (!TryParseLiveEndpoint(liveEndpoint, out var parsedEndpoint, out var endpointError))
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    $"Live Endpoint is invalid: {endpointError}"));
                return;
            }

            var allowInsecureRemote = RerunInspectorDiagnostics.BoolValue(
                serializedObject, "_allowInsecureRemoteEndpoint");
            if (!parsedEndpoint.IsSecure && !parsedEndpoint.IsLoopback && !allowInsecureRemote)
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    $"Live Endpoint uses plaintext rerun+http:// for non-loopback host '{parsedEndpoint.Host}', which is rejected by default. Use rerun+https:// or enable Allow Insecure Remote Endpoint."));
            }

            var certPin = RerunInspectorDiagnostics.StringValue(
                serializedObject, "_liveExpectedServerCertSha256");
            if (!string.IsNullOrWhiteSpace(certPin))
            {
                if (!parsedEndpoint.IsSecure)
                {
                    diagnostics.Add(new RerunInspectorDiagnostic(
                        RerunInspectorDiagnosticSeverity.Warning,
                        "Live Expected Server Cert Sha256 is set, but Live Endpoint is not rerun+https://; certificate pinning applies only to TLS endpoints."));
                }
                else if (!IsValidSha256HexPin(certPin))
                {
                    diagnostics.Add(new RerunInspectorDiagnostic(
                        RerunInspectorDiagnosticSeverity.Warning,
                        "Live Expected Server Cert Sha256 must be a 64-character hexadecimal SHA-256 fingerprint."));
                }
            }
        }

        private static void AddLiveNumericDiagnostics(
            SerializedObject serializedObject,
            List<RerunInspectorDiagnostic> diagnostics)
        {
            var connectTimeoutMs = RerunInspectorDiagnostics.IntValue(serializedObject, "_connectTimeoutMs");
            var reconnectDelayMs = RerunInspectorDiagnostics.IntValue(serializedObject, "_reconnectDelayMs");
            var maxLiveQueueMessages = RerunInspectorDiagnostics.IntValue(serializedObject, "_maxLiveQueueMessages");
            var maxLiveQueueBytes = RerunInspectorDiagnostics.LongValue(serializedObject, "_maxLiveQueueBytes");
            var maxLiveSingleMessageBytes = RerunInspectorDiagnostics.LongValue(
                serializedObject, "_maxLiveSingleMessageBytes");
            var liveWriteTimeoutMs = RerunInspectorDiagnostics.IntValue(serializedObject, "_liveWriteTimeoutMs");

            if (connectTimeoutMs <= 0 ||
                reconnectDelayMs < 0 ||
                maxLiveQueueMessages <= 0 ||
                maxLiveQueueBytes <= 0 ||
                maxLiveSingleMessageBytes <= 0 ||
                maxLiveSingleMessageBytes > maxLiveQueueBytes ||
                liveWriteTimeoutMs <= 0)
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    "Live timeouts, message limits, and byte budgets must be positive (Reconnect Delay may be zero, and Max Live Single Message Bytes must not exceed Max Live Queue Bytes).",
                    RerunInspectorRepairAction.ResetLiveDefaults,
                    "Reset Live Defaults"));
            }
        }

        private static bool TryParseLiveEndpoint(
            string endpoint,
            out RerunGrpcEndpoint parsed,
            out string error)
        {
            try
            {
                parsed = RerunGrpcEndpoint.Parse(endpoint);
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                parsed = default;
                error = ex.Message;
                return false;
            }
        }

        private static bool IsValidSha256HexPin(string pin)
        {
            var normalized = RerunGrpcViewerProbe.NormalizeHexPin(pin);
            if (normalized.Length != 64)
                return false;

            for (var i = 0; i < normalized.Length; i++)
            {
                var c = normalized[i];
                var isHex = (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F');
                if (!isHex)
                    return false;
            }

            return true;
        }

        private static bool HasSceneControlBridge()
        {
#if UNITY_2023_1_OR_NEWER
            return UnityEngine.Object.FindFirstObjectByType<RerunInteractiveControlBridge>() != null;
#else
            return UnityEngine.Object.FindObjectOfType<RerunInteractiveControlBridge>() != null;
#endif
        }

        private static bool PathLooksInsidePackage(string directory)
        {
            try
            {
                var fullPath = RerunRecordingPath.Folder(
                    directory, Path.Combine(Application.dataPath, ".."), Application.persistentDataPath, "time")
                    .Replace('\\', '/')
                    .TrimEnd('/') + "/";
                return fullPath.IndexOf(
                    "/Packages/dev.unity2foxglove.rerun/", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch (Exception error) when (error is ArgumentException || error is NotSupportedException
                || error is PathTooLongException)
            {
                return false;
            }
        }
    }
}
