// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor
// Purpose: Groups the RerunManager settings into the same kind of sections as FoxgloveManager.

using System;
using System.Collections.Generic;
using System.IO;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Unity;
using UnityEditor;
using UnityEngine;

namespace Unity.RerunSDK.Editor
{
    public partial class RerunManagerEditor
    {
        private const string FoldoutKey = "Unity2Rerun.RerunManagerEditor.Foldout.";
        private const string OutputSection = "Output & Security";
        private const string LimitsSection = "Connection Limits";
        private const string PublishSection = "Publish Data";
        private const string RecordingSection = "RRD Record & Replay";
        private const string ReplaySection = "Replay";
        private const string ControlSection = "Control";
        private const string DiagnosticsSection = "Diagnostics";

        /// <summary>
        /// Every setting of the Manager and the section it is drawn in. Connection Limits is part of Output &amp; Security,
        /// and Replay is part of RRD Record &amp; Replay.
        /// </summary>
        internal static readonly IReadOnlyList<(string Title, string[] Fields)> Sections = new[]
        {
            (OutputSection, new[]
            {
                "_applicationId", "_outputMode", "_recordOnStart", "_liveEndpoint", "_reconnect", "_autoLaunchViewer",
                "_viewerExecutablePath", "_allowAttachToExistingViewer", "_allowInsecureRemoteEndpoint",
                "_liveExpectedServerCertSha256"
            }),
            (LimitsSection, new[]
            {
                "_connectTimeoutMs", "_reconnectDelayMs", "_liveWriteTimeoutMs", "_maxLiveQueueMessages",
                "_maxLiveQueueBytes", "_maxLiveSingleMessageBytes"
            }),
            (PublishSection, new[] { "_defaultPublishRateHz", "_runInBackground", "_writeViewCoordinates" }),
            (RecordingSection, new[] { "_recordingPrefix", "_recordingDirectory", "_recordingCompression" }),
            (ReplaySection, new[]
            {
                "_enableReplay", "_replayFilePath", "_replayAutoPlay", "_replaySpeed", "_replayLoop", "_replayTargets"
            })
        };

        /// <summary>
        /// Settings of an output that the Output Mode does not use are hidden.
        /// </summary>
        internal static bool IsShown(string field, RerunOutputMode mode)
        {
            if (field.StartsWith("_recording", StringComparison.Ordinal))
                return mode != RerunOutputMode.LiveOnly;
            var alwaysShown = field == "_applicationId" || field == "_outputMode" || field == "_recordOnStart"
                || Array.IndexOf(FieldsOf(PublishSection), field) >= 0
                || Array.IndexOf(FieldsOf(ReplaySection), field) >= 0;
            return alwaysShown || mode != RerunOutputMode.FileOnly;
        }

        private static string[] FieldsOf(string section)
        {
            foreach (var (title, fields) in Sections)
            {
                if (title == section)
                    return fields;
            }
            throw new ArgumentException(section, nameof(section));
        }

        private void DrawSections(RerunManager manager)
        {
            var mode = RerunInspectorDiagnostics.EnumValue<RerunOutputMode>(serializedObject, "_outputMode");
            if (Foldout(OutputSection, EditorStyles.foldoutHeader, openAtFirst: true))
            {
                DrawFields(OutputSection, mode);
                if (mode != RerunOutputMode.FileOnly)
                {
                    EditorGUILayout.HelpBox(
                        "Set an access token with RerunManager.SetLiveAuthToken or UNITY2RERUN_LIVE_AUTH_TOKEN. It is never saved in the scene.",
                        MessageType.None);
                    if (Foldout(LimitsSection, EditorStyles.foldout))
                    {
                        using (new EditorGUI.IndentLevelScope())
                            DrawFields(LimitsSection, mode);
                    }
                }
            }
            if (Foldout(PublishSection, EditorStyles.foldoutHeader))
                DrawFields(PublishSection, mode);
            if (Foldout(RecordingSection, EditorStyles.foldoutHeader))
            {
                if (mode == RerunOutputMode.LiveOnly)
                    EditorGUILayout.HelpBox("Output Mode is Live Only. No file is written.", MessageType.Info);
                DrawFields(RecordingSection, mode);
                EditorGUILayout.Space();
                EditorGUILayout.LabelField(ReplaySection, EditorStyles.boldLabel);
                DrawFields(ReplaySection, mode);
                DrawReplayFileButtons(manager);
            }
            if (Foldout(ControlSection, EditorStyles.foldoutHeader))
            {
                if (Application.isPlaying)
                    DrawControlBridge(manager);
                else
                    EditorGUILayout.HelpBox("The control page is available in Play Mode.", MessageType.Info);
            }
            if (Foldout(DiagnosticsSection, EditorStyles.foldoutHeader))
                DrawDiagnostics(manager);
        }

