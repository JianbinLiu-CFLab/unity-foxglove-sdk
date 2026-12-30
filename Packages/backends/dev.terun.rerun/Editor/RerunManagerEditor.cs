// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor
// Purpose: Shows the state of RerunManager and its buttons above the settings.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Transport;
using Unity.RerunSDK.Transport.Grpc;
using Unity.RerunSDK.Unity;
using UnityEditor;
using UnityEngine;

namespace Unity.RerunSDK.Editor
{
    /// <summary>
    /// Inspector for RerunManager. It follows the layout of the FoxgloveManager Inspector.
    /// </summary>
    [CustomEditor(typeof(RerunManager))]
    public partial class RerunManagerEditor : UnityEditor.Editor
    {
        // Shared by all Inspectors, so that selecting another object does not lose a running start.
        private static Task<string> _openingViewer;
        private static RerunManager _openedFor;
        private static (RerunGrpcEndpoint, string Path, bool Attach, string Certificate) _openedWith;
        private static readonly CancellationTokenSource BeforeReload = new CancellationTokenSource();

        static RerunManagerEditor()
        {
            AssemblyReloadEvents.beforeAssemblyReload += BeforeReload.Cancel;
        }

        // Read once per Layout event: the outputs change these values on other threads.
        private RerunManagerStatus _status;
        private string _note = string.Empty;
        private bool _openingShown;

        internal static bool IsOpeningViewer => _openingViewer != null && !_openingViewer.IsCompleted;

        /// <summary>
        /// Requests repainting while status values are changing.
        /// </summary>
        public override bool RequiresConstantRepaint()
            => Application.isPlaying || IsOpeningViewer || _openingShown || _checking != null;

        /// <summary>
        /// Draws the custom Unity Inspector for the selected component.
        /// </summary>
        public override void OnInspectorGUI()
        {
            var manager = (RerunManager)target;

            serializedObject.Update();
            if (Event.current.type == EventType.Layout || _status.Recording == null)
                ReadStatus(manager);
            DrawStatus(manager);
            EditorGUILayout.Space();
            RerunInspectorGui.DrawManagerPreflight(serializedObject, manager);
            DrawSections(manager);
            serializedObject.ApplyModifiedProperties();
        }

        private void ReadStatus(RerunManager manager)
        {
            _status = RerunManagerStatus.From(manager, serializedObject);
            _openingShown = IsOpeningViewer;
            ReadReplay(manager);
            _note = _status.CanOpenViewer ? ViewerAnswer(manager) : _status.ViewerHint;
        }

        private void DrawStatus(RerunManager manager)
        {
            var status = _status;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("Status Summary", EditorStyles.boldLabel);
                EditorGUILayout.LabelField("RRD Recording", status.Recording);
                EditorGUILayout.LabelField("Live", status.Live);
                if (status.Replay != RerunReplayState.Off)
                    EditorGUILayout.LabelField("Replay", status.Replay.ToString());
                if (status.File.Length > 0)
                    EditorGUILayout.LabelField(
                        new GUIContent("File"), new GUIContent(status.FileName, status.File));
                if (status.Problem.Length > 0)
                    EditorGUILayout.HelpBox(status.Problem, MessageType.Error);

                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(!status.CanOpenViewer || _openingShown))
                    {
                        if (GUILayout.Button(_openingShown ? "Opening Rerun Viewer..." : "Open Rerun Viewer"))
                        {
                            serializedObject.ApplyModifiedProperties();
                            OpenViewer(manager);
                        }
                    }
                    using (new EditorGUI.DisabledScope(!status.CanOpenFolder))
                    {
                        if (GUILayout.Button(new GUIContent("Open Folder", status.Folder)))
                            OpenFolder(status);
                    }
                }
                if (Application.isPlaying)
                    DrawRunButtons(manager);
                if (_note.Length > 0)
                    EditorGUILayout.LabelField(_note, EditorStyles.wordWrappedMiniLabel);
            }
        }

        private static void OpenFolder(RerunManagerStatus status)
        {
            if (File.Exists(status.File))
                EditorUtility.RevealInFinder(status.File);
            else
                EditorUtility.OpenWithDefaultApp(status.Folder);
        }

        internal static void OpenViewer(RerunManager manager, RerunViewerLauncher launcher = null)
        {
            var request = manager.CreateViewerRequest(openedByUser: true);
            _openedFor = manager;
            _openedWith = SettingsOf(request);
            _openingViewer = OpenViewerAsync(request, BeforeReload.Token, launcher);
        }

        /// <summary>
        /// Returns what the Viewer answered. The answer belongs to the Manager and the settings that were used to open it.
        /// </summary>
        internal static string ViewerAnswer(RerunManager manager)
            => _openedFor == manager && _openingViewer.Status == TaskStatus.RanToCompletion
                && _openedWith.Equals(SettingsOf(manager.CreateViewerRequest(openedByUser: true)))
                    ? _openingViewer.Result
                    : string.Empty;

        private static (RerunGrpcEndpoint, string, bool, string) SettingsOf(RerunViewerRequest request)
            => (request.Endpoint, request.ExecutablePath, request.AllowAttach, request.ExpectedServerCertSha256);

        /// <summary>
        /// Starts or finds the Viewer in the background and returns the text for the Inspector.
        /// </summary>
        internal static Task<string> OpenViewerAsync(
            RerunViewerRequest request, CancellationToken token, RerunViewerLauncher launcher = null)
            => Task.Run(() =>
            {
                try
                {
                    var endpoint = (launcher ?? new RerunViewerLauncher()).EnsureReady(request, token);
                    return $"The Rerun Viewer answered on port {endpoint.Port}.";
                }
                catch (Exception error) when (!(error is OperationCanceledException))
                {
                    return error.Message;
                }
            }, token);
    }
}
