// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

#if UNITY_EDITOR
using System;
using System.IO;
using System.Security.Cryptography;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.UnityLinker;
using UnityEngine;

namespace Unity2Foxglove.Ros2ForUnity.Editor
{
    /// <summary>Stages selected R2FU metadata and share resources into Player StreamingAssets.
    /// </summary>
    internal sealed class Ros2ForUnityRuntimePlayerStaging : IPreprocessBuildWithReport, IPostprocessBuildWithReport, IUnityLinkerProcessor
    {
        private const string StagingRelativePath = "Assets/StreamingAssets/Ros2ForUnity";
        public int callbackOrder => 50;

        static Ros2ForUnityRuntimePlayerStaging()
        {
            EditorApplication.delayCall += CleanupStaleStaging;
        }

        private static void CleanupStaleStaging()
        {
            var destination = Path.Combine(Application.dataPath, "StreamingAssets", "Ros2ForUnity");
            var marker = Path.Combine(destination, ".unity2foxglove-staged");
            if (File.Exists(marker))
            {
                Directory.Delete(destination, true);
                File.Delete(destination + ".meta");
                AssetDatabase.Refresh();
            }
        }

        public void OnPreprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.StandaloneWindows64)
                return;
            var package = SelectedPackageDirectory(out var selected);
            var source = Path.Combine(package, "Runtime", "Ros2ForUnity");
            var manifestSource = Path.Combine(package, "RuntimeSupport", "runtime-manifest.json");
            var destination = Path.Combine(Application.dataPath, "StreamingAssets", "Ros2ForUnity");
            if (!Directory.Exists(source))
                throw new BuildFailedException("Selected ROS2 For Unity runtime has no Runtime/Ros2ForUnity payload: " + package);
            if (!File.Exists(manifestSource))
                throw new BuildFailedException("Selected ROS2 For Unity runtime has no runtime manifest: " + manifestSource);
            CleanupStaleStaging();
            if (Directory.Exists(destination))
            {
                throw new BuildFailedException(
                    "Ros2ForUnity StreamingAssets already exists and is not owned by the SDK; " +
                    "move it before building so user files are not overwritten or deleted: " + destination);
            }
            Directory.CreateDirectory(destination);
            var manifestBytes = File.ReadAllBytes(manifestSource);
            File.WriteAllText(
                Path.Combine(destination, ".unity2foxglove-staged"),
                selected.PackageName + "|" + selected.RuntimeId + "|" + Hash(manifestBytes));
            CopyRequired(Path.Combine(source, "metadata_ros2_for_unity.xml"), destination);
            CopyRequired(Path.Combine(source, "metadata_ros2cs.xml"), destination);
            CopyRequired(
                manifestSource,
                destination);
            var share = Path.Combine(source, "Plugins", "Windows", "x86_64", "share");
            if (!Directory.Exists(share))
                throw new BuildFailedException("Selected ROS2 For Unity runtime has no plugin share payload: " + share);
            CopyDirectory(share, Path.Combine(destination, "share"));
            var packagedStreamingAssets = Path.Combine(source, "StreamingAssets", "Ros2ForUnity");
            if (Directory.Exists(packagedStreamingAssets))
                CopyDirectory(packagedStreamingAssets, destination);
        }

        public string GenerateAdditionalLinkXmlFile(BuildReport report, UnityLinkerBuildPipelineData data)
        {
            if (report.summary.platform != BuildTarget.StandaloneWindows64)
                return null;
            var path = Path.Combine(SelectedPackageDirectory(out _), "Runtime", "Ros2ForUnity", "link.xml");
            if (!File.Exists(path))
                throw new BuildFailedException("Selected ROS2 For Unity runtime has no linker descriptor: " + path);
            return path;
        }

        private static string SelectedPackageDirectory(out Ros2ForUnityRuntimeDescriptor selected)
        {
            var project = Directory.GetParent(Application.dataPath)?.FullName;
            var status = Ros2ForUnityRuntimeSelection.GetStatus(project);
            if (status == null || !status.HasSelection)
                throw new BuildFailedException(
                    status?.Diagnostic ?? "No active Windows ROS2 For Unity runtime package was found.");
            selected = status.SelectedRuntime;
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/" + selected.PackageName + "/package.json");
            if (string.IsNullOrEmpty(package?.resolvedPath))
                throw new BuildFailedException("Unity could not resolve the selected runtime package: " + selected.PackageName);
            return package.resolvedPath;
        }

        public void OnPostprocessBuild(BuildReport report)
            => CleanupStaleStaging();

        private static void CopyRequired(string source, string destination)
        {
            if (!File.Exists(source))
                throw new BuildFailedException("Selected ROS2 For Unity runtime is missing required staged file: " + source);
            File.Copy(source, Path.Combine(destination, Path.GetFileName(source)), true);
        }

        private static void CopyDirectory(string source, string destination)
        {
            Directory.CreateDirectory(destination);
            foreach (var file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), true);
            foreach (var directory in Directory.GetDirectories(source)) CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
        }

        private static string Hash(byte[] bytes)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes))
                    .Replace("-", string.Empty)
                    .ToLowerInvariant();
        }
    }
}
#endif
