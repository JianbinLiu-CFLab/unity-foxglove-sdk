// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor
// Purpose: Writes the generated part of scripts with [Terun] after each compilation.

using System;
using UnityEditor;
using UnityEngine;

namespace Unity.RerunSDK.Editor
{
    /// <summary>
    /// Writes the generated part of scripts with [Terun] after each compilation.
    /// </summary>
    [InitializeOnLoad]
    internal static class TerunEditorGenerationBootstrap
    {
        static TerunEditorGenerationBootstrap()
        {
            EditorApplication.delayCall += GenerateWhenEditorIsIdle;
        }

        private static void GenerateWhenEditorIsIdle()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || BuildPipeline.isBuildingPlayer)
            {
                EditorApplication.delayCall += GenerateWhenEditorIsIdle;
                return;
            }

            try
            {
                var byType = TerunCodeGenerator.CollectTerunTypes();
                TerunCodeGenerator.GenerateSourceFiles(byType, out var wroteAnyFiles);
                if (wroteAnyFiles)
                    AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Terun] Editor source generation skipped: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }
}
