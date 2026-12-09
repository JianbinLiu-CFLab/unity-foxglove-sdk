// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/FoxRun
// Purpose: Register a generated custom typesupport add-on's Editor-native directory before ROS2 loads it.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Reflection;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    /// <summary>
    /// Resolves a generated add-on package and delegates native registration
    /// to the selected R2FU runtime before a custom message can be resolved.
    /// </summary>
    /// <remarks>
    /// In a Player, Unity places the selected runtime and generated add-on
    /// libraries in the same Plugins directory already owned by R2FU. In an
    /// Editor, the add-on remains in its Package Manager location, so it must
    /// be registered explicitly before the first ROS2 native load.
    /// </remarks>
    public static class FoxRunRos2CustomTypesupportNativePluginBootstrap
    {
        /// <summary>
        /// Register the selected generated add-on package through R2FU's
        /// Editor-native bootstrap. This is intentionally a metadata/path
        /// operation: it creates no ROS2 node, executor, or transport endpoint.
        /// </summary>
        public static void Register(Assembly addOnAssembly)
        {
#if UNITY_EDITOR && UNITY_EDITOR_WIN
            if (addOnAssembly == null)
                return;

            RegisterEditorNativeDirectory(addOnAssembly, () =>
            {
                var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(addOnAssembly);
                return package != null
                       && !string.IsNullOrWhiteSpace(package.resolvedPath)
                       && ROS2.Ros2ForUnityNativePluginBootstrap.RegisterEditorPackagePluginDirectory(package.resolvedPath);
            });
#endif
        }

        internal static void RegisterEditorNativeDirectory(Assembly addOnAssembly, Func<bool> registerDirectory)
        {
            bool registered;
            try
            {
                registered = registerDirectory();
            }
            catch (Exception exception)
            {
                registered = false;
                UnityEngine.Debug.LogWarning(
                    "[FoxRun ROS2] Editor native plugin registration failed: " + exception.Message);
            }

            FoxRunRos2CustomTypesupportCatalogRegistry.SetNativePluginRegistrationResult(addOnAssembly, registered);
        }

        /// <summary>
        /// Reports completion to callers of the legacy process PATH cleanup.
        /// </summary>
        public static bool RestoreEditorProcessPath() => true;
    }
}
#endif
