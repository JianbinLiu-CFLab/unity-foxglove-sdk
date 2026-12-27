// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Validates Phase 140-13 protobuf builder and typed publisher review fixes.

using System;
using System.IO;
using Foxglove.Schemas;
using Unity.FoxgloveSDK.Schemas.PointCloud;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Review-driven validation for protobuf builders, typed publishers, and
    /// video/point-cloud sidecar hardening found in Phase 140-13.
    /// </summary>
    /// <remarks>
    /// Source-text checks here are architecture guards for lifecycle and allocation boundaries;
    /// executable video and ownership behavior is covered by the focused xUnit tests.
    /// </remarks>
    public static class Phase140_13Validation
    {
        private static int _passed;

        /// <summary>Runs all Phase 140-13 protobuf publisher review checks.</summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 140-13: protobuf builders and typed publisher review fixes ===");
            _passed = 0;

            DracoNullFrameReturnsFailure();
            DescriptorSubsetsKeepDeterministicOrder();
            LegacyVideoRenderTextureIsDestroyed();
            LegacyVideoPublisherIsObsolete();
            DeadJpegQueueMethodIsRemoved();
            LaserScanWrappedAnglesAreDocumented();
            PointCloudPackedDataAvoidsMemoryStreamCopy();
            LaserScanProtobufAvoidsListMaterialization();
            CameraCalibrationProtobufAvoidsListMaterialization();
            ProtobufDecoderFactoryCachesParsers();
            ImuBuilderComputesNestedMessageLengths();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 140-13: {_passed} checks passed.");
        }

        private static void DracoNullFrameReturnsFailure()
        {
            Check(!DracoPointCloudNativeEncoder.TryEncode(null, out var payload, out var error)
                  && payload == null
                  && !string.IsNullOrWhiteSpace(error),
                "140-13A-1: Draco native encoder reports null frames without throwing");
        }

        private static void DescriptorSubsetsKeepDeterministicOrder()
        {
            // 140-13B-1 migrated to RuntimePhase140HTo14017CadenceMcapAndSensorContractsTests.
        }

        private static void LegacyVideoRenderTextureIsDestroyed()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCompressedVideoCameraPublisher.cs");

            Check(CountOccurrences(source, "Destroy(_captureRT)") >= 2,
                "140-13C-1: legacy compressed video publisher destroys replaced and disabled RenderTextures");
        }

        private static void LegacyVideoPublisherIsObsolete()
        {
            // 140-13F-1 migrated to McapConformanceDataLoaderSessionAndSensorStructuralContractTests.ProtobufBuildersAndTypedPublisherContractsHold.
        }

        private static void DeadJpegQueueMethodIsRemoved()
        {
            // 140-13G-1 migrated to RuntimePhase140HTo14017CadenceMcapAndSensorContractsTests.
        }

        private static void LaserScanWrappedAnglesAreDocumented()
        {
            // 140-13H-1 migrated to McapConformanceDataLoaderSessionAndSensorStructuralContractTests.ProtobufBuildersAndTypedPublisherContractsHold.
        }

        private static void PointCloudPackedDataAvoidsMemoryStreamCopy()
        {
            // 140-13H-2 and 140-13H-2B migrated to RuntimePhase140HTo14017CadenceMcapAndSensorContractsTests and McapConformanceDataLoaderSessionAndSensorStructuralContractTests.
        }

        private static void LaserScanProtobufAvoidsListMaterialization()
        {
            // 140-13H-3 migrated to RuntimePhase140HTo14017CadenceMcapAndSensorContractsTests.
        }

        private static void CameraCalibrationProtobufAvoidsListMaterialization()
        {
            // 140-13H-4 migrated to RuntimePhase140HTo14017CadenceMcapAndSensorContractsTests.
        }

        private static void ProtobufDecoderFactoryCachesParsers()
        {
            // 140-13I-1 migrated to McapConformanceDataLoaderSessionAndSensorStructuralContractTests.ProtobufBuildersAndTypedPublisherContractsHold.
        }

        private static void ImuBuilderComputesNestedMessageLengths()
        {
            // 140-13J-1 migrated to RuntimePhase140HTo14017CadenceMcapAndSensorContractsTests.
        }

        private static void PhaseWiringIsPresent()
        {
            // 140-13K-1 and 140-13K-2 migrated to McapConformanceDataLoaderSessionAndSensorStructuralContractTests and RuntimePhase140HTo14017CadenceMcapAndSensorContractsTests.
        }

        private static int CountOccurrences(string text, string value)
        {
            var count = 0;
            var index = 0;
            while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += value.Length;
            }

            return count;
        }

        private static void Check(bool condition, string description)
        {
            if (!condition)
                throw new Exception("[FAIL] " + description);
            _passed++;
            Console.WriteLine("[PASS] " + description);
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = FindRepoRoot();
            return PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);
        }

        private static string FindRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (Directory.Exists(Path.Combine(dir, ".git"))
                    || File.Exists(Path.Combine(dir, ".git")))
                    return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }

            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
