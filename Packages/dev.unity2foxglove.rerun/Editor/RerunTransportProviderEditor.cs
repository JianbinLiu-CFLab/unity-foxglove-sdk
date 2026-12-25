// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using Unity.FoxgloveSDK.Components;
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
            var provider = (RerunTransportProvider)target;
            RerunProviderInspector.Draw(provider, serializedObject, provider.GetComponent<FoxgloveManager>());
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
