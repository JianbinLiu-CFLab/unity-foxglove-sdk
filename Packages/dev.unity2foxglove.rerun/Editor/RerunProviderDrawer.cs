// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Unity.FoxgloveSDK.Rerun.Editor
{
    [InitializeOnLoad]
    internal sealed class RerunProviderDrawer : IFoxRunTransportProviderDrawer
    {
        static RerunProviderDrawer()
        {
            FoxRunTransportProviderDrawerRegistry.Register(new RerunProviderDrawer());
        }

        public string TransportId => RerunTransportProvider.ProviderId;

        public string DisplayName => "Rerun";

        public int Order => 100;

        public FoxRunTransportCapabilities Capabilities => FoxRunTransportCapabilities.Publish;

        public void EnsureProvider(FoxgloveManager manager)
        {
            if (manager == null || manager.GetComponent<RerunTransportProvider>() != null)
                return;

            var provider = Undo.AddComponent<RerunTransportProvider>(manager.gameObject);
            PrefabUtility.RecordPrefabInstancePropertyModifications(provider);
            if (!Application.isPlaying && manager.gameObject.scene.IsValid())
                EditorSceneManager.MarkSceneDirty(manager.gameObject.scene);
        }

        public void Draw(FoxgloveManager manager, SerializedObject managerObject)
        {
            var provider = manager != null ? manager.GetComponent<RerunTransportProvider>() : null;
            if (provider == null)
                return;

            EditorGUILayout.Space();
            EditorGUILayout.LabelField(DisplayName, EditorStyles.boldLabel);
            using (var providerObject = new SerializedObject(provider))
                RerunProviderInspector.Draw(provider, providerObject, manager);
        }
    }
}
