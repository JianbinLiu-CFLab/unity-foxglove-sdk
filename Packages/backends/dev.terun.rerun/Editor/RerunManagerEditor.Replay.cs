// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor
// Purpose: Draws the replay settings and the playback controls of RerunManager.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Unity;
using UnityEditor;
using UnityEngine;

namespace Unity.RerunSDK.Editor
{
    public partial class RerunManagerEditor
    {
        private Task<RerunReplayCheck> _checking;
        private IReadOnlyList<RerunInspectorDiagnostic> _checkMessages = Array.Empty<RerunInspectorDiagnostic>();
        private bool _checkingShown;
        private bool _replayShown;

        /// <summary>Called once per Layout event, so that the following events draw the same controls.</summary>
        private void ReadReplay(RerunManager manager)
        {
            _replayShown = manager.IsReplaying;
            _checkingShown = _checking != null && !_checking.IsCompleted;
            if (_checking == null || _checkingShown) return;
            _checkMessages = _checking.Result.MessagesFor(manager);
            _checking = null;
        }

        /// <summary>Starts and stops recordings and replays in Play Mode.</summary>
        private void DrawRunButtons(RerunManager manager)
        {
            if (_replayShown)
            {
                DrawPlayback(manager);
                return;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(manager.IsRecording ? "Stop Recording" : "Start Recording"))
                {
                    if (manager.IsRecording)
                        manager.StopRecording();
                    else
                        manager.StartRecording();
                }
                using (new EditorGUI.DisabledScope(manager.IsRecording || string.IsNullOrWhiteSpace(manager.ReplayFilePath)))
                {
                    if (GUILayout.Button("Start Replay"))
                        manager.StartReplay();
                }
            }
        }

        private static void DrawPlayback(RerunManager manager)
        {
            using (new EditorGUI.DisabledScope(manager.ReplayState == RerunReplayState.Opening))
            {
                EditorGUI.BeginChangeCheck();
                var time = EditorGUILayout.Slider(
                    FormattableString.Invariant($"Time (of {manager.ReplayDuration:0.0} s)"),
                    (float)manager.ReplayTime, 0f, (float)manager.ReplayDuration);
                if (EditorGUI.EndChangeCheck())
                    manager.SeekReplay(time);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(manager.ReplayState == RerunReplayState.Opening))
                {
                    var isPlaying = manager.ReplayState == RerunReplayState.Playing;
                    if (GUILayout.Button(isPlaying ? "Pause" : "Play"))
                    {
                        if (isPlaying)
                            manager.PauseReplay();
                        else
                            manager.PlayReplay();
                    }
                }
                if (GUILayout.Button("Stop Replay"))
                    manager.StopReplay();
            }
        }

        private void DrawReplayFileButtons(RerunManager manager)
        {
            var file = serializedObject.FindProperty("_replayFilePath");
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("Use Latest", "Select the newest file of the recording folder.")))
                {
                    var latest = RerunReplayCheck.LatestIn(_status.Folder);
                    if (latest != null)
                        file.stringValue = RelativeToProject(latest);
                    else
                        Debug.LogWarning($"[Rerun] There is no recording in '{_status.Folder}'.");
                }
                using (new EditorGUI.DisabledScope(_checkingShown || string.IsNullOrWhiteSpace(file.stringValue)))
                {
                    if (GUILayout.Button(new GUIContent(_checkingShown ? "Checking..." : "Check File",
                            "Open the recording and look for its objects in the scene.")))
                        _checking = RerunReplayCheck.StartAsync(
                            RerunRecordingPath.File(file.stringValue, ProjectRoot, Application.persistentDataPath));
                }
            }
            RerunInspectorGui.DrawMessages(_checkMessages);
        }
    }
}
