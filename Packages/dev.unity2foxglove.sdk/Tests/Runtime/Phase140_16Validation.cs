// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 140-16 regression coverage for point-cloud, LaserScan, and Draco review fixes.

using System;
using System.Collections.Generic;
using System.IO;
using Foxglove.Schemas;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase140_16Validation.
    /// </summary>
    public static class Phase140_16Validation
    {
        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 140-16: PointCloud, LaserScan, and Draco Paths ===");
            _passed = 0;

            NativeDracoNullFrameContractRemainsGraceful();
            DracoSidecarNullFrameContractIsGraceful();
            LaserScanJsonBuilderOwnsReturnedLists();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 140-16: {_passed} checks passed.");
        }

        private static void NativeDracoNullFrameContractRemainsGraceful()
        {
            Check(!DracoPointCloudNativeEncoder.TryEncode(null, out var payload, out var error)
                  && payload == null
                  && !string.IsNullOrWhiteSpace(error),
                "140-16A-1: native Draco TryEncode(null) returns false with an error instead of throwing");
        }

        private static void DracoSidecarNullFrameContractIsGraceful()
        {
            using (var sidecar = new DracoPointCloudEncoderSidecar())
            {
                Check(!sidecar.TryEncode(null, 1000, out var payload)
                      && payload == null
                      && !string.IsNullOrWhiteSpace(sidecar.LastError),
                    "140-16B-1: Draco helper sidecar TryEncode(null) returns false with an error instead of throwing");
            }
        }

        private static void LaserScanJsonBuilderOwnsReturnedLists()
        {
            var ranges = new List<double> { 1.0, 2.0 };
            var intensities = new List<double> { 0.1, 0.2 };
            var message = LaserScanMessageBuilder.CreateJson(1UL, "laser", 0.0, 1.0, ranges, intensities);

            ranges[0] = 99.0;
            intensities[1] = 88.0;

            Check(Math.Abs(message.Ranges[0] - 1.0) < double.Epsilon
                  && Math.Abs(message.Intensities[1] - 0.2) < double.Epsilon,
                "140-16H-1: LaserScan JSON builder copies caller lists instead of sharing mutable references");
        }

        private static void PhaseWiringIsPresent()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("Ci(\"--phase140-16\",", StringComparison.Ordinal)
                  && registry.Contains("Phase140_16Validation.Validate", StringComparison.Ordinal),
                "140-16K-2: validation registry exposes --phase140-16");
        }

        private static string Read(string path)
            => File.ReadAllText(path);

        private static void CheckThrows<TException>(Action action, string label)
            where TException : Exception
        {
            try
            {
                action();
            }
            catch (TException)
            {
                Check(true, label);
                return;
            }

            throw new Exception("[FAIL] " + label + " (expected " + typeof(TException).Name + ")");
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new Exception("[FAIL] " + label);

            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
