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
    /// Provides Unity Editor support for Rerun Publisher Base Editor.
    /// </summary>
    [CustomEditor(typeof(RerunPublisherBase), true)]
    public class RerunPublisherBaseEditor : UnityEditor.Editor
    {
        /// <summary>
        /// Draws the custom Unity Inspector for the selected component.
        /// </summary>
        public override void OnInspectorGUI()
        {
            var publisher = (RerunPublisherBase)target;

            serializedObject.Update();
            RerunInspectorGui.DrawPublisherFields(serializedObject, publisher);
            RerunInspectorGui.DrawPublisherPreflight(serializedObject, publisher);
            serializedObject.ApplyModifiedProperties();
        }
    }
}
