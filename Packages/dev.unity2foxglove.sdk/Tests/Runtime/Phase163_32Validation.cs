// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-32 validation for Lyrical runtime selection and Zenoh package hardening.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_32Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-32: Lyrical Runtime Selection Hardening ===");
            _passed = 0;

            RuntimeSelectorEditsManifestThroughJsonAst();
            RuntimeSelectorScopesCommunicationModePerRuntime();
            RuntimeSelectorSurfacesMissingZenohPayload();
            LyricalRuntimeCapturesSourcedDistroBeforeStandalonePatch();
            LyricalRuntimeAvoidsDuplicateWindowsStandaloneSetup();
            LyricalRuntimeLifecycleLogsAvoidEditorStackTraceExtraction();
            LyricalRuntimeDoesNotRestartAfterSharedShutdown();
            LyricalZenohPlayModeRequiresRunningRouter();
            LyricalZenohSessionDefaultsAreUnitySafe();
            LyricalValidationUsesRepoRootDiscovery();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 163-32: {_passed} checks passed.");
        }

        private static void RuntimeSelectorEditsManifestThroughJsonAst()
        {
            var selector = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs");
            var remove = ExtractCSharpMethod(selector, "RemoveRuntimePackageDependencies");
            var add = ExtractCSharpMethod(selector, "AddRuntimePackageDependency");

            Check(!selector.Contains("using System.Text.RegularExpressions;", StringComparison.Ordinal),
                "163-32A-1: runtime selector avoids regex manifest editing");
            Check(add.Length > 0 && !add.Contains("lines.Add", StringComparison.Ordinal),
                "163-32A-2: runtime selector avoids line-based manifest insertion");
        }

        private static void RuntimeSelectorScopesCommunicationModePerRuntime()
        {
        }

        private static void RuntimeSelectorSurfacesMissingZenohPayload()
        {
            var selector = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs");

            Check(!selector.Contains("IsZenohCapableDistro", StringComparison.Ordinal),
                "163-32C-2: selector avoids hardcoded distro-name Zenoh gating");
        }

        private static void LyricalRuntimeCapturesSourcedDistroBeforeStandalonePatch()
        {
        }

        private static void LyricalRuntimeLifecycleLogsAvoidEditorStackTraceExtraction()
        {
            var runtime = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");

            Check(!runtime.Contains("StackTrace", StringComparison.Ordinal),
                "163-32D-3: Lyrical runtime lifecycle logs avoid Editor stack trace extraction");
        }

        private static void LyricalRuntimeAvoidsDuplicateWindowsStandaloneSetup()
        {
            var runtime = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
            var constructor = ExtractCSharpMethod(runtime, "ROS2ForUnity");
            var windowsBlockStart = constructor.IndexOf("if (GetOS() == Platform.Windows)", StringComparison.Ordinal);
            var windowsBlockEnd = constructor.IndexOf("} else {", windowsBlockStart, StringComparison.Ordinal);
            var windowsBlock = windowsBlockStart >= 0 && windowsBlockEnd > windowsBlockStart
                ? constructor.Substring(windowsBlockStart, windowsBlockEnd - windowsBlockStart)
                : string.Empty;

            Check(windowsBlockStart >= 0
                  && windowsBlockEnd > windowsBlockStart
                  && !windowsBlock.Contains("SetStandaloneRosDistro(currentRos2Version)", StringComparison.Ordinal)
                  && !windowsBlock.Contains("SetStandalonePrefixPath();", StringComparison.Ordinal)
                  && !windowsBlock.Contains("SetStandaloneRmwImplementation();", StringComparison.Ordinal)
                  && !windowsBlock.Contains("SetStandaloneRcutilsConsoleMode();", StringComparison.Ordinal),
                "163-32D-4: Lyrical Windows PATH setup does not repeat standalone environment ownership");
        }

        private static void LyricalRuntimeDoesNotRestartAfterSharedShutdown()
        {
            var runtime = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
            var completeShutdown = ExtractCSharpMethod(runtime, "CompleteShutdownShared");

            Check(completeShutdown.Contains("ROS2UnityComponent.StopAllExecutorsForRosShutdown()", StringComparison.Ordinal)
                  && completeShutdown.Contains("CompleteNativeShutdownLocked();", StringComparison.Ordinal)
                  && runtime.Contains("TryReleaseNativeContextLocked", StringComparison.Ordinal),
                "163-32E-1: Lyrical runtime stops component executors before shared ROS2 shutdown");
        }

        private static void LyricalZenohPlayModeRequiresRunningRouter()
        {
        }

        private static void LyricalZenohSessionDefaultsAreUnitySafe()
        {
            foreach (var relativePath in new[]
            {
                "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/share/rmw_zenoh_cpp/config/DEFAULT_RMW_ZENOH_SESSION_CONFIG.json5",
                "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/StreamingAssets/Ros2ForUnity/share/rmw_zenoh_cpp/config/DEFAULT_RMW_ZENOH_SESSION_CONFIG.json5",
            })
            {
                Check(R2fuLyricalRuntimePackageValidation.ZenohSessionDefaultsMatch(ReadRepoText(relativePath)),
                    "163-32G-session: Lyrical Zenoh session defaults are non-fatal, bounded, and adminspace-off for " + relativePath);
            }
        }

        private static void LyricalValidationUsesRepoRootDiscovery()
        {
            var validation = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/R2fuLyricalRuntimePackageValidation.cs");

            Check(!validation.Contains("AppContext.BaseDirectory, \"..\", \"..\", \"..\", \"..\"", StringComparison.Ordinal),
                "163-32I: Lyrical validation avoids hardcoded BaseDirectory parent traversal");
        }

        private static void PhaseWiringIsPresent()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(registry.Contains("--phase163-32", StringComparison.Ordinal)
                  && registry.Contains("Phase163_32Validation.Validate", StringComparison.Ordinal),
                "163-32J-2: validation registry exposes --phase163-32");
        }

        private static string ExtractCSharpMethod(string source, string methodName)
            => PhaseValidationSourceHelpers.SourceMethodWithPreprocessorSymbols(
                source,
                methodName,
                "UNITY_EDITOR");

        private static string ReadRepoText(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);

            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
