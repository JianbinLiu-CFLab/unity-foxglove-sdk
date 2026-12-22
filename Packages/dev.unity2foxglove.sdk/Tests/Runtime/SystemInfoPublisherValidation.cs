// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 145 validation for the structured System Info publisher.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    public static class SystemInfoPublisherValidation
    {
        private const string PublisherPath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxgloveSystemInfoPublisher.cs";
        private const string SchemaRegistryPath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Registry/FoxgloveSchemaDefinitions.cs";
        private const string RegistryPath =
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs";

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 145: System Info Publisher ===");
            var checks = new CheckCounter();

            PublisherComponentUsesExistingPublisherArchitecture(checks);
            PublisherAdvertisesStructuredJsonTelemetry(checks);
            PublisherClampsMinimumInterval(checks);
            SchemaRegistryContainsSystemInfoSchema(checks);
            ValidationRegistryWiresPhase145(checks);

            Console.WriteLine($"Phase 145: {checks.Passed} checks passed.");
        }

        private static void PublisherComponentUsesExistingPublisherArchitecture(CheckCounter checks)
        {
            var source = ReadRepoText(PublisherPath, checks);

            // 145A-1..4 and 145A-6 migrated to ReplaySchemaSidecarAndSystemInfoStructuralContractTests.SystemInfoPublisherAndSchemaContractsHold.
            checks.Check(!source.Contains("SupportsRos2Encoding", StringComparison.Ordinal)
                  && !source.Contains("Ros2", StringComparison.Ordinal)
                  && !source.Contains("ROS2", StringComparison.Ordinal),
                "145A-5: publisher carries no ROS-specific capability or authority");
        }

        private static void PublisherAdvertisesStructuredJsonTelemetry(CheckCounter checks)
        {
            var source = ReadRepoText(PublisherPath, checks);

            // 145B-1 and field checks migrated to ReplaySchemaSidecarAndSystemInfoStructuralContractTests.SystemInfoPublisherAndSchemaContractsHold.
            checks.Check(!source.Contains("foxglove.Log", StringComparison.Ordinal),
                "145B-2: publisher does not misuse foxglove.Log for structured metrics");
        }

        private static void PublisherClampsMinimumInterval(CheckCounter checks)
        {
            // 145C-1..3 migrated to ReplaySchemaSidecarAndSystemInfoStructuralContractTests.SystemInfoPublisherAndSchemaContractsHold.
        }

        private static void SchemaRegistryContainsSystemInfoSchema(CheckCounter checks)
        {
            // 145D-1..3 migrated to ReplaySchemaSidecarAndSystemInfoStructuralContractTests.SystemInfoPublisherAndSchemaContractsHold.
        }

        private static void ValidationRegistryWiresPhase145(CheckCounter checks)
        {
            var source = ReadRepoText(RegistryPath, checks);

            checks.Check(source.Contains("Ci(\"--phase145\", \"Phase 145: validation for the structured System Info publisher\", SystemInfoPublisherValidation.Validate", StringComparison.Ordinal),
                "145E-1: validation registry wires --phase145 to SystemInfoPublisherValidation");
        }

        private static string ReadRepoText(string relativePath, CheckCounter checks)
        {
            var path = RepoPath(relativePath);
            checks.Check(File.Exists(path), $"145-file: {relativePath} exists");
            return File.ReadAllText(path);
        }

        private static string RepoPath(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot()
                ?? throw new InvalidOperationException("Could not find repository root from " + AppContext.BaseDirectory);
            return Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private sealed class CheckCounter
        {
            public int Passed { get; private set; }

            public void Check(bool condition, string message)
            {
                if (!condition)
                    throw new Exception("[FAIL] " + message);
                Passed++;
                Console.WriteLine("[PASS] " + message);
            }
        }
    }
}
