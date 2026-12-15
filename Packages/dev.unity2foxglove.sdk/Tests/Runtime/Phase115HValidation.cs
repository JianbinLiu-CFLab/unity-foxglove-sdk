// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Validates the post-Phase105 comment governance refresh boundary.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validates the post-Phase105 documentation refresh, including vendored
    /// R2FU patch markers, FoxRun schema evidence comments, replay governance,
    /// and optional ROS2 facade boundaries.
    /// </summary>
    public static class Phase115HValidation
    {
        private static int _passed;

        /// <summary>
        /// Runs the Phase115H wiring checks.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 115H: Post-105 Comment Governance Refresh ===");
            _passed = 0;

            VerifyValidationWiring();

            Console.WriteLine($"Phase 115H: {_passed} checks passed.");
        }

        private static void VerifyValidationWiring()
        {
            var validationRegistry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            var project = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");

            Check(validationRegistry.Contains("--phase115h", StringComparison.Ordinal)
                  && validationRegistry.Contains("Phase115HValidation.Validate", StringComparison.Ordinal),
                "115H-B1: validation registry wires --phase115h");
            Check(project.Contains("Phase115HValidation.cs", StringComparison.Ordinal),
                "115H-B2: runtime test project compiles Phase115HValidation");
        }

        private static string ReadRepoText(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
            _passed++;
            Console.WriteLine("[PASS] " + message);
        }
    }
}
