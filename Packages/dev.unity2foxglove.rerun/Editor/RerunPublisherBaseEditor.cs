// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor
// Purpose: Provides Unity Editor Inspector and build-time tooling for Unity2Rerun.

using Unity.RerunSDK.Unity;
using UnityEditor;
using UnityEngine;

namespace Unity.RerunSDK.Editor
{
    /// <summary>
    /// Draws every publisher in the same order: its own settings, the publish rate, the entity and the preflight.
    /// </summary>
    [CustomEditor(typeof(RerunPublisherBase), true)]
    public class RerunPublisherBaseEditor : UnityEditor.Editor
    {
        private readonly RerunRateMeter _meter = new RerunRateMeter();

        /// <summary>Keeps the measured rate up to date while playing.</summary>
        public override bool RequiresConstantRepaint() => Application.isPlaying;

        /// <summary>
        /// Draws the custom Unity Inspector for the selected component.
        /// </summary>
        public override void OnInspectorGUI()
        {
            var publisher = (RerunPublisherBase)target;

            serializedObject.Update();
            foreach (var field in RerunInspectorGui.OwnFieldsOf(serializedObject))
                if (IsShown(field))
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(field), true);
            RerunInspectorGui.DrawPublishRate(serializedObject, publisher, _meter);
            RerunInspectorGui.DrawEntity(serializedObject);
            RerunInspectorGui.DrawPublisherPreflight(serializedObject, publisher);
            serializedObject.ApplyModifiedProperties();
        }

        /// <summary>Lets an editor hide a field that has no effect with the current settings.</summary>
        private protected virtual bool IsShown(string field) => true;
    }
}
