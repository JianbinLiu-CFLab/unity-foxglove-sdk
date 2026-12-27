// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor
// Purpose: Summarizes the outputs of a RerunManager for its Inspector.

using System;
using System.IO;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Transport;
using Unity.RerunSDK.Transport.Grpc;
using Unity.RerunSDK.Unity;
using UnityEditor;
using UnityEngine;

namespace Unity.RerunSDK.Editor
{
    /// <summary>
    /// What the Inspector shows first: the state of both outputs, the current problem and which buttons can be used.
    /// </summary>
    internal readonly struct RerunManagerStatus
    {
        private RerunManagerStatus(
            string recording, string live, RerunReplayState replay, string file, string problem, string viewerHint,
            string folder)
        {
            Recording = recording;
            Live = live;
            Replay = replay;
            File = file;
            Problem = problem;
            ViewerHint = viewerHint;
            Folder = folder;
            CanOpenFolder = folder.Length > 0 && Directory.Exists(folder);
        }

        /// <summary>State of the .rrd file: Off, Recording, Stopped or Failed.</summary>
        internal string Recording { get; }

        /// <summary>Off, or the state of the live connection.</summary>
        internal string Live { get; }

        internal RerunReplayState Replay { get; }

        /// <summary>The current or last recording, or an empty string.</summary>
        internal string File { get; }

        /// <summary>Path.GetFileName fails for names that Windows does not allow, and these must be shown too.</summary>
        internal string FileName => File.Substring(File.LastIndexOfAny(new[] { '/', '\\' }) + 1);

        /// <summary>An empty string when there is no problem.</summary>
        internal string Problem { get; }

        internal bool CanOpenViewer => ViewerHint.Length == 0;

        /// <summary>Why the Viewer cannot be opened from here, or an empty string.</summary>
        internal string ViewerHint { get; }

        internal bool CanOpenFolder { get; }

        internal string Folder { get; }

        internal static RerunManagerStatus From(RerunManager manager, SerializedObject settings)
        {
            var mode = RerunInspectorDiagnostics.EnumValue<RerunOutputMode>(settings, "_outputMode");
            var live = manager.GetTransportStatsSnapshot();
            var file = manager.ResolvedOutputPath;
            var viewerHint = ViewerHintFor(settings, mode, out var missingPackage);
            return new RerunManagerStatus(
                RecordingState(manager, file),
                live.LiveState == RerunLiveState.Disabled
                    ? "Off"
                    : ObjectNames.NicifyVariableName(live.LiveState.ToString()),
                manager.ReplayState,
                file,
                manager.ReplayError.Length > 0 ? manager.ReplayError
                    : manager.LastError.Length > 0 ? manager.LastError : missingPackage,
                viewerHint,
                FolderFor(settings, mode, file));
        }

        private static string RecordingState(RerunManager manager, string file)
        {
            var diagnostics = manager.GetRecordingDiagnostics();
            // Without a session these diagnostics are empty; a problem then means that starting failed.
            var startFailed = diagnostics.LastError == null && manager.LastError.Length > 0;
            if (startFailed || file.Length > 0 && diagnostics.IsFaulted)
                return "Failed";
            if (file.Length == 0)
                return "Off";
            return manager.IsRecording ? "Recording" : "Stopped";
        }

        private static string ViewerHintFor(SerializedObject settings, RerunOutputMode mode, out string missingPackage)
        {
            missingPackage = string.Empty;
            if (mode == RerunOutputMode.FileOnly)
                return "Output Mode is File Only. Choose an output mode with live output to see data in the Viewer.";

            RerunGrpcEndpoint endpoint;
            try
            {
                endpoint = RerunGrpcEndpoint.Parse(RerunInspectorDiagnostics.StringValue(settings, "_liveEndpoint"));
            }
            catch (Exception error) when (error is ArgumentException || error is FormatException
                || error is OverflowException)
            {
                return "Live Endpoint is not valid.";
            }

            missingPackage = RerunGrpcHttpHandler.MissingReason(
                endpoint, RerunInspectorDiagnostics.StringValue(settings, "_liveExpectedServerCertSha256"))
                ?? string.Empty;
            return RerunViewerLauncher.CanLaunch(endpoint, out var reason) ? string.Empty : reason;
        }

        private static string FolderFor(SerializedObject settings, RerunOutputMode mode, string file)
        {
            if (file.Length == 0 && mode == RerunOutputMode.LiveOnly)
                return string.Empty;
            try
            {
                if (file.Length > 0)
                    return Path.GetDirectoryName(Path.GetFullPath(file));
                return RerunRecordingPath.Folder(
                    RerunInspectorDiagnostics.StringValue(settings, "_recordingDirectory"),
                    Path.Combine(Application.dataPath, ".."),
                    Application.persistentDataPath,
                    "time");
            }
            catch (Exception error) when (error is ArgumentException || error is NotSupportedException
                || error is PathTooLongException)
            {
                return string.Empty;
            }
        }
    }
}
