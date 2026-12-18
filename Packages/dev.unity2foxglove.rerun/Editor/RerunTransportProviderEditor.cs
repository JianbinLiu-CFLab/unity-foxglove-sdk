// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using Unity.FoxgloveSDK.Components;
using Unity.RerunSDK.Core;
using UnityEditor;
using UnityEngine;

namespace Unity.FoxgloveSDK.Rerun.Editor
{
    [CustomEditor(typeof(RerunTransportProvider))]
    public sealed class RerunTransportProviderEditor : UnityEditor.Editor
    {
        private double _refresh;

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var provider = (RerunTransportProvider)target;
            var manager = provider.GetComponent<FoxgloveManager>();
            var active = manager != null ? manager.ActiveFoxRunTransportSession : null;
            if (manager == null)
                EditorGUILayout.HelpBox("Add Foxglove Manager on this GameObject to route telemetry.", MessageType.Info);
            else if (active != null)
            {
                if (active.TryGetPublishTransport(provider.Id, out var session)
                    && session is IRerunProviderDiagnosticsSource source)
                    DrawActiveSession(source.OutputDiagnostics);
                else
                    EditorGUILayout.HelpBox("Rerun is unselected in this session.", MessageType.Info);
                EditorGUILayout.Space();
                EditorGUILayout.HelpBox("Changes take effect when you disable and re-enable the Manager.", MessageType.Info);
            }
            EditorGUILayout.LabelField(active == null ? "Output settings" : "Next session", EditorStyles.boldLabel);
            var mode = serializedObject.FindProperty("_outputMode");
            EditorGUILayout.PropertyField(mode);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_applicationId"), new GUIContent("Application ID"));
            EditorGUILayout.LabelField("Unity capture", "source_time (Unix ns)");
            if ((RerunOutputMode)mode.intValue != RerunOutputMode.LiveOnly)
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("_rrdPath"), new GUIContent("RRD path"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("_recordingCompression"));
            }
            if ((RerunOutputMode)mode.intValue != RerunOutputMode.FileOnly)
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("_grpcEndpoint"), new GUIContent("gRPC endpoint"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("_reconnect"));
                EditorGUILayout.HelpBox("Start the Viewer separately. Unity live streaming needs YetAnotherHttpHandler and its native dependencies.", MessageType.Info);
            }
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Queue and ingress limits", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_maximumQueueMessages"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_maximumQueueMegabytes"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_shutdownTimeoutMilliseconds"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_maximumIngressPointsPerFrame"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("_maximumIngressPointsPerSecond"));
            serializedObject.ApplyModifiedProperties();
        }

        private static void DrawActiveSession(RerunProviderDiagnosticsSnapshot status)
        {
            EditorGUILayout.LabelField($"Active session {status.SessionGeneration}", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Mode", status.Mode.ToString());
            EditorGUILayout.LabelField("Application ID", status.ApplicationId);
            EditorGUILayout.LabelField("Queue limit per sink",
                $"{status.MaximumQueueMessages} messages, {status.MaximumQueueBytes / (1024 * 1024)} MiB");
            EditorGUILayout.LabelField("Stop timeout", $"{status.ShutdownTimeoutMilliseconds} ms");
            EditorGUILayout.LabelField("Ingress point budget",
                $"{status.MaximumIngressPointsPerFrame} per frame, {status.MaximumIngressPointsPerSecond} per second");
            if (status.Mode != RerunOutputMode.LiveOnly)
            {
                var file = status.File;
                EditorGUILayout.LabelField("Recording", status.RecordingCompression.ToString());
                EditorGUILayout.SelectableLabel(status.RecordingPath, EditorStyles.wordWrappedLabel,
                    GUILayout.MinHeight(2 * EditorGUIUtility.singleLineHeight));
                EditorGUILayout.LabelField("RRD queue", $"{file.QueueDepth} pending, {file.QueueBytes} bytes");
                EditorGUILayout.LabelField("Queued / written", $"{file.Queued} / {file.Written}");
                EditorGUILayout.LabelField("Dropped / faults", $"{file.Dropped} / {file.Faulted}");
                if (!string.IsNullOrEmpty(file.LastError))
                    EditorGUILayout.HelpBox(file.LastError, MessageType.Warning);
            }
            if (status.Mode != RerunOutputMode.FileOnly)
            {
                var live = status.Live;
                EditorGUILayout.LabelField("Endpoint", status.GrpcEndpoint);
                EditorGUILayout.LabelField("Reconnect", status.Reconnect ? "On" : "Off");
                EditorGUILayout.LabelField("gRPC", live.LiveState.ToString());
                EditorGUILayout.LabelField("Live queue", $"{live.QueueDepth} pending, {live.QueuedBytes} bytes");
                EditorGUILayout.LabelField("Accepted / sent", $"{status.LiveAccepted} / {live.SentDataCount}");
                EditorGUILayout.LabelField("Dropped / unsent", $"{live.DroppedCount} / {status.LiveUnsent}");
                EditorGUILayout.LabelField("Reconnects / timeouts", $"{live.ReconnectCount} / {live.WriteTimeoutCount}");
                var error = status.Mode == RerunOutputMode.LiveOnly ? status.LastError : live.LastError;
                if (!string.IsNullOrEmpty(error))
                    EditorGUILayout.HelpBox(error, MessageType.Warning);
                if (status.LiveStopTimedOut)
                    EditorGUILayout.HelpBox("Live shutdown exceeded its time limit.", MessageType.Warning);
            }
        }

        private void OnEnable() => EditorApplication.update += RefreshDiagnostics;
        private void OnDisable() => EditorApplication.update -= RefreshDiagnostics;

        private void RefreshDiagnostics()
        {
            if (!Application.isPlaying || EditorApplication.timeSinceStartup < _refresh)
                return;
            _refresh = EditorApplication.timeSinceStartup + 0.5;
            Repaint();
        }
    }
}
