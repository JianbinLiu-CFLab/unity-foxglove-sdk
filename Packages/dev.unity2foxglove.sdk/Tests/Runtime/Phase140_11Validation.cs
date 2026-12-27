// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Validates Phase 140-11 MCAP DataLoader and remote-file review fixes.

using System;
using System.IO;
using Unity.FoxgloveSDK.IO;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Review-driven validation for MCAP DataLoader and remote-file defects found
    /// in Phase 140-11.
    /// </summary>
    public static class Phase140_11Validation
    {
        private static int _passed;

        /// <summary>Runs all Phase 140-11 MCAP DataLoader and remote-file review checks.</summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 140-11: MCAP DataLoader and remote-file review fixes ===");
            _passed = 0;

            RangeWriterAvoidsFullMaterialization();
            RemoteHttpDisposeDoesNotWaitTwoSeconds();
            RemoteFileServerWarnsWhenCorsIsTokenless();
            DataLoaderStreamConstructorRejectsNullStream();
            RemoteHostDocumentsWindowsAclBoundary();
            DecodeRegistryResetsDiagnosticsForNoDomainReload();
            DecodeRegistryAvoidsDiscardedRawPayload();
            RemoteRangeCopyUsesPooledBuffer();
            RemoteManifestCachesSerializedBytes();
            DataLoaderUsesSharedEmptyArrays();
            NoMatchQueriesUseSharedEmptyResults();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 140-11: {_passed} checks passed.");
        }

        private static void RangeWriterAvoidsFullMaterialization()
        {
            // 140-11A-3 migrated to RuntimePhase140HTo14017CadenceMcapAndSensorContractsTests.
        }

        private static void RemoteHttpDisposeDoesNotWaitTwoSeconds()
        {
            // 140-11B-1 migrated to RuntimePhase140HTo14017CadenceMcapAndSensorContractsTests.
            // 140-11B-2 migrated to McapConformanceDataLoaderSessionAndSensorStructuralContractTests.DataLoaderAndRemoteHttpHardeningContractsHold.
        }

        private static void RemoteFileServerWarnsWhenCorsIsTokenless()
        {
            // 140-11C-2 migrated to McapConformanceDataLoaderSessionAndSensorStructuralContractTests.DataLoaderAndRemoteHttpHardeningContractsHold.
        }

        private static void DataLoaderStreamConstructorRejectsNullStream()
        {
            CheckThrowsArgumentNull(
                () => new McapDataLoader((Stream)null),
                "stream",
                "140-11D-1: DataLoader stream constructor rejects null with a clear parameter name");
        }

        private static void RemoteHostDocumentsWindowsAclBoundary()
        {
            // 140-11F-1 migrated to McapConformanceDataLoaderSessionAndSensorStructuralContractTests.DataLoaderAndRemoteHttpHardeningContractsHold.
        }

        private static void DecodeRegistryResetsDiagnosticsForNoDomainReload()
        {
            // 140-11G-1 and 140-11G-2 migrated to McapConformanceDataLoaderSessionAndSensorStructuralContractTests.DataLoaderAndRemoteHttpHardeningContractsHold.
        }

        private static void DecodeRegistryAvoidsDiscardedRawPayload()
        {
            // 140-11I-1 migrated to RuntimePhase140HTo14017CadenceMcapAndSensorContractsTests.
        }

        private static void RemoteRangeCopyUsesPooledBuffer()
        {
            // 140-11I-2 migrated to RuntimePhase140HTo14017CadenceMcapAndSensorContractsTests.
        }

        private static void RemoteManifestCachesSerializedBytes()
        {
            // 140-11I-3 migrated to RuntimePhase140HTo14017CadenceMcapAndSensorContractsTests and McapConformanceDataLoaderSessionAndSensorStructuralContractTests.
        }

        private static void DataLoaderUsesSharedEmptyArrays()
        {
            // 140-11I-4 migrated to McapConformanceDataLoaderSessionAndSensorStructuralContractTests.DataLoaderAndRemoteHttpHardeningContractsHold.
        }

        private static void NoMatchQueriesUseSharedEmptyResults()
        {
            // 140-11I-5 migrated to RuntimePhase140HTo14017CadenceMcapAndSensorContractsTests and McapConformanceDataLoaderSessionAndSensorStructuralContractTests.
        }

        private static void PhaseWiringIsPresent()
        {
            // 140-11H-1 and 140-11H-2 migrated to McapConformanceDataLoaderSessionAndSensorStructuralContractTests and RuntimePhase140HTo14017CadenceMcapAndSensorContractsTests.
        }

        private static void CheckThrowsArgumentNull(Action action, string expectedParamName, string label)
        {
            try
            {
                action();
                throw new InvalidOperationException(label + " failed: no exception was thrown.");
            }
            catch (ArgumentNullException ex)
            {
                Check(string.Equals(ex.ParamName, expectedParamName, StringComparison.Ordinal), label);
            }
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = FindRepoRoot();
            return File.ReadAllText(Path.Combine(root, relativePath));
        }

        private static string FindRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (Directory.Exists(Path.Combine(dir, ".git"))
                    || File.Exists(Path.Combine(dir, ".gitignore")))
                    return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }

            return Directory.GetCurrentDirectory();
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
            _passed++;
            Console.WriteLine("[PASS] " + message);
        }
    }
}
