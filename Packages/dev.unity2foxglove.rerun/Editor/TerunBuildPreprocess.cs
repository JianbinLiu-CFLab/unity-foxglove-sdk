// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor
// Purpose: Prepares scripts with [Terun] for a Player build.

using System;
using System.IO;
using System.Linq;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Unity.RerunSDK.Editor
{
    /// <summary>
    /// Writes the generated part of scripts with [Terun], and the list of types that IL2CPP must keep.
    /// </summary>
    public sealed class TerunBuildPreprocess : IPreprocessBuildWithReport
    {
        public int callbackOrder => -90;
        /// <summary>
        /// Handles the OnPreprocessBuild workflow for this component.
        /// </summary>
        public void OnPreprocessBuild(BuildReport report)
        {
            Debug.Log("[TerunBuildPreprocess] Generating Terun Player fallback sources...");

            try
            {
                var byType = TerunCodeGenerator.CollectTerunTypes();
                var files = TerunCodeGenerator.GenerateSourceFiles(byType, out _);
                var types = byType.Keys.ToList();
                var linkPath = Path.Combine(Application.dataPath, "Terun_link.xml");

                if (types.Count == 0)
                {
                    DeleteIfExists(linkPath);
                    Debug.Log("[TerunBuildPreprocess] No [Terun] sources found.");
                }
                else
                {
                    var linkXml = TerunCodeGenerator.EmitLinkXml(types);
                    File.WriteAllText(linkPath, linkXml);
                    foreach (var type in types)
                    {
                        var fullName = type.FullName ?? type.Name;
                        if (!linkXml.Contains($"fullname=\"{fullName}\""))
                            throw new InvalidOperationException($"Terun_link.xml validation missed {fullName}");
                    }

                    Debug.Log($"[TerunBuildPreprocess] Generated {files.Count} .g.cs file(s).");
                    Debug.Log($"[TerunBuildPreprocess] Wrote Terun_link.xml for {types.Count} type(s).");
                }
            }
            catch (Exception ex)
            {
                throw new BuildFailedException(
                    "[Terun] Player fallback generation failed.\n" +
                    "The build was stopped because Terun generated sources or IL2CPP preservation\n" +
                    "could not be prepared before the Player build.\n\n" +
                    "Details:\n" +
                    $"  - Reason: {ex.GetType().Name}: {ex.Message}\n");
            }
        }

        private static void DeleteIfExists(string path)
        {
            if (!File.Exists(path))
                return;
            File.Delete(path);
            var meta = path + ".meta";
            if (File.Exists(meta))
                File.Delete(meta);
            Debug.Log("[TerunBuildPreprocess] Removed stale Terun_link.xml.");
        }
    }
}
