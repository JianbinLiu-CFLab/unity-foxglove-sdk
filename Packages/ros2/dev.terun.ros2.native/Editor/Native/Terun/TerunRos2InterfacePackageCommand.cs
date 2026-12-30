// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Terun
// Purpose: Explicit Editor and -executeMethod entrypoint for static ROS2 interface generation.

#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Unity2Foxglove.Ros2ForUnity.Editor;
using Unity2Foxglove.Ros2ForUnity.Native;

namespace Unity.FoxgloveSDK.Editor
{
    /// <summary>
    /// This command is intentionally explicit: source generation, Play Mode,
    /// package import, and Player startup never invoke it. The source package
    /// is changed only by an operator request or a batch -executeMethod call.
    /// </summary>
    public static class TerunRos2InterfacePackageCommand
    {
        [MenuItem("Foxglove/Terun/Generate ROS2 Interface Source Package")]
        public static void GenerateFromMenu()
        {
            Run(generate: true, checkOnly: false, nextRevision: null, exitWhenBatch: false);
        }

        [MenuItem("Foxglove/Terun/Validate ROS2 Interface Source Package")]
        public static void ValidateFromMenu()
        {
            Run(generate: false, checkOnly: true, nextRevision: null, exitWhenBatch: false);
        }

        [MenuItem("Foxglove/Terun/Open ROS2 Interface Source Package")]
        public static void OpenSourcePackageFromMenu()
        {
            try
            {
                var packageRoot = GetSourcePackageRoot();
                if (!Directory.Exists(packageRoot))
                {
                    Debug.LogError("[Terun ROS2 interfaces] Static source package is not available.");
                    return;
                }

                EditorUtility.RevealInFinder(packageRoot);
            }
            catch (Exception)
            {
                Debug.LogError("[Terun ROS2 interfaces] Could not open the static source package.");
            }
        }

        /// <summary>
        /// Unity batch entry point. Accepts exactly one of <c>--check</c> or
        /// <c>--generate</c>, plus the optional explicit
        /// <c>--next-revision terun_interfaces_vN</c> argument.
        /// </summary>
        public static void ExecuteFromCommandLine()
        {
            var arguments = Environment.GetCommandLineArgs();
            var check = arguments.Any(argument => string.Equals(argument, "--check", StringComparison.Ordinal));
            var generate = arguments.Any(argument => string.Equals(argument, "--generate", StringComparison.Ordinal));
            var nextRevision = ReadOption(arguments, "--next-revision");
            var nextRevisionOptionCount = arguments.Count(argument =>
                string.Equals(argument, "--next-revision", StringComparison.Ordinal));
            if (nextRevisionOptionCount > 1
                || (nextRevisionOptionCount == 1
                    && string.IsNullOrEmpty(nextRevision)))
            {
                var argumentErrorCode = ReportArgumentError("--next-revision requires a value.");
                if (Application.isBatchMode)
                    EditorApplication.Exit(argumentErrorCode);
                return;
            }
            var exitCode = check == generate
                ? ReportArgumentError("Specify exactly one of --check or --generate.")
                : Run(generate, check, nextRevision, exitWhenBatch: true);

            if (Application.isBatchMode)
                EditorApplication.Exit(exitCode);
        }

        internal static string GetSourcePackageRoot()
            => Ros2ForUnityRepositoryPackages.Resolve(
                Path.Combine(GetRepositoryRoot(), "Packages"),
                TerunRos2InterfaceIdentity.UnityPackageId);

        internal static string GetRepositoryRoot()
        {
            var projectRoot = Directory.GetParent(Application.dataPath)?.Parent;
            if (projectRoot == null
                || !Directory.Exists(Path.Combine(projectRoot.FullName, "Packages", "backends", "dev.terun.foxglove")))
            {
                throw new DirectoryNotFoundException("Could not locate the Unity2Foxglove repository root from Application.dataPath.");
            }

            return projectRoot.FullName;
        }

        private static int Run(bool generate, bool checkOnly, string nextRevision, bool exitWhenBatch)
        {
            try
            {
                if (!string.IsNullOrEmpty(nextRevision) && !generate)
                    return ReportArgumentError("--next-revision is valid only with --generate.");

                var repoRoot = GetRepositoryRoot();
                var packageRoot = GetSourcePackageRoot();
                var sampleMetadata = File.Exists(Path.Combine(
                    repoRoot,
                    "Packages",
                    "backends",
                    "dev.terun.foxglove",
                    "Tests",
                    "Unit",
                    "Terun",
                    "Fixtures",
                    "CustomInterfaceSampleFixture.cs"));
                var model =
                    TerunCodeGenerator
                        .CollectReflectionGenerationModelForTransportProviders(requireComplete: true);

                if (checkOnly)
                {
                    var result = TerunRos2InterfacePackagePreflight.Evaluate(
                        packageRoot,
                        model,
                        sampleMetadata: sampleMetadata);
                    if (!result.IsReady)
                    {
                        Debug.LogError("[Terun ROS2 interfaces] " + result.DiagnosticCode + ": " + result.Action);
                        return 1;
                    }

                    Debug.Log("[Terun ROS2 interfaces] " + result.State + " " + result.RosPackageName + " " + result.ShortDigest);
                    return 0;
                }

                var selectedPackageName = TerunRos2InterfaceProjectSettings.ResolveRosPackageName(packageRoot);
                var hasCurrentLock = File.Exists(Path.Combine(
                    packageRoot,
                    "RuntimeSupport",
                    "terun-ros2-interface-lock.json"));
                var resultAfterWrite = TerunRos2InterfacePackageWriter.Generate(
                    repoRoot,
                    packageRoot,
                    model,
                    nextRevision ?? (hasCurrentLock ? null : selectedPackageName),
                    sampleMetadata: sampleMetadata);
                var preflight = TerunRos2InterfacePackagePreflight.Evaluate(
                    packageRoot,
                    model,
                    sampleMetadata: sampleMetadata);
                if (!preflight.IsReady)
                {
                    Debug.LogError("[Terun ROS2 interfaces] generation completed but preflight is "
                                   + preflight.State + ": " + preflight.Action);
                    return 1;
                }

                AssetDatabase.Refresh();
                Debug.Log("[Terun ROS2 interfaces] generated " + resultAfterWrite.Lock.RosPackageName
                          + " " + resultAfterWrite.Lock.InterfaceDigest.Substring(0, 12)
                          + (resultAfterWrite.Changed ? "." : " (already current)."));
                return 0;
            }
            catch (Exception exception)
            {
                Debug.LogError("[Terun ROS2 interfaces] " + exception.Message);
                if (!exitWhenBatch)
                    Debug.LogException(exception);
                return 1;
            }
        }

        private static int ReportArgumentError(string message)
        {
            Debug.LogError("[Terun ROS2 interfaces] " + message);
            return 2;
        }

        private static string ReadOption(string[] arguments, string option)
        {
            for (var i = 0; i < arguments.Length; i++)
            {
                if (!string.Equals(arguments[i], option, StringComparison.Ordinal))
                    continue;
                if (i + 1 >= arguments.Length || arguments[i + 1].StartsWith("--", StringComparison.Ordinal))
                    return string.Empty;
                return arguments[i + 1];
            }

            return null;
        }
    }
}
#endif
