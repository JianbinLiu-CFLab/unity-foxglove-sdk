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
            // 163-31A-1 and 163-31A-2 migrated to RuntimePhase16325To32EditorAndR2fuDistroContractsTests.
        }

        private static void RuntimeSelectionUsesPlatformSensitiveEmbeddedPackageComparison()
        {
        }

        private static void JazzyRuntimeCapturesSourcedDistroBeforeStandalonePatch()
        {
            // 163-31C-2 migrated to RuntimePhase16325To32EditorAndR2fuDistroContractsTests.
        }

        private static void JazzyRuntimeLifecycleLogsAvoidEditorStackTraceExtraction()
        {
            // 163-31C-3 migrated to RuntimePhase16325To32EditorAndR2fuDistroContractsTests.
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
            // 163-31H-2 migrated to RuntimePhase16325To32EditorAndR2fuDistroContractsTests.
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
