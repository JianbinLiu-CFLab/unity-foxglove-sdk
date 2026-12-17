// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-31 validation for Jazzy runtime refresh and package path hardening.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_31Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-31: Jazzy Runtime Refresh Package Path ===");
            _passed = 0;

            RuntimeSelectionKeepsJazzyFastDdsOnly();
            RuntimeSelectionUsesPlatformSensitiveEmbeddedPackageComparison();
            JazzyRuntimeCapturesSourcedDistroBeforeStandalonePatch();
            JazzyRuntimeLifecycleLogsAvoidEditorStackTraceExtraction();
            JazzyRuntimeExitAndFinalizerGuardsAreFailClosed();
            JazzyRuntimeStopsComponentExecutorsBeforeSharedShutdown();
            JazzyComponentDoesNotRestartDeadRuntimeAfterSharedShutdown();
            JazzyBuilderRegeneratesStandaloneIntegrityPatch();
            JazzyValidatorChecksLocalPackageManagerGuardAndLifecyclePatch();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 163-31: {_passed} checks passed.");
        }

        private static void RuntimeSelectionKeepsJazzyFastDdsOnly()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs");
            var capabilities = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeCapabilityModel.cs");

            Check(source.Contains("Ros2ForUnityRuntimeCapabilityParser.Parse", StringComparison.Ordinal)
                  && source.Contains("capabilities.SupportsZenoh", StringComparison.Ordinal)
                  && !source.Contains("IsZenohCapableDistro", StringComparison.Ordinal),
                "163-31A-1: runtime selection derives Zenoh availability from manifest capability data, not distro identity");
            Check(!capabilities.Contains("\"lyrical\"", StringComparison.Ordinal),
                "163-31A-2: runtime capability normalization avoids a hard-coded Lyrical branch");
        }

        private static void RuntimeSelectionUsesPlatformSensitiveEmbeddedPackageComparison()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs");

            Check(source.Contains("Application.platform == RuntimePlatform.WindowsEditor", StringComparison.Ordinal)
                  && source.Contains("StringComparison.OrdinalIgnoreCase", StringComparison.Ordinal)
                  && source.Contains(": StringComparison.Ordinal;", StringComparison.Ordinal),
                "163-31B: embedded package detection only uses case-insensitive paths on Windows Editor");
        }

        private static void JazzyRuntimeCapturesSourcedDistroBeforeStandalonePatch()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
            var constructor = ExtractMethod(source, "ROS2ForUnity");
            var checkIntegrity = ExtractMethod(source, "CheckIntegrity");

            Check(source.Contains("public void CheckIntegrity()", StringComparison.Ordinal)
                  && checkIntegrity.Contains("GetROSVersionSourced()", StringComparison.Ordinal)
                  && checkIntegrity.Contains("GetMetadataValue", StringComparison.Ordinal)
                  && source.Contains("private static void FailIntegrity", StringComparison.Ordinal),
                "163-31C-1: Jazzy runtime checks metadata consistency and fails closed on integrity mismatches");
            Check(constructor.IndexOf("CheckROSSupport(currentRos2Version);", StringComparison.Ordinal)
                     < constructor.IndexOf("CheckIntegrity();", StringComparison.Ordinal)
                  && constructor.IndexOf("CheckIntegrity();", StringComparison.Ordinal)
                     < constructor.IndexOf("SetStandaloneRosDistro(currentRos2Version);", StringComparison.Ordinal)
                  && constructor.IndexOf("SetStandalonePrefixPath();", StringComparison.Ordinal)
                     < constructor.IndexOf("SetStandaloneRmwImplementation();", StringComparison.Ordinal)
                  && !source.Contains("ROS2 version in standalone process environment does not match this runtime package", StringComparison.Ordinal),
                "163-31C-2: Jazzy standalone startup validates metadata before owning native environment setup");
        }

        private static void JazzyRuntimeLifecycleLogsAvoidEditorStackTraceExtraction()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
            var constructor = ExtractMethod(source, "ROS2ForUnity");
            Check(constructor.Contains("Debug.Log(\"ROS2 version: ", StringComparison.Ordinal)
                  && !source.Contains("StackTrace", StringComparison.Ordinal),
                "163-31C-3: Jazzy lifecycle logging uses bounded native shutdown without Editor stack traces");
        }

        private static void JazzyRuntimeExitAndFinalizerGuardsAreFailClosed()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
            var component = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/ROS2UnityComponent.cs");
            var core = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/ROS2UnityCore.cs");
            var checkSupport = ExtractMethod(source, "CheckROSSupport");

            Check(checkSupport.Contains("Application.Quit(ROS_NOT_SOURCED_ERROR_CODE);", StringComparison.Ordinal)
                  && checkSupport.Contains("throw new System.InvalidOperationException(errMessage);", StringComparison.Ordinal)
                  && checkSupport.Contains("Application.Quit(ROS_BAD_VERSION_CODE);", StringComparison.Ordinal)
                  && checkSupport.Contains("throw new System.NotSupportedException(errMessage);", StringComparison.Ordinal),
                "173-024F: Jazzy standalone ROS support failures stop the constructor after Application.Quit");
            Check(source.Contains("String.IsNullOrEmpty(Environment.GetEnvironmentVariable(\"RMW_IMPLEMENTATION\"))", StringComparison.Ordinal),
                "173-024G: Jazzy standalone RMW setup preserves a caller-selected implementation");
            Check(source.Contains("internal static void PrewarmUnityMainThreadPaths()", StringComparison.Ordinal)
                  && component.Contains("void Awake()", StringComparison.Ordinal)
                  && component.Contains("ROS2ForUnity.PrewarmUnityMainThreadPaths();", StringComparison.Ordinal)
                  && core.Contains("ROS2ForUnity.PrewarmUnityMainThreadPaths();", StringComparison.Ordinal),
                "173-024I: Jazzy Unity path Lazy values are prewarmed from component/core startup");
        }

        private static void JazzyRuntimeStopsComponentExecutorsBeforeSharedShutdown()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
            var completeShutdown = ExtractMethod(source, "CompleteShutdownShared");
            Check(completeShutdown.Contains("ROS2UnityComponent.StopAllExecutorsForRosShutdown();", StringComparison.Ordinal)
                  && completeShutdown.Contains("CompleteNativeShutdownLocked();", StringComparison.Ordinal)
                  && source.Contains("Ros2cs.TryShutdown(out error)", StringComparison.Ordinal),
                "163-31D: Jazzy runtime stops component executors before retryable native shutdown");
        }

        private static void JazzyComponentDoesNotRestartDeadRuntimeAfterSharedShutdown()
        {
            var component = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/ROS2UnityComponent.cs");
            var lazyConstruct = ExtractMethod(component, "LazyConstruct");
            var startExecutor = ExtractMethod(component, "StartExecutor");
            var markRuntimeShutdown = ExtractMethod(component, "MarkRuntimeShutdown");

            Check(component.Contains("private static readonly HashSet<ROS2UnityComponent> instances", StringComparison.Ordinal)
                  && component.Contains("StopForRosShutdown()", StringComparison.Ordinal)
                  && component.Contains("DisposeNodes()", StringComparison.Ordinal)
                  && component.Contains("instances.Remove(this);", StringComparison.Ordinal),
                "163-31E-1: Jazzy components register for shared runtime shutdown and unregister on detach");
            Check(component.Contains("runtimeShutdownRequested", StringComparison.Ordinal)
                  && lazyConstruct.Contains("runtimeShutdownRequested", StringComparison.Ordinal)
                  && lazyConstruct.Contains("throw new ObjectDisposedException", StringComparison.Ordinal)
                  && startExecutor.Contains("runtimeShutdownRequested", StringComparison.Ordinal)
                  && startExecutor.Contains("ros2forUnity == null", StringComparison.Ordinal)
                  && markRuntimeShutdown.Contains("ros2forUnity = null;", StringComparison.Ordinal),
                "163-31E-2: Jazzy executor does not restart against a dead ROS2ForUnity instance");
        }

        private static void JazzyBuilderRegeneratesStandaloneIntegrityPatch()
        {
            var builder = ReadRepoText("Scripts/ros2forunity/windows/jazzy/build_r2fu_runtime_package.py");
            Check(builder.Contains("_load_source_sections", StringComparison.Ordinal)
                  && builder.Contains("section_dir = Path(__file__).with_name(\"Decomposed\")", StringComparison.Ordinal)
                  && builder.Contains("PACKAGE_PATH_BLOCK", StringComparison.Ordinal)
                  && builder.Contains("LOCAL_PATCH_OVERLAY_FILES: set[str] = set()", StringComparison.Ordinal)
                  && builder.Contains("sections.manifest", StringComparison.Ordinal),
                "163-31F: Jazzy runtime builder preserves RC lifecycle code and applies only package-path patches");
        }

        private static void JazzyValidatorChecksLocalPackageManagerGuardAndLifecyclePatch()
        {
            var validator = ReadRepoText("Scripts/ros2forunity/windows/jazzy/validate_r2fu_runtime_package.py");

            Check(validator.Contains("RUNTIME_ROOT / \"Scripts\" / \"ROS2UnityCore.cs\"", StringComparison.Ordinal),
                "163-31G-1: Jazzy validator reports ROS2UnityCore.cs as an explicit required file");
            Check(validator.Contains("def check_package_path_patch", StringComparison.Ordinal)
                  && validator.Contains("PackageInfo.FindForAssetPath", StringComparison.Ordinal)
                  && validator.Contains("unity_editor_using_is_guarded", StringComparison.Ordinal),
                "163-31G-2: Jazzy validator checks the PackageManager guard around the lookup itself");
            Check(validator.Contains("def check_runtime_source_patches", StringComparison.Ordinal)
                  && validator.Contains("ROS2UnityComponent uses the RC executor and snapshot contract", StringComparison.Ordinal)
                  && validator.Contains("ROS2ForUnity uses RC lifecycle ownership", StringComparison.Ordinal)
                  && validator.Contains("SetStandaloneRmwImplementation", StringComparison.Ordinal),
                "163-31G-3: Jazzy validator requires standalone env isolation and shared-shutdown lifecycle patches");
        }

        private static void PhaseWiringIsPresent()
        {
            var project = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(project.Contains("Phase163_31Validation.cs", StringComparison.Ordinal),
                "163-31H-1: runtime test project compiles Phase163_31Validation");
            Check(registry.Contains("--phase163-31", StringComparison.Ordinal)
                  && registry.Contains("Phase163_31Validation.Validate", StringComparison.Ordinal),
                "163-31H-2: validation registry exposes --phase163-31");
        }

        private static string ExtractMethod(string source, string methodName)
        {
            var symbolSets = new[]
            {
                new[] { "UNITY_STANDALONE_WIN", "UNITY_5_3_OR_NEWER", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
                new[] { "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY_5_3_OR_NEWER", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" },
                Array.Empty<string>(),
            };
            foreach (var symbols in symbolSets)
            {
                var root = CSharpSyntaxTree.ParseText(source, CSharpParseOptions.Default.WithPreprocessorSymbols(symbols))
                    .GetRoot();
                var member = root.DescendantNodes()
                    .OfType<BaseMethodDeclarationSyntax>()
                    .FirstOrDefault(m =>
                        (m is MethodDeclarationSyntax method && string.Equals(method.Identifier.ValueText, methodName, StringComparison.Ordinal))
                        || (m is ConstructorDeclarationSyntax ctor && string.Equals(ctor.Identifier.ValueText, methodName, StringComparison.Ordinal)));
                if (member != null)
                    return member.Body?.ToString() ?? member.ExpressionBody?.ToString() ?? string.Empty;
            }

            return string.Empty;
        }

        private static string ExtractPythonFunction(string source, string functionName)
        {
            var lines = source.Replace("\r\n", "\n").Split('\n');
            var prefix = "def " + functionName + "(";
            var startLine = -1;
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].StartsWith(prefix, StringComparison.Ordinal))
                {
                    startLine = i;
                    break;
                }
            }

            if (startLine < 0)
                return string.Empty;

            var endLine = lines.Length;
            for (var i = startLine + 1; i < lines.Length; i++)
            {
                if (lines[i].StartsWith("def ", StringComparison.Ordinal))
                {
                    endLine = i;
                    break;
                }
            }

            return string.Join("\n", lines.Skip(startLine).Take(endLine - startLine));
        }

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
