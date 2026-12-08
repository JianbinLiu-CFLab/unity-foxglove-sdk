// Copyright 2019-2021 Robotec.ai.
// Modifications Copyright (c) 2026 Jianbin Liu.
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//     http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.
//
// Modifications by Jianbin Liu:
// - Added an Editor-only custom typesupport native plugin registration contract.
// - Registered the Windows runtime plugin directory before custom packages, rejected custom packages that
//   ship runtime-owned DLL names, and warned once about runtime plugin paths too long for bare-name loads.

using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ROS2
{
/// <summary>
/// Registers the selected Editor custom-typesupport package before ROS 2 native initialization.
/// </summary>
/// <remarks>
/// Player builds deliberately do not inspect Unity Package Manager packages. Their plugin layout is
/// determined by the Player packaging step. This class only records native plugin directories with
/// ros2cs; it never creates ROS entities, executors, or transport endpoints.
/// </remarks>
public static class Ros2ForUnityNativePluginBootstrap
{
    /// <summary>Shortest DLL path at which a Windows bare-name load through PATH failed (Win32 206) in testing.</summary>
    private const int BareNameLoadFailurePathLength = 251;

    private static readonly object registrationMutex = new object();
    private static bool nativeInitializationStarted;
    private static bool runtimeDirectoryLengthChecked;

    /// <summary>
    /// Registers a selected Package Manager add-on's Windows native plugin directory in the Unity Editor.
    /// </summary>
    /// <param name="packageRoot">Resolved package root containing Runtime/Ros2ForUnity/Plugins/Windows/x86_64.</param>
    /// <returns>True when an Editor Windows directory was registered; false for non-Editor or non-Windows runtimes.</returns>
    /// <exception cref="ArgumentException">Thrown when the selected package does not provide the expected plugin directory,
    /// or ships a DLL whose name also exists in the Ros2ForUnity runtime plugin directory.</exception>
    /// <exception cref="InvalidOperationException">Thrown when registration occurs after ROS 2 native initialization begins.</exception>
    public static bool RegisterEditorPackagePluginDirectory(string packageRoot)
    {
#if UNITY_EDITOR
        if (Application.platform != RuntimePlatform.WindowsEditor)
        {
            return false;
        }

        if (String.IsNullOrWhiteSpace(packageRoot))
        {
            throw new ArgumentException("Custom typesupport package root cannot be empty.", nameof(packageRoot));
        }

        string pluginDirectory = Path.Combine(
            Path.GetFullPath(packageRoot),
            "Runtime",
            "Ros2ForUnity",
            "Plugins",
            "Windows",
            "x86_64");
        if (!Directory.Exists(pluginDirectory))
        {
            throw new ArgumentException(
                "Selected custom typesupport package has no Windows plugin directory: " + pluginDirectory,
                nameof(packageRoot));
        }

        string runtimeDirectory = ROS2ForUnity.GetPluginPath();
        List<string> runtimeOwnedNames = FindRuntimeOwnedDllNames(pluginDirectory, runtimeDirectory);
        if (runtimeOwnedNames.Count > 0)
        {
            throw new ArgumentException(
                "Selected custom typesupport package ships DLLs owned by the Ros2ForUnity runtime plugin directory "
                + runtimeDirectory + ": " + String.Join(", ", runtimeOwnedNames),
                nameof(packageRoot));
        }

        lock (registrationMutex)
        {
            if (nativeInitializationStarted)
            {
                throw new InvalidOperationException(
                    "Register the selected custom typesupport package before ROS2ForUnity creates its ROS 2 context.");
            }

            RegisterRuntimePluginDirectoryLocked(runtimeDirectory);
            GlobalVariables.RegisterNativeLibraryDirectory(pluginDirectory);
            return true;
        }
#else
        return false;
#endif
    }

    /// <summary>
    /// Registers the Windows runtime plugin directory with ros2cs, ahead of any custom package directory.
    /// </summary>
    internal static void RegisterRuntimePluginDirectory()
    {
        string runtimeDirectory = ROS2ForUnity.GetPluginPath();
        lock (registrationMutex)
        {
            RegisterRuntimePluginDirectoryLocked(runtimeDirectory);
        }
    }

    private static void RegisterRuntimePluginDirectoryLocked(string runtimeDirectory)
    {
        GlobalVariables.RegisterNativeLibraryDirectory(runtimeDirectory);
        if (runtimeDirectoryLengthChecked)
        {
            return;
        }

        runtimeDirectoryLengthChecked = true;
        string longestDll = null;
        foreach (string dll in Directory.GetFiles(runtimeDirectory, "*.dll"))
        {
            if (longestDll == null || dll.Length > longestDll.Length)
            {
                longestDll = dll;
            }
        }

        if (longestDll != null && longestDll.Length >= BareNameLoadFailurePathLength)
        {
            Debug.LogWarning(
                "Ros2ForUnity runtime plugin directory is too long for Windows bare-name DLL loads ("
                + runtimeDirectory.Length + " characters; longest DLL path " + longestDll.Length
                + ", loads failed from " + BareNameLoadFailurePathLength + "): " + runtimeDirectory
                + ". Move the project or Player to a shorter path.");
        }
    }

    private static List<string> FindRuntimeOwnedDllNames(string pluginDirectory, string runtimeDirectory)
    {
        var runtimeNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string dll in Directory.GetFiles(runtimeDirectory, "*.dll"))
        {
            runtimeNames.Add(Path.GetFileName(dll));
        }

        var owned = new List<string>();
        foreach (string dll in Directory.GetFiles(pluginDirectory, "*.dll"))
        {
            string name = Path.GetFileName(dll);
            if (runtimeNames.Contains(name))
            {
                owned.Add(name);
            }
        }
        owned.Sort(StringComparer.OrdinalIgnoreCase);
        return owned;
    }

    /// <summary>Prevents late Editor registrations after ros2cs native initialization begins.</summary>
    internal static void SealNativeLibraryRegistration()
    {
        lock (registrationMutex)
        {
            nativeInitializationStarted = true;
        }
    }

    /// <summary>Allows a later Editor Play session to register before a new ros2cs initialization attempt.</summary>
    internal static void ResetNativeLibraryRegistration()
    {
        lock (registrationMutex)
        {
            nativeInitializationStarted = false;
        }
    }
}
}
