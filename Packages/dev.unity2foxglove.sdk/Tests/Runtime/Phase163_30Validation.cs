// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-30 validation for Humble runtime import and FastRTPS package path hardening.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_30Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-30: Humble Runtime Import and FastRTPS Package Path ===");
            _passed = 0;

            HumbleRuntimeLifecycleLogsAvoidEditorStackTraceExtraction();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 163-30: {_passed} checks passed.");
        }

        private static void HumbleRuntimeLifecycleLogsAvoidEditorStackTraceExtraction()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.ros2forunity.runtime.humble.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");

            Check(!source.Contains("StackTrace", StringComparison.Ordinal),
                "163-30A-3: Humble runtime lifecycle logs avoid Editor stack trace extraction");
        }

        private static void PhaseWiringIsPresent()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(registry.Contains("--phase163-30", StringComparison.Ordinal)
                  && registry.Contains("Phase163_30Validation.Validate", StringComparison.Ordinal),
                "163-30G-2: validation registry exposes --phase163-30");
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
        {
            var path = Path.Combine(Phase16Validation.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            return relativePath.EndsWith(".py", StringComparison.Ordinal)
                ? PhaseValidationSourceHelpers.ReadSplitPythonSourcePath(path)
                : PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);

            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