        private static bool Foldout(string title, GUIStyle style, bool openAtFirst = false)
        {
            EditorGUILayout.Space();
            var open = SessionState.GetBool(FoldoutKey + title, openAtFirst);
            var next = EditorGUILayout.Foldout(open, title, true, style);
            if (next != open)
                SessionState.SetBool(FoldoutKey + title, next);
            return next;
        }

        private void DrawFields(string section, RerunOutputMode mode)
        {
            foreach (var field in FieldsOf(section))
            {
                if (!IsShown(field, mode))
                    continue;
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(field));
                    if (field == "_recordingDirectory" || field == "_viewerExecutablePath" || field == "_replayFilePath")
                        DrawPicker(field);
                }
            }
        }

        private void DrawPicker(string field)
        {
            if (!GUILayout.Button("...", GUILayout.Width(30)))
                return;
            var picked = field == "_recordingDirectory"
                ? EditorUtility.OpenFolderPanel("Select Recording Directory", ProjectRoot, "")
                : field == "_replayFilePath"
                ? EditorUtility.OpenFilePanel("Select Recording", _status.Folder, "rrd")
                : EditorUtility.OpenFilePanel(
                    "Select Rerun Executable", "", Application.platform == RuntimePlatform.WindowsEditor ? "exe" : "");
            if (!string.IsNullOrEmpty(picked))
                serializedObject.FindProperty(field).stringValue =
                    field == "_viewerExecutablePath" ? picked : RelativeToProject(picked);
            serializedObject.ApplyModifiedProperties();
            GUIUtility.ExitGUI();
        }

        private static void DrawDiagnostics(RerunManager manager)
        {
            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("Diagnostics are available in Play Mode.", MessageType.Info);
                return;
            }

            var file = manager.GetRecordingDiagnostics();
            EditorGUILayout.LabelField("RRD File", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Queued Messages", file.QueueDepth.ToString());
            EditorGUILayout.LabelField("Queued Bytes", FormatByteCount(file.QueueBytes));
            EditorGUILayout.LabelField("Written", file.Written.ToString());
            EditorGUILayout.LabelField("Dropped", file.Dropped.ToString());
            EditorGUILayout.LabelField("Last Error", string.IsNullOrEmpty(file.LastError) ? "-" : file.LastError);

            var live = manager.GetTransportStatsSnapshot();
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Live Connection", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Live State", live.LiveState.ToString());
            EditorGUILayout.LabelField("Queued Messages", live.QueueDepth.ToString());
            EditorGUILayout.LabelField("Queued Bytes", FormatByteCount(live.QueuedBytes));
            EditorGUILayout.LabelField("Sent", live.SentDataCount.ToString());
            EditorGUILayout.LabelField("Dropped", live.DroppedCount.ToString());
            EditorGUILayout.LabelField("Reconnects", live.ReconnectCount.ToString());
            EditorGUILayout.LabelField("Write Timeouts", live.WriteTimeoutCount.ToString());
            EditorGUILayout.LabelField("Last Error", string.IsNullOrEmpty(live.LastError) ? "-" : live.LastError);
        }

        private static string ProjectRoot => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

        internal static string RelativeToProject(string directory)
        {
            var root = ProjectRoot.Replace('\\', '/').TrimEnd('/') + "/";
            var selected = Path.GetFullPath(directory).Replace('\\', '/').TrimEnd('/') + "/";
            if (selected.Equals(root, StringComparison.OrdinalIgnoreCase))
                return ".";
            return selected.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                ? selected.Substring(root.Length).TrimEnd('/')
                : selected.Length > 3 ? selected.TrimEnd('/') : selected;
        }

        internal static string FormatByteCount(long bytes)
        {
            if (bytes < 1024L)
                return FormattableString.Invariant($"{bytes} B");
            if (bytes < 1024L * 1024L)
                return FormattableString.Invariant($"{bytes / 1024.0:0.#} KiB ({bytes} B)");
            return FormattableString.Invariant($"{bytes / (1024.0 * 1024.0):0.##} MiB ({bytes} B)");
        }
    }
}
