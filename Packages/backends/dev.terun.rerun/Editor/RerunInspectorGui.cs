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
        /// Every publisher has these fields, so they are at the same place in every Inspector.
        internal static readonly string[] RateFields = { "_publishRateSource", "_publishRateHz", "_publishOnEnable" };
        internal static readonly string[] EntityFields = { "_entityPath", "_manager", "_warnIfManagerMissing" };

        /// <summary>The visible fields that only this kind of publisher has.</summary>
        internal static List<string> OwnFieldsOf(SerializedObject publisher)
        {
            var fields = new List<string>();
            var property = publisher.GetIterator();
            for (var enterChildren = true; property.NextVisible(enterChildren); enterChildren = false)
                if (property.name != "m_Script"
                    && Array.IndexOf(RateFields, property.name) < 0 && Array.IndexOf(EntityFields, property.name) < 0)
                    fields.Add(property.name);
            return fields;
        }

        public static void DrawManagerPreflight(
            SerializedObject serializedObject,
            RerunManager manager)
        {
            DrawDiagnostics(
                serializedObject,
                RerunInspectorDiagnostics.CollectManagerDiagnostics(serializedObject, manager));
        }

        /// <summary>Draws the rate. A publisher that follows the Manager shows the rate of the Manager.</summary>
        internal static void DrawPublishRate(
            SerializedObject serializedObject, RerunPublisherBase publisher, RerunRateMeter meter)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Publish Rate", EditorStyles.boldLabel);
            foreach (var field in RateFields)
            {
                if (field != "_publishRateHz" || !RerunPublisherPreflightDiagnostics.FollowsManagerRate(serializedObject))
                {
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(field));
                    continue;
                }
                using (new EditorGUI.DisabledScope(true))
                {
                    if (RerunPublisherPreflightDiagnostics.TryReadPublishRate(serializedObject, out var rate))
                        EditorGUILayout.FloatField("Publish Rate Hz", rate);
                    else
                        EditorGUILayout.TextField("Publish Rate Hz", "Set by the Manager");
                }
            }
            if (!Application.isPlaying) return;

            var measured = meter.Measure(EditorApplication.timeSinceStartup, publisher.PublishedCount);
            EditorGUILayout.LabelField("Actual Rate", double.IsNaN(measured) ? "measuring" : $"{measured:0.0} Hz");
            if (publisher.SkippedCount > 0)
                EditorGUILayout.LabelField("Skipped",
                    $"{publisher.SkippedCount} (earlier data was still being encoded)");
        }

        internal static void DrawEntity(SerializedObject serializedObject)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Entity", EditorStyles.boldLabel);
            foreach (var field in EntityFields)
                EditorGUILayout.PropertyField(serializedObject.FindProperty(field));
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
                DrawMessage(diagnostic);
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

        internal static void DrawMessages(IReadOnlyList<RerunInspectorDiagnostic> messages)
        {
            foreach (var message in messages) DrawMessage(message);
        }

        private static void DrawMessage(RerunInspectorDiagnostic message)
            => EditorGUILayout.HelpBox(message.Message, ToMessageType(message.Severity));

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
