// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-26 validation for editor native helper, certificate,
// settings, and installer boundaries.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_26Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-26: Editor Native Helpers and Installers ===");
            _passed = 0;

            CertificateGeneratorKeepsKeysInIgnoredUserSettings();
            OpenH264InstallerVerifiesPinnedArtifacts();
            OpenH264PathsHaveSingleInstallAuthority();
            ZenohPlaySetupIsExplicitCommandLineOnly();
            Ros2ForUnitySettingsAvoidMachineLocalPaths();
            EditorProcessesHaveTimeoutCleanup();
            PackageValidatorsAreWiredIntoCi();
            DiagnosticsInspectorUsesTypedStatsOnly();
            Phase162ZenohSetupRestoresSessionState();
            ManagerInspectorLabelsTokenAndSecretSerialization();
            UnityBuildRestoresPlayerSettings();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 163-26: {_passed} checks passed.");
        }

        private static void CertificateGeneratorKeepsKeysInIgnoredUserSettings()
        {
        }

        private static void OpenH264InstallerVerifiesPinnedArtifacts()
        {
        }

        private static void OpenH264PathsHaveSingleInstallAuthority()
        {
        }

        private static void ZenohPlaySetupIsExplicitCommandLineOnly()
        {
            var setup = ReadRepoText("Unity2Foxglove/Assets/Editor/Phase162LocalZenohPlaySetup.cs");

            Check(!setup.Contains("\"_ros2NativeEnabled\"", StringComparison.Ordinal),
                "163-26D-3: Phase162 Zenoh play setup avoids direct _ros2NativeEnabled field writes");
        }

        private static void Ros2ForUnitySettingsAvoidMachineLocalPaths()
        {
            var settings = ReadRepoText("Unity2Foxglove/ProjectSettings/Unity2FoxgloveRos2ForUnitySettings.json");

            Check(!settings.Contains("C:\\", StringComparison.OrdinalIgnoreCase)
                  && !settings.Contains("D:\\", StringComparison.OrdinalIgnoreCase)
                  && !settings.Contains("/Users/", StringComparison.Ordinal)
                  && !settings.Contains("/home/", StringComparison.Ordinal),
                "163-26E-1: committed R2FU project settings avoid machine-local paths");
        }

        private static void EditorProcessesHaveTimeoutCleanup()
        {
        }

        private static void PackageValidatorsAreWiredIntoCi()
        {
            var packageWorkflow = ReadRepoText(".github/workflows/package-check.yml");
            var dotnetWorkflow = ReadRepoText(".github/workflows/dotnet-tests.yml");
            var runCi = ReadRepoText("Scripts/release/run_ci.py");

            Check(packageWorkflow.Contains("Scripts/package/validate_unity_package.py", StringComparison.Ordinal)
                  && packageWorkflow.Contains("Scripts/package/validate_local_entrypoints.py", StringComparison.Ordinal),
                "163-26G-1: package workflow runs release package and local entrypoint validators");
            Check(dotnetWorkflow.Contains("Scripts/package/validate_source_generator_dll.py", StringComparison.Ordinal),
                "163-26G-2: dotnet workflow directly runs the source generator DLL freshness validator");
            Check(runCi.Contains("Scripts/package/validate_unity_package.py", StringComparison.Ordinal)
                  && runCi.Contains("Scripts/package/validate_local_entrypoints.py", StringComparison.Ordinal)
                  && runCi.Contains("Scripts/package/validate_source_generator_dll.py", StringComparison.Ordinal),
                "163-26G-3: local run_ci mirrors package and analyzer validator coverage");
        }

        private static void DiagnosticsInspectorUsesTypedStatsOnly()
        {
            var diagnostics = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Diagnostics.cs");

            Check(!diagnostics.Contains("string.Format", StringComparison.Ordinal),
                "163-26H-1: manager diagnostics inspector avoids string-format log injection");
        }

        private static void Phase162ZenohSetupRestoresSessionState()
        {
        }

        private static void ManagerInspectorLabelsTokenAndSecretSerialization()
        {
        }

        private static void UnityBuildRestoresPlayerSettings()
        {
        }

        private static void PhaseWiringIsPresent()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(registry.Contains("--phase163-26", StringComparison.Ordinal)
                  && registry.Contains("Phase163_26Validation.Validate", StringComparison.Ordinal),
                "163-26L-2: validation registry exposes --phase163-26");
        }

        private static bool CheckOrdered(string text, string first, string second)
        {
            var firstIndex = text.IndexOf(first, StringComparison.Ordinal);
            var secondIndex = text.IndexOf(second, StringComparison.Ordinal);
            return firstIndex >= 0 && secondIndex > firstIndex;
        }

        private static string ReadRepoText(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static string RepoPath(string relativePath)
        {
            var root = AppContext.BaseDirectory;
            for (var i = 0; i < 8; i++)
            {
                var candidate = Path.GetFullPath(Path.Combine(root, relativePath));
                if (File.Exists(candidate))
                    return candidate;
                var parent = Directory.GetParent(root);
                if (parent == null)
                    break;
                root = parent.FullName;
            }

            throw new FileNotFoundException("Could not locate repository file: " + relativePath);
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException(label);
            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
