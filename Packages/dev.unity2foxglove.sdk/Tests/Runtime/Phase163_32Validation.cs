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
            LyricalBuilderAndValidatorRegenerateRuntimePatches();
            LyricalValidationUsesRepoRootDiscovery();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 163-32: {_passed} checks passed.");
        }

        private static void RuntimeSelectorEditsManifestThroughJsonAst()
        {
            var selector = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs");
            var remove = ExtractCSharpMethod(selector, "RemoveRuntimePackageDependencies");
            var add = ExtractCSharpMethod(selector, "AddRuntimePackageDependency");

            Check(!selector.Contains("using System.Text.RegularExpressions;", StringComparison.Ordinal)
                  && remove.Contains("ReadManifestJson", StringComparison.Ordinal)
                  && remove.Contains("dependencies.Properties()", StringComparison.Ordinal)
                  && remove.Contains("property.Remove();", StringComparison.Ordinal),
                "163-32A-1: runtime selector removes manifest runtime dependencies through parsed JSON properties");
            Check(add.Contains("new JProperty(packageName", StringComparison.Ordinal)
                  && add.Contains("anchor.AddAfterSelf", StringComparison.Ordinal)
                  && add.Contains("dependencies object is empty", StringComparison.Ordinal)
                  && !add.Contains("lines.Add", StringComparison.Ordinal),
                "163-32A-2: runtime selector inserts the active runtime with an explicit JSON anchor");
            Check(selector.Contains("SerializeManifest", StringComparison.Ordinal)
                  && selector.Contains("DetectLineEnding(manifest)", StringComparison.Ordinal)
                  && selector.Contains("Newtonsoft.Json.Formatting.Indented", StringComparison.Ordinal),
                "163-32A-3: runtime selector serializes valid manifest JSON while preserving line ending style");
        }

        private static void RuntimeSelectorScopesCommunicationModePerRuntime()
        {
            var selector = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs");
            var getter = ExtractCSharpMethod(selector, "GetCommunicationModeForRuntime");
            var setter = ExtractCSharpMethod(selector, "SetCommunicationMode");

            Check(selector.Contains("GetCommunicationModeSettingsKey", StringComparison.Ordinal)
                  && getter.Contains("GetCommunicationModeSettingsKey(runtime)", StringComparison.Ordinal)
                  && getter.Contains("CommunicationModeEditorUserSettingsKey", StringComparison.Ordinal)
                  && setter.Contains("GetCommunicationModeSettingsKey(runtime)", StringComparison.Ordinal),
                "163-32B: communication-mode preference is scoped to the selected runtime package with legacy fallback");
        }

        private static void RuntimeSelectorSurfacesMissingZenohPayload()
        {
            var selector = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs");
            var descriptor = selector;
            var inspector = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelectorInspector.cs");
            var capabilities = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeCapabilityModel.cs");
            var descriptorCtor = ExtractCSharpMethod(descriptor, "Ros2ForUnityRuntimeDescriptor");
            var descriptorFactory = ExtractCSharpMethod(selector, "TryCreateDescriptor");
            var diagnostic = ExtractCSharpMethod(selector, "ComputeZenohPayloadDiagnostic");

            Check(descriptor.Contains("public string ZenohPayloadDiagnostic", StringComparison.Ordinal)
                  && descriptorCtor.Contains("ZenohPayloadDiagnostic = zenohPayloadDiagnostic", StringComparison.Ordinal)
                  && diagnostic.Contains("rmw_zenoh_cpp native library", StringComparison.Ordinal)
                  && diagnostic.Contains("StreamingAssets Zenoh router config", StringComparison.Ordinal)
                  && diagnostic.Contains("Rebuild or re-import the runtime ZIP", StringComparison.Ordinal),
                "163-32C-1: runtime descriptor records why Zenoh is unavailable when payload files are missing");
            Check(selector.Contains("GetZenohPayloadDiagnostic(packageDirectory, capabilities.SupportsZenoh)", StringComparison.Ordinal)
                  && capabilities.Contains("ZenohRmwImplementation", StringComparison.Ordinal)
                  && !selector.Contains("IsZenohCapableDistro", StringComparison.Ordinal)
                  && inspector.Contains("SelectedRuntime.ZenohPayloadDiagnostic", StringComparison.Ordinal)
                  && inspector.Contains("MessageType.Warning", StringComparison.Ordinal),
                "163-32C-2: Inspector shows a warning instead of silently hiding an incomplete manifest-declared Zenoh payload");
            Check(descriptorCtor.Contains("BuildAvailableCommunicationModes(Capabilities.CommunicationModes, ZenohPayloadDiagnostic)", StringComparison.Ordinal)
                  && descriptorFactory.Contains("var descriptor = new Ros2ForUnityRuntimeDescriptor(", StringComparison.Ordinal)
                  && descriptorFactory.Contains("descriptor.CommunicationModes.Count == 0", StringComparison.Ordinal)
                  && descriptorFactory.Contains("return null;", StringComparison.Ordinal),
                "163-32C-3: selector rejects a candidate when payload filtering leaves no available communication mode");
        }

        private static void LyricalRuntimeCapturesSourcedDistroBeforeStandalonePatch()
        {
            var runtime = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
            var constructor = ExtractCSharpMethod(runtime, "ROS2ForUnity");
            var checkIntegrity = PhaseValidationSourceHelpers.SourceMethod(
                runtime,
                "public void CheckIntegrity()");

            Check(runtime.Contains("public void CheckIntegrity()", StringComparison.Ordinal)
                  && checkIntegrity.Contains("GetROSVersionSourced()", StringComparison.Ordinal)
                  && runtime.Contains("private static void FailIntegrity", StringComparison.Ordinal),
                "163-32D-1: Lyrical runtime exposes public integrity validation and fails closed on mismatches");
            Check(constructor.Contains("CheckIntegrity();", StringComparison.Ordinal)
                  && constructor.Contains("SetStandaloneRosDistro(currentRos2Version);", StringComparison.Ordinal)
                  && constructor.IndexOf("CheckIntegrity();", StringComparison.Ordinal)
                     < constructor.IndexOf("SetStandaloneRosDistro(currentRos2Version);", StringComparison.Ordinal)
                  && constructor.Contains("SetStandaloneRmwImplementation();", StringComparison.Ordinal),
                "163-32D-2: Lyrical standalone startup validates integrity before owning packaged environment variables");
        }

        private static void LyricalRuntimeLifecycleLogsAvoidEditorStackTraceExtraction()
        {
            var runtime = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
            var constructor = ExtractCSharpMethod(runtime, "ROS2ForUnity");
            var shutdown = ExtractCSharpMethod(runtime, "FinishShutdownShared");

            Check(constructor.Contains("Debug.Log(\"ROS2 version: ", StringComparison.Ordinal)
                  && runtime.Contains("TryReleaseNativeContextLocked", StringComparison.Ordinal)
                  && !runtime.Contains("StackTrace", StringComparison.Ordinal),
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

            Check(runtime.Contains("SetProcessEnvironmentVariable", StringComparison.Ordinal)
                  && runtime.Contains("_wputenv_s", StringComparison.Ordinal)
                  && runtime.Contains("if (GetOS() == Platform.Windows)", StringComparison.Ordinal)
                  && !windowsBlock.Contains("SetStandaloneRosDistro(currentRos2Version)", StringComparison.Ordinal)
                  && !windowsBlock.Contains("SetStandalonePrefixPath();", StringComparison.Ordinal)
                  && !windowsBlock.Contains("SetStandaloneRmwImplementation();", StringComparison.Ordinal)
                  && !windowsBlock.Contains("SetStandaloneRcutilsConsoleMode();", StringComparison.Ordinal),
                "163-32D-4: Lyrical Windows PATH setup does not repeat standalone environment ownership and guards CRT import");
        }

        private static void LyricalRuntimeDoesNotRestartAfterSharedShutdown()
        {
            var runtime = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
            var component = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/Scripts/ROS2UnityComponent.cs");
            var completeShutdown = ExtractCSharpMethod(runtime, "CompleteShutdownShared");
            var finishShutdown = ExtractCSharpMethod(runtime, "FinishShutdownShared");

            Check(completeShutdown.Contains("ROS2UnityComponent.StopAllExecutorsForRosShutdown()", StringComparison.Ordinal)
                  && completeShutdown.Contains("CompleteNativeShutdownLocked();", StringComparison.Ordinal)
                  && runtime.Contains("TryReleaseNativeContextLocked", StringComparison.Ordinal),
                "163-32E-1: Lyrical runtime stops component executors before shared ROS2 shutdown");
            Check(component.Contains("private volatile bool runtimeShutdownRequested", StringComparison.Ordinal)
                  && component.Contains("StopAllExecutorsForRosShutdown", StringComparison.Ordinal)
                  && component.Contains("StopForRosShutdown()", StringComparison.Ordinal)
                  && component.Contains("DisposeNodes()", StringComparison.Ordinal)
                  && component.Contains("throw new ObjectDisposedException(nameof(ROS2UnityComponent))", StringComparison.Ordinal)
                  && component.Contains("runtimeShutdownRequested", StringComparison.Ordinal)
                  && component.Contains("ros2forUnity == null", StringComparison.Ordinal)
                  && component.Contains("ros2forUnity = null;", StringComparison.Ordinal)
                  && component.Contains("void Awake()", StringComparison.Ordinal)
                  && component.Contains("ROS2ForUnity.PrewarmUnityMainThreadPaths();", StringComparison.Ordinal)
                  && component.Contains("runtimeShutdownRequested = false;", StringComparison.Ordinal),
                "163-32E-2: Lyrical component does not lazy-construct or start an executor after shared shutdown begins");
        }

        private static void LyricalZenohPlayModeRequiresRunningRouter()
        {
            var guard = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimePlayModeGuard.cs");
            var onPlayMode = ExtractCSharpMethod(guard, "OnPlayModeStateChanged");
            var onExitingEditMode = ExtractCSharpMethod(guard, "OnExitingEditMode");
            var requireRouter = ExtractCSharpMethod(guard, "TryGetMissingZenohRouterDiagnostic");
            var nativeDemand = ExtractCSharpMethod(guard, "HasR2fuNativeDemand");
            var processProbe = ExtractCSharpMethod(guard, "IsZenohRouterProcessRunning");

            Check(onPlayMode.Contains("OnExitingEditMode();", StringComparison.Ordinal)
                  && onExitingEditMode.Contains("TryGetMissingZenohRouterDiagnostic(status, out var zenohRouterDiagnostic)", StringComparison.Ordinal)
                  && onExitingEditMode.Contains("EditorApplication.isPlaying = false", StringComparison.Ordinal)
                  && requireRouter.Contains("HasR2fuNativeDemand()", StringComparison.Ordinal)
                  && guard.Contains("R2fuProviderId", StringComparison.Ordinal)
                  && guard.Contains("PublishTransportIdsSerializedProperty", StringComparison.Ordinal)
                  && guard.Contains("_foxRunPublishTransportIds", StringComparison.Ordinal)
                  && guard.Contains("FoxRunInboundEnabledSerializedProperty", StringComparison.Ordinal)
                  && guard.Contains("SubscribeTransportIdSerializedProperty", StringComparison.Ordinal)
                  && guard.Contains("_foxRunSubscribeTransportId", StringComparison.Ordinal)
                  && nativeDemand.Contains("CaptureLoadedScenes()", StringComparison.Ordinal)
                  && nativeDemand.Contains("HasExplicitPublishTransport(R2fuProviderId)", StringComparison.Ordinal)
                  && nativeDemand.Contains("HasExplicitSubscribeTransport(R2fuProviderId)", StringComparison.Ordinal)
                  && nativeDemand.Contains("FindProperty(", StringComparison.Ordinal)
                  && nativeDemand.Contains("PublishTransportIdsSerializedProperty", StringComparison.Ordinal)
                  && nativeDemand.Contains("SubscribeTransportIdSerializedProperty", StringComparison.Ordinal)
                  && nativeDemand.Contains("SerializedArrayContains(publishIds, R2fuProviderId)", StringComparison.Ordinal)
                  && nativeDemand.Contains("Resources.FindObjectsOfTypeAll<MonoBehaviour>()", StringComparison.Ordinal)
                  && requireRouter.Contains("GetRmwImplementationForCommunicationMode(", StringComparison.Ordinal)
                  && requireRouter.Contains("status.SelectedRuntime", StringComparison.Ordinal)
                  && requireRouter.Contains("communicationMode", StringComparison.Ordinal)
                  && requireRouter.Contains("Ros2ForUnityRuntimeSelection.ZenohRmwImplementation", StringComparison.Ordinal)
                  && requireRouter.Contains("IsZenohRouterProcessRunning()", StringComparison.Ordinal)
                  && processProbe.Contains("Process.GetProcesses()", StringComparison.Ordinal)
                  && guard.Contains("rmw_zenohd", StringComparison.Ordinal),
                "163-32F: Zenoh Play Mode guard reports a missing local router before entering Play Mode");
        }

        private static void LyricalZenohSessionDefaultsAreUnitySafe()
        {
            foreach (var relativePath in new[]
            {
                "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/share/rmw_zenoh_cpp/config/DEFAULT_RMW_ZENOH_SESSION_CONFIG.json5",
                "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/StreamingAssets/Ros2ForUnity/share/rmw_zenoh_cpp/config/DEFAULT_RMW_ZENOH_SESSION_CONFIG.json5",
            })
            {
                var config = ReadRepoText(relativePath);
                var adminspace = config.Substring(config.IndexOf("adminspace:", StringComparison.Ordinal));
                Check(config.Contains("exit_on_failure: false", StringComparison.Ordinal)
                      && config.Contains("max_message_size: 134217728", StringComparison.Ordinal)
                      && !config.Contains("max_message_size: 1073741824", StringComparison.Ordinal)
                      && adminspace.Contains("enabled: false", StringComparison.Ordinal)
                      && adminspace.Contains("read: false", StringComparison.Ordinal),
                    "163-32G-session: Lyrical Zenoh session defaults are non-fatal, bounded, and adminspace-off for " + relativePath);
            }
        }

        private static void LyricalBuilderAndValidatorRegenerateRuntimePatches()
        {
            var builder = ReadRepoText("Scripts/ros2forunity/windows/lyrical/build_r2fu_runtime_package.py");
            var validator = PhaseValidationSourceHelpers.ReadSplitPythonSource(
                "Scripts/ros2forunity/windows/lyrical/validate_r2fu_runtime_package.py");
            var patch = ExtractPythonFunction(builder, "patch_standalone_environment_isolation");

            Check(patch.Contains("old_check_signature", StringComparison.Ordinal)
                  && patch.Contains("private void CheckIntegrity(string ros2SourcedCodename)", StringComparison.Ordinal)
                  && patch.Contains("sourcedRosDistroBeforeStandalonePatch = GetROSVersionSourced()", StringComparison.Ordinal)
                  && patch.Contains("WarnIfStandaloneRosDistroOverride", StringComparison.Ordinal)
                  && patch.Contains("CheckIntegrity(standaloneBuild ? null : sourcedRosDistroBeforeStandalonePatch)", StringComparison.Ordinal)
                  && !patch.Contains("ROS2 version in standalone process environment does not match this runtime package", StringComparison.Ordinal),
                "163-32H-1: Lyrical builder regenerates standalone ROS_DISTRO override isolation");
            Check(validator.Contains("def check_package_path_patch", StringComparison.Ordinal)
                  && validator.Contains("PackageInfo.FindForAssetPath", StringComparison.Ordinal)
                  && validator.Contains("guarded_unity_editor_using", StringComparison.Ordinal),
                "163-32H-2: Lyrical validator checks PackageManager lookup guard around the lookup itself");
            Check(validator.Contains("def check_runtime_source_patches", StringComparison.Ordinal)
                  && validator.Contains("ROS2UnityComponent uses the RC executor and snapshot contract", StringComparison.Ordinal)
                  && validator.Contains("ROS2ForUnity uses RC lifecycle ownership", StringComparison.Ordinal)
                  && validator.Contains("SetStandaloneRmwImplementation", StringComparison.Ordinal),
                "163-32H-3: Lyrical validator requires standalone env isolation and no-reinit shutdown patches");
        }

        private static void LyricalValidationUsesRepoRootDiscovery()
        {
            var validation = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/R2fuLyricalRuntimePackageValidation.cs");

            Check(validation.Contains("Phase16Validation.FindRepoRoot()", StringComparison.Ordinal)
                  && !validation.Contains("AppContext.BaseDirectory, \"..\", \"..\", \"..\", \"..\"", StringComparison.Ordinal),
                "163-32I: Lyrical validation resolves paths from the repository root helper");
        }

        private static void PhaseWiringIsPresent()
        {
            var project = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(project.Contains("Phase163_32Validation.cs", StringComparison.Ordinal),
                "163-32J-1: runtime test project compiles Phase163_32Validation");
            Check(registry.Contains("--phase163-32", StringComparison.Ordinal)
                  && registry.Contains("Phase163_32Validation.Validate", StringComparison.Ordinal),
                "163-32J-2: validation registry exposes --phase163-32");
        }

        private static string ExtractPythonFunction(string source, string functionName)
        {
            var signature = source.IndexOf("def " + functionName + "(", StringComparison.Ordinal);
            if (signature < 0)
                return string.Empty;

            var next = source.IndexOf("\ndef ", signature + 1, StringComparison.Ordinal);
            return next < 0 ? source.Substring(signature) : source.Substring(signature, next - signature);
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
