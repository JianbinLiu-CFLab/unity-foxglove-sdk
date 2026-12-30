// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor
// Purpose: Provides explicit Editor actions for starting and opening the authenticated sidecar control panel.

using Unity.RerunSDK.Unity;
using UnityEditor;
using UnityEngine;

namespace Unity.RerunSDK.Editor
{
    /// <summary>
    /// Custom Inspector for <see cref="RerunInteractiveControlBridge"/> exposing Play Mode control actions
    /// without persisting or logging the per-session capability token.
    /// </summary>
    [CustomEditor(typeof(RerunInteractiveControlBridge))]
    public sealed class RerunInteractiveControlBridgeEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var bridge = (RerunInteractiveControlBridge)target;
            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("Sidecar Control Actions", EditorStyles.boldLabel);

            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox(
                    "Enter Play Mode to start the authenticated loopback sidecar control server or open the authorized control panel.",
                    MessageType.Info);
                return;
            }

            var isRunning = !string.IsNullOrEmpty(bridge.AuthorizedControlUrl);
            EditorGUILayout.BeginHorizontal();
            if (!isRunning)
            {
                if (GUILayout.Button("Start Control Server"))
                    bridge.StartServer();
            }
            else
            {
                if (GUILayout.Button("Stop Control Server"))
                    bridge.StopServer();

                if (GUILayout.Button("Open Authorized Control Panel"))
                    bridge.OpenAuthorizedControlPanel();

                if (GUILayout.Button("Copy Authorized URL"))
                    EditorGUIUtility.systemCopyBuffer = bridge.AuthorizedControlUrl;
            }
            EditorGUILayout.EndHorizontal();

            if (isRunning)
            {
                EditorGUILayout.HelpBox(
                    $"Listening on {bridge.ControlUrl}. Use the buttons above to open or copy the tokenized URL; the session token is kept out of Console and RRD logs.",
                    MessageType.None);
            }
        }
    }
}
