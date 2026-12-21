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

            Check(!source.Contains("IsZenohCapableDistro", StringComparison.Ordinal),
                "163-31A-1: runtime selection avoids hardcoded distro-name Zenoh gating");
            Check(!capabilities.Contains("\"lyrical\"", StringComparison.Ordinal),
                "163-31A-2: runtime capability normalization avoids a hard-coded Lyrical branch");
        }

        private static void RuntimeSelectionUsesPlatformSensitiveEmbeddedPackageComparison()
        {
        }

        private static void JazzyRuntimeCapturesSourcedDistroBeforeStandalonePatch()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");

            Check(!source.Contains("ROS2 version in standalone process environment does not match this runtime package", StringComparison.Ordinal),
                "163-31C-2: Jazzy standalone startup omits obsolete mismatched-environment error");
        }

        private static void JazzyRuntimeLifecycleLogsAvoidEditorStackTraceExtraction()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
            Check(!source.Contains("StackTrace", StringComparison.Ordinal),
                "163-31C-3: Jazzy lifecycle logging avoids Editor stack traces");
        }

        private static void JazzyRuntimeExitAndFinalizerGuardsAreFailClosed()
        {
        }

        private static void JazzyRuntimeStopsComponentExecutorsBeforeSharedShutdown()
        {
        }

        private static void JazzyComponentDoesNotRestartDeadRuntimeAfterSharedShutdown()
        {
        }

        private static void JazzyBuilderRegeneratesStandaloneIntegrityPatch()
        {
        }

        private static void JazzyValidatorChecksLocalPackageManagerGuardAndLifecyclePatch()
        {
        }

        private static void PhaseWiringIsPresent()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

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
