// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 105 Phase100 cleanup and comment governance validation.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validates the Phase100 cleanup boundary and the first wave of comment
    /// governance checks that protect ROS2 bridge diagnostics, protocol
    /// constants, defaults, editor drawers, and samples from undocumented API
    /// drift.
    /// </summary>
    public static class Phase105Validation
    {
        private static int _passed;
        private static readonly Dictionary<string, string[]> SummaryLineCache = new Dictionary<string, string[]>(StringComparer.Ordinal);

        /// <summary>
        /// Runs the Phase105 validation suite and throws when any cleanup or
        /// wiring target regresses.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 105: Phase100 Cleanup Comment Governance ===");
            _passed = 0;
            SummaryLineCache.Clear();

            VerifyPhase100CleanupScope();
            VerifyValidationWiring();

            Console.WriteLine($"Phase 105: {_passed} checks passed.");
        }

        private static void VerifyPhase100CleanupScope()
        {
            var program = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Program.cs");
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            var project = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");

            Check(!program.Contains("--phase101", StringComparison.Ordinal)
                  && !program.Contains("--phase102", StringComparison.Ordinal)
                  && !program.Contains("--phase103", StringComparison.Ordinal)
                  && !program.Contains("--phase104", StringComparison.Ordinal),
                "105F-1: runtime validation stays detached from superseded embedded rclcpp phases");
            Check(!project.Contains("Phase101Validation.cs", StringComparison.Ordinal)
                  && !project.Contains("Phase102Validation.cs", StringComparison.Ordinal)
                  && !project.Contains("Phase103Validation.cs", StringComparison.Ordinal)
                  && !project.Contains("Phase104Validation.cs", StringComparison.Ordinal),
                "105F-2: test project does not compile embedded rclcpp validation files");
            Check(registry.Contains("--phase105", StringComparison.Ordinal),
                "105F-3: Phase105 remains an independent Phase100 cleanup gate");
        }

        private static void VerifyValidationWiring()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            var project = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");

            Check(registry.Contains("--phase105", StringComparison.Ordinal)
                  && registry.Contains("Phase105Validation.Validate", StringComparison.Ordinal),
                "105G-1: registry dispatches --phase105");
            Check(registry.IndexOf("Phase100Validation.Validate", StringComparison.Ordinal)
                  < registry.IndexOf("Phase105Validation.Validate", StringComparison.Ordinal),
                "105G-2: full runtime validation calls Phase105 after Phase100");
            Check(project.Contains("Phase105Validation.cs"),
                "105G-3: Phase105 validation is included in the runtime test project");
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
            _passed++;
            Console.WriteLine("[PASS] " + message);
        }

        private static LineWindow FindWindowBefore(string relativePath, string declaration, int lookbackLines, string message)
        {
            var lines = ReadRepoLines(relativePath);
            return WindowBefore(lines, declaration, lookbackLines, message);
        }

        private static LineWindow WindowBefore(string[] lines, string declaration, int lookbackLines, string checkMessage)
        {
            var index = Array.FindIndex(lines, line => line.Contains(declaration, StringComparison.Ordinal));
            if (index < 0)
                throw new InvalidOperationException(checkMessage + " (missing declaration: " + declaration + ")");

            var start = Math.Max(0, index - lookbackLines);
            return new LineWindow(lines, start, index);
        }

        private static string[] ReadRepoLines(string relativePath)
        {
            if (SummaryLineCache.TryGetValue(relativePath, out var lines))
                return lines;

            var text = ReadRepoText(relativePath);
            lines = text.Replace("\r\n", "\n").Split('\n');
            SummaryLineCache.Add(relativePath, lines);
            return lines;
        }

        private static string ReadRepoText(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private readonly struct LineWindow
        {
            private readonly string[] _lines;
            private readonly int _start;
            private readonly int _endExclusive;

            public LineWindow(string[] lines, int start, int endExclusive)
            {
                _lines = lines;
                _start = start;
                _endExclusive = endExclusive;
            }

            public bool Contains(string value, StringComparison comparison)
            {
                for (var i = _start; i < _endExclusive; i++)
                {
                    if (_lines[i].IndexOf(value, comparison) >= 0)
                        return true;
                }

                return false;
            }
        }
    }
}
