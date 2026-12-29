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

    private static int MainCore(string[] args)
    {
        var argList = args.ToList();
        var argSet = new HashSet<string>(argList, StringComparer.Ordinal);

        if (argList.Count(argument => string.Equals(argument, "--local-evidence", StringComparison.Ordinal)) > 1)
        {
            Console.Error.WriteLine("--local-evidence may be supplied only once.");
            return 1;
        }

        if (argSet.Contains("--serve"))
        {
            string invalidServeArgument = null;
            if (argList.Count(argument => argument == "--port") > 1)
            {
                Console.Error.WriteLine("--port may be supplied only once.");
                return 1;
            }
            for (var index = 0; index < argList.Count; index++)
            {
                var argument = argList[index];
                var allowed = argument == "--serve" || argument == "--demo" || argument == "--demo3d";
                if (argument == "--port")
                    allowed = index + 1 < argList.Count && int.TryParse(argList[index + 1], out _);
                else if (index > 0 && argList[index - 1] == "--port")
                    allowed = int.TryParse(argument, out _);
                if (!allowed)
                {
                    invalidServeArgument = argument;
                    break;
                }
            }
            if (invalidServeArgument != null)
            {
                Console.Error.WriteLine("--serve cannot be combined with " + invalidServeArgument + ".");
                return 1;
            }

            int port = 8765;
            var portIdx = argList.IndexOf("--port");
            if (portIdx >= 0 && portIdx + 1 >= argList.Count)
            {
                Console.Error.WriteLine("--port requires an integer.");
                return 1;
            }
            if (portIdx >= 0)
            {
                if (!int.TryParse(argList[portIdx + 1], out port))
                {
                    Console.Error.WriteLine("--port must be an integer.");
                    return 1;
                }
            }

            var demo = argSet.Contains("--demo");
            var demo3d = argSet.Contains("--demo3d");
            if (demo && demo3d)
            {
                Console.Error.WriteLine("--demo and --demo3d cannot be used together.");
                return 1;
            }

            if (IsCiEnvironment())
            {
                Console.Error.WriteLine("--serve is manual-only and is disabled when CI-like environment variables are set.");
                return 1;
            }

            return RunServer(port, demo, demo3d);
        }

        if (argSet.Contains("--demo") || argSet.Contains("--demo3d"))
        {
            Console.Error.WriteLine("--demo and --demo3d require --serve.");
            return 1;
        }

        if (argSet.Contains("--all-ci-safe"))
        {
            if (argList.Count != 1)
            {
                Console.Error.WriteLine("--all-ci-safe cannot be combined with other validation options.");
                return 1;
            }

            return RunAllCiSafeValidations();
        }

        if (TryRunRegisteredValidation(argList, argSet, out var registeredValidationExitCode))
            return registeredValidationExitCode;

        var unknownFlag = argList.FirstOrDefault(IsUnknownDefaultFlag);
        if (unknownFlag != null)
        {
            Console.Error.WriteLine("Unknown validation flag: " + unknownFlag);
            return 1;
        }

        return RunTests(argSet.Contains("--local-evidence"));
    }

    private static bool TryRunRegisteredValidation(List<string> argList, IReadOnlyCollection<string> argSet, out int exitCode)
    {
        if (argSet.Contains("--list-validations"))
        {
            if (argList.Count != 1 || !string.Equals(argList[0], "--list-validations", StringComparison.Ordinal))
            {
                Console.Error.WriteLine("--list-validations cannot be combined with other arguments.");
                exitCode = 1;
                return true;
            }

            foreach (var validation in PhaseValidationRegistry.All)
            {
                var flags = string.Join(", ", validation.AllFlags());
                if (string.IsNullOrEmpty(flags))
                    flags = "(default only)";
                Console.WriteLine(
                    $"{flags} [{validation.Category}] {ValidationEvidenceFormatter.Format(validation.Evidence)} {validation.Name}");
            }
            foreach (var tool in LegacyToolFlags)
                Console.WriteLine($"{tool.Flag} [{tool.Category}] {tool.Name}");

            exitCode = 0;
            return true;
        }

        var selected = PhaseValidationRegistry.FindAll(argList).ToList();
        if (selected.Count == 0)
        {
            exitCode = 0;
            return false;
        }

        if (selected.Count > 1)
        {
            Console.Error.WriteLine(
                "Multiple validation flags matched: " +
                string.Join(", ", selected.Select(item => item.Name + " (" + string.Join("/", item.AllFlags()) + ")")));
            exitCode = 1;
            return true;
        }

        // A registered selector authenticates the complete argv. Reject
        // unknown/positional tokens and duplicate aliases before invoking any
        // validation delegate; otherwise FindAll could silently drop intent.
        var acceptedFlags = new HashSet<string>(selected[0].AllFlags(), StringComparer.Ordinal)
        {
            "--local-evidence"
        };
        var suppliedFlags = argList.Where(argument => argument.StartsWith("--", StringComparison.Ordinal)).ToList();
        var invalidToken = argList.FirstOrDefault(argument => !acceptedFlags.Contains(argument));
        if (invalidToken != null)
        {
            Console.Error.WriteLine("Unexpected validation argument: " + invalidToken);
            exitCode = 1;
            return true;
        }

        var selectorOccurrences = suppliedFlags.Count(argument => acceptedFlags.Contains(argument) && argument != "--local-evidence");
        if (selectorOccurrences != 1)
        {
            Console.Error.WriteLine("Validation selector must be supplied exactly once.");
            exitCode = 1;
            return true;
        }

        exitCode = RunValidation(selected[0]);
        return true;
    }

    private static bool IsUnknownDefaultFlag(string arg)
    {
        return arg.StartsWith("--", StringComparison.Ordinal)
            && !string.Equals(arg, "--local-evidence", StringComparison.Ordinal)
            && !string.Equals(arg, "--all-ci-safe", StringComparison.Ordinal);
    }

    private static bool IsCiEnvironment()
    {
        foreach (var name in new[] { "CI", "GITHUB_ACTIONS", "TF_BUILD", "BUILD_BUILDID" })
        {
            var value = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrWhiteSpace(value)
                && !string.Equals(value, "false", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(value, "0", StringComparison.Ordinal))
                return true;
        }

        return false;
    }
}
