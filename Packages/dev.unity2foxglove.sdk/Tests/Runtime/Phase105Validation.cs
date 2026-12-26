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
            // 105F-1..3 migrated to RuntimeCiWorkflowAndPhase100To118ContractsTests.
        }

        private static void VerifyValidationWiring()
        {
            // 105G-1..3 migrated to RuntimeCiWorkflowAndPhase100To118ContractsTests and RuntimeValidationSurfaceAndRegistryWiringContractsTests.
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
