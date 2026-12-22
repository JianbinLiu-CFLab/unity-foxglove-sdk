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
            var rangeWriter = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Remote/RemoteMcapRangeWriter.cs");

            Check(!rangeWriter.Contains(".ToList()", StringComparison.Ordinal),
                "140-11A-3: range writer no longer materializes the entire requested range before applying the cap");
        }

        private static void RemoteHttpDisposeDoesNotWaitTwoSeconds()
        {
            var server = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Remote/RemoteMcapHttpServer.cs");

            Check(!server.Contains("TimeSpan.FromSeconds(2)", StringComparison.Ordinal),
                "140-11B-1: remote MCAP HTTP dispose no longer waits two seconds on shutdown");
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
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/DataLoader/McapDecodeRegistry.cs");
            var decode = PhaseValidationSourceHelpers.SourceMethod(registry, "public McapDecodedMessage Decode(");
            Check(!decode.Contains("Payload = McapDecodedPayload.Raw(raw.Data)", StringComparison.Ordinal),
                "140-11I-1: Decode does not allocate a raw payload before resolving the decoder");
        }

        private static void RemoteRangeCopyUsesPooledBuffer()
        {
            var router = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Remote/RemoteMcapHttpRouter.cs");
            var copy = PhaseValidationSourceHelpers.SourceMethodContaining(router, "CopyAndCloseAsync", "ArrayPool<byte>.Shared.Rent");
            Check(!copy.Contains("new byte[81920]", StringComparison.Ordinal),
                "140-11I-2: ranged HTTP copies reuse an ArrayPool buffer");
        }

        private static void RemoteManifestCachesSerializedBytes()
        {
            var router = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Remote/RemoteMcapHttpRouter.cs");
            // Positive 140-11I-3 checks migrated to McapConformanceDataLoaderSessionAndSensorStructuralContractTests.DataLoaderAndRemoteHttpHardeningContractsHold.
            Check(!router.Contains("RemoteMcapOfficialManifestSerializer.Serialize(manifest.Manifest)", StringComparison.Ordinal),
                "140-11I-3: HTTP manifest responses reuse serialized bytes from the data source cache");
        }

        private static void DataLoaderUsesSharedEmptyArrays()
        {
            // 140-11I-4 migrated to McapConformanceDataLoaderSessionAndSensorStructuralContractTests.DataLoaderAndRemoteHttpHardeningContractsHold.
        }

        private static void NoMatchQueriesUseSharedEmptyResults()
        {
            var loader = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs");
            // Positive 140-11I-5 check migrated to McapConformanceDataLoaderSessionAndSensorStructuralContractTests.DataLoaderAndRemoteHttpHardeningContractsHold.
            Check(!loader.Contains("return new List<McapDataLoaderMessage>();", StringComparison.Ordinal),
                "140-11I-5: no-match DataLoader queries return shared empty results");
        }

        private static void PhaseWiringIsPresent()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            // 140-11H-1 migrated to McapConformanceDataLoaderSessionAndSensorStructuralContractTests.DataLoaderAndRemoteHttpHardeningContractsHold.
            Check(registry.Contains("--phase140-11", StringComparison.Ordinal)
                  && registry.Contains("Phase140_11Validation.Validate", StringComparison.Ordinal),
                "140-11H-2: validation registry exposes --phase140-11");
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
