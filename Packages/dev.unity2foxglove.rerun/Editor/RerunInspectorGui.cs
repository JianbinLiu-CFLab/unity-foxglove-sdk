// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor
// Purpose: Renders shared Unity Editor Inspector diagnostics for Unity2Rerun.

using System;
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

        /// <summary>
        /// Draws the serialized fields of a publisher. A publisher that follows the Manager shows the Manager's rate.
        /// </summary>
        public static void DrawPublisherFields(
            SerializedObject serializedObject,
            params string[] excluded)
        {
            var property = serializedObject.GetIterator();
            for (var enterChildren = true; property.NextVisible(enterChildren); enterChildren = false)
            {
                if (property.name == "m_Script" || Array.IndexOf(excluded, property.name) >= 0)
                    continue;

                if (property.name == "_publishRateHz"
                    && RerunPublisherPreflightDiagnostics.FollowsManagerRate(serializedObject))
                {
                    using (new EditorGUI.DisabledScope(true))
                    {
                        if (RerunPublisherPreflightDiagnostics.TryReadPublishRate(serializedObject, out var rate))
                            EditorGUILayout.FloatField("Publish Rate Hz", rate);
                        else
                            EditorGUILayout.TextField("Publish Rate Hz", "Set by the Manager");
                    }
                }
                else
                {
                    EditorGUILayout.PropertyField(property, true);
                }
            }
        }

        public static void DrawPublisherPreflight(
            SerializedObject serializedObject,
            RerunPublisherBase publisher)
        {
            EditorGUILayout.Space();
            DrawDiagnostics(
                serializedObject,
                RerunInspectorDiagnostics.CollectPublisherDiagnostics(serializedObject, publisher));
        }

        private static void DrawDiagnostics(
            SerializedObject serializedObject,
            IReadOnlyList<RerunInspectorDiagnostic> diagnostics)
        {
            if (diagnostics.Count == 1 && diagnostics[0].Message == RerunInspectorDiagnostics.NoIssues)
            {
                EditorGUILayout.LabelField("Preflight", diagnostics[0].Message);
                return;
            }

            EditorGUILayout.LabelField("Preflight", EditorStyles.boldLabel);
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
