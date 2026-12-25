// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Unity.FoxgloveSDK.Components;
using Unity.RerunSDK.Core;
using UnityEditor;
using UnityEngine;

namespace Unity.FoxgloveSDK.Rerun.Editor
{
    internal static class RerunProviderInspector
    {
        private const string LimitsFoldoutKey = "Unity2Foxglove.RerunProvider.Foldout.Limits";

        private static string _viewerEndpoint;
        private static string _viewerMessage;
        private static bool _viewerStarted;

        internal static void Draw(
            RerunTransportProvider provider, SerializedObject providerObject, FoxgloveManager manager)
        {
            providerObject.Update();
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
            var mode = providerObject.FindProperty("_outputMode");
            EditorGUILayout.PropertyField(mode);
            EditorGUILayout.PropertyField(providerObject.FindProperty("_applicationId"), new GUIContent("Application ID"));
            EditorGUILayout.LabelField("Unity capture", "source_time (Unix ns)");
            if ((RerunOutputMode)mode.intValue != RerunOutputMode.LiveOnly)
            {
                EditorGUILayout.PropertyField(providerObject.FindProperty("_rrdPath"), new GUIContent("RRD path"));
                EditorGUILayout.PropertyField(providerObject.FindProperty("_recordingCompression"));
            }
            if ((RerunOutputMode)mode.intValue != RerunOutputMode.FileOnly)
            {
                var endpoint = providerObject.FindProperty("_grpcEndpoint");
                EditorGUILayout.PropertyField(endpoint, new GUIContent("gRPC endpoint"));
                EditorGUILayout.PropertyField(providerObject.FindProperty("_reconnect"));
                DrawOpenViewer(endpoint.stringValue);
                EditorGUILayout.HelpBox("Unity live streaming needs YetAnotherHttpHandler and its native dependencies.", MessageType.Info);
            }
            EditorGUILayout.Space();
            DrawLimits(providerObject);
            providerObject.ApplyModifiedProperties();
        }

        private static void DrawOpenViewer(string endpoint)
        {
            var available = RerunViewerCommand.TryCreate(endpoint, out var startInfo, out var reason);
            using (new EditorGUI.DisabledScope(!available))
            {
                if (GUILayout.Button("Open Rerun Viewer"))
                {
                    _viewerEndpoint = endpoint;
                    _viewerStarted = RerunViewerCommand.TryStart(startInfo, out var error);
                    _viewerMessage = _viewerStarted
                        ? $"If no Viewer window opens, another program already uses port {new Uri(endpoint).Port}."
                        : error;
                }
            }
            if (!available)
                EditorGUILayout.HelpBox(reason, MessageType.Info);
            else if (_viewerEndpoint == endpoint)
                EditorGUILayout.HelpBox(_viewerMessage, _viewerStarted ? MessageType.Info : MessageType.Warning);
        }

        private static void DrawLimits(SerializedObject providerObject)
        {
            var expanded = SessionState.GetBool(LimitsFoldoutKey, false);
            var next = EditorGUILayout.Foldout(expanded, "Queue and ingress limits", true);
            if (next != expanded)
                SessionState.SetBool(LimitsFoldoutKey, next);
            if (!next)
                return;
            EditorGUILayout.PropertyField(providerObject.FindProperty("_maximumQueueMessages"));
            EditorGUILayout.PropertyField(providerObject.FindProperty("_maximumQueueMegabytes"));
            EditorGUILayout.PropertyField(providerObject.FindProperty("_shutdownTimeoutMilliseconds"));
            EditorGUILayout.PropertyField(providerObject.FindProperty("_maximumIngressPointsPerFrame"));
            EditorGUILayout.PropertyField(providerObject.FindProperty("_maximumIngressPointsPerSecond"));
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
    }
}
