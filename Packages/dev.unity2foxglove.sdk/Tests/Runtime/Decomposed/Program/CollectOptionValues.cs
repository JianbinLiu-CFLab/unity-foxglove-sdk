// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Test runner entry point - discovers and executes all Phase validation tests.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Tests;

/// <summary>Console entry point for runtime validation and manual smoke servers.</summary>
partial class Program
{

    /// <summary>
    /// Runs all Phase validation classes sequentially and returns 0 only when
    /// every selected validation succeeds. Every validation is executed so a
    /// failure cannot hide the remaining default-lane results.
    /// </summary>

    internal static List<string> CollectValidationFailures(
        IEnumerable<(string Name, Func<int> Run)> validations)
    {
        if (validations == null)
            throw new ArgumentNullException(nameof(validations));

        var failures = new List<string>();
        foreach (var validation in validations)
        {
            if (validation.Run() != 0)
                failures.Add(validation.Name);
        }

        return failures;
    }

    /// <summary>
    /// Runs every registry entry classified as CI-safe and collects all
    /// failures before returning. The fast default sweep intentionally omits
    /// some expensive or historical selectors; this explicit gate makes that
    /// coverage visible and prevents the first failure from hiding later ones.
    /// </summary>

    private static int RunAllCiSafeValidations()
    {
        var validations = PhaseValidationRegistry.CiSafeValidations().ToList();
        var failures = new List<string>();

        Console.WriteLine("=== FoxgloveSDK all CI-safe validation registry ===\n");
        foreach (var validation in validations)
        {
            if (RunValidation(validation) != 0)
                failures.Add(validation.Name);
        }

        Console.WriteLine(
            $"\nCI-safe registry coverage: passed={validations.Count - failures.Count} failed={failures.Count} total={validations.Count}");
        if (failures.Count == 0)
        {
            Console.WriteLine("All CI-safe validations passed.");
            return 0;
        }

        Console.Error.WriteLine("Failed CI-safe validations: " + string.Join("; ", failures));
        return 1;
    }

    /// <summary>Runs the manual Phase139B loopback server used by browser and Python acceptance probes.</summary>
    private static string ValueAfter(List<string> args, string flag)
    {
        var idx = args.IndexOf(flag);
        return idx >= 0 && idx + 1 < args.Count
            ? args[idx + 1]
            : null;
    }

    /// <summary>
    /// Starts a long-running Foxglove WebSocket server for manual
    /// testing. <c>demo</c> publishes a heartbeat; <c>demo3d</c>
    /// publishes FrameTransform and SceneUpdate.
    /// </summary>
}
