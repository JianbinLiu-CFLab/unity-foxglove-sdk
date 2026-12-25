// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor
// Purpose: Renders shared Unity Editor Inspector diagnostics for Unity2Rerun.

using System.Collections.Generic;
using Unity.RerunSDK.Unity;
using UnityEditor;
using UnityEngine;

namespace Unity.RerunSDK.Editor
{
    internal static class RerunInspectorGui
    {
        public static void DrawManagerPreflight(
            SerializedObject serializedObject,
            RerunManager manager)
        {
            DrawDiagnostics(
                serializedObject,
                RerunInspectorDiagnostics.CollectManagerDiagnostics(serializedObject, manager));
        }

        public static void DrawPublisherPreflight(
            SerializedObject serializedObject,
            RerunPublisherBase publisher)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Preflight", EditorStyles.boldLabel);
            DrawDiagnostics(
                serializedObject,
                RerunInspectorDiagnostics.CollectPublisherDiagnostics(serializedObject, publisher));
        }

        private static void DrawDiagnostics(
            SerializedObject serializedObject,
            IReadOnlyList<RerunInspectorDiagnostic> diagnostics)
        {
            for (var i = 0; i < diagnostics.Count; i++)
            {
                var diagnostic = diagnostics[i];
                EditorGUILayout.HelpBox(diagnostic.Message, ToMessageType(diagnostic.Severity));
                if (!diagnostic.HasRepair)
                    continue;

                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button(diagnostic.RepairLabel, GUILayout.Width(190)))
                    {
                        RerunInspectorDiagnostics.ApplyRepair(serializedObject, diagnostic);
                    }
                }
            }
        }

        private static MessageType ToMessageType(RerunInspectorDiagnosticSeverity severity)
        {
            return severity switch
            {
                RerunInspectorDiagnosticSeverity.Error => MessageType.Error,
                RerunInspectorDiagnosticSeverity.Warning => MessageType.Warning,
                _ => MessageType.Info,
            };
        }
    }
}
