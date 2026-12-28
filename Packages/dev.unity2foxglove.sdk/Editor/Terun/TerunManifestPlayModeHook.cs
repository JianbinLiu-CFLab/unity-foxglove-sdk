// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Terun
// Purpose: Refreshes Terun canonical manifest artifacts before Editor Play Mode.

using System;
using UnityEditor;
using UnityEngine;

namespace Unity.FoxgloveSDK.Editor
{
    [InitializeOnLoad]
    internal static class TerunManifestPlayModeHook
    {
        private static bool _schemaInfoRefreshQueued;

        static TerunManifestPlayModeHook()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.ExitingEditMode)
                return;

            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.isPlaying = false;
                Debug.LogWarning("[Terun] Skipping canonical manifest refresh before Play Mode while Unity is compiling or updating assets. Play Mode was canceled.");
                return;
            }

            try
            {
                Unity2FoxgloveSchemaEvidenceSettings.SyncOpenSceneManagers();
                var refresh = TerunCodeGenerator.GenerateManifestFilesOnlyWithResult();
                var aggregate = Unity2FoxgloveSchemaManifestGenerator.GenerateArtifacts(refresh.Manifest);
                Debug.Log("[Terun] Refreshed canonical manifest, schema info, and SDK schema manifest before Play Mode: " +
                          refresh.Manifest.GlobalManifestHash + " / " + aggregate.SdkSchemaManifestHash);

                if (refresh.SchemaInfoChanged)
                {
                    EditorApplication.isPlaying = false;
                    QueueSchemaInfoRefreshAfterPlayCancellation();
                    // A synchronous import while ExitingEditMode can overlap native
                    // runtime teardown. Cancel first, then refresh the artifact set
                    // from a stable Editor update so the next Play attempt sees the
                    // new constants.
                    Debug.LogWarning(
                        "[Terun] Generated TerunSchemaInfo.g.cs changed before Play Mode. " +
                        "Unity must recompile it before runtime schema consumers can use the new manifest hash. " +
                        "Play Mode was canceled; press Play again after compilation finishes.");
                }
            }
            catch (Exception ex)
            {
                EditorApplication.isPlaying = false;
                Debug.LogError("[Terun] Failed to refresh canonical manifest before Play Mode:\n" + ex);
            }
        }

        private static void QueueSchemaInfoRefreshAfterPlayCancellation()
        {
            if (_schemaInfoRefreshQueued)
                return;

            _schemaInfoRefreshQueued = true;
            EditorApplication.delayCall += RefreshSchemaInfoAfterPlayCancellation;
        }

        private static void RefreshSchemaInfoAfterPlayCancellation()
        {
            _schemaInfoRefreshQueued = false;
            if (EditorApplication.isPlayingOrWillChangePlaymode
                || EditorApplication.isCompiling
                || EditorApplication.isUpdating)
            {
                QueueSchemaInfoRefreshAfterPlayCancellation();
                return;
            }

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }
    }
}
