// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 140-17 regression coverage for virtual LiDAR and IMU sensor lifecycle fixes.

using System;
using System.IO;
using Unity.FoxgloveSDK.Sensors.Lidar;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase140_17Validation.
    /// </summary>
    public static class Phase140_17Validation
    {
        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 140-17: Virtual LiDAR and IMU Sensor Stack ===");
            _passed = 0;

            VirtualImuUsesLocalRateOverride();
            VirtualImuLocalRateOverrideHasNoStaticState();
            VirtualImuReenableResetsState();
            RosettePositiveElevationUsesYUpSensorFrame();
            MetadataJsonUsesModelDefaultMinRange();
            MetadataJsonParsesExplicitMinRange();
            DeadSerializedSensorFieldsAreRemoved();
            VirtualLidarScanFramePublisherHasNoSelfReferencingUsing();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 140-17: {_passed} checks passed.");
        }

        private static void VirtualImuUsesLocalRateOverride()
        {
            // 140-17B-1 migrated to RuntimePhase140HTo14017CadenceMcapAndSensorContractsTests.
        }

        private static void VirtualImuLocalRateOverrideHasNoStaticState()
        {
            // 140-17B-3 migrated to RuntimePhase140HTo14017CadenceMcapAndSensorContractsTests.
        }

        private static void VirtualImuReenableResetsState()
        {
            // 140-17C-2 migrated to RuntimePhase140HTo14017CadenceMcapAndSensorContractsTests.
        }

        private static void RosettePositiveElevationUsesYUpSensorFrame()
        {
            const int beams = 1000;
            var pattern = new RosetteScanPattern("test", 10.0, 0.1, 30.0, 20.0, beams);
            var foundPositiveElevation = false;
            for (var i = 0; i < beams; i++)
            {
                var tau = (double)i / beams * 2.0 * Math.PI * 3.2;
                if (Math.Sin(11.0 * tau) <= 0.9)
                    continue;

                foundPositiveElevation = true;
                Check(pattern.TryGetRay(i, 0, out var direction, out _)
                      && direction.Y > 0f,
                    "140-17D-1: Rosette positive elevation points upward in the y-up sensor frame");
                break;
            }

            Check(foundPositiveElevation, "140-17D-2: Rosette test found a positive-elevation sample");
        }

        private static void MetadataJsonUsesModelDefaultMinRange()
        {
            const string json = @"{
                ""prod_line"": ""OS-2-128"",
                ""lidar_mode"": ""1024x10"",
                ""beam_altitude_angles"": [10.7, 10.0, 9.2, 8.4],
                ""beam_azimuth_angles"": [],
                ""data_format"": {
                    ""pixels_per_column"": 4,
                    ""columns_per_frame"": 1024,
                    ""columns_per_packet"": 16
                }
            }";

            Check(LidarProfileLoader.TryParseFromJson(json, null, out var profile, out var error)
                  && Math.Abs(profile.MinRangeMeters - 0.5) < 1e-9,
                "140-17E-1: Ouster metadata JSON without min_range_m falls back to model default min range (error: " + error + ")");
        }

        private static void MetadataJsonParsesExplicitMinRange()
        {
            const string json = @"{
                ""sensor_info"": { ""prod_line"": ""OS-1-128"" },
                ""beam_intrinsics"": {
                    ""beam_altitude_angles"": [1.0, -1.0]
                },
                ""lidar_data_format"": {
                    ""pixels_per_column"": 2,
                    ""columns_per_frame"": 1024,
                    ""columns_per_packet"": 16
                },
                ""config_params"": {
                    ""lidar_mode"": ""1024x10"",
                    ""min_range_m"": 0.25
                }
            }";

            Check(LidarProfileLoader.TryParseFromJson(json, null, out var profile, out var error)
                  && Math.Abs(profile.MinRangeMeters - 0.25) < 1e-9,
                "140-17E-2: metadata JSON min_range_m overrides model default min range (error: " + error + ")");
        }

        private static void DeadSerializedSensorFieldsAreRemoved()
        {
            // 140-17F-1 migrated to RuntimePhase140HTo14017CadenceMcapAndSensorContractsTests.
        }

        private static void VirtualLidarScanFramePublisherHasNoSelfReferencingUsing()
        {
            // 140-17I-1 migrated to RuntimePhase140HTo14017CadenceMcapAndSensorContractsTests.
        }

        private static void PhaseWiringIsPresent()
        {
            // 140-17K-2 migrated to RuntimePhase140HTo14017CadenceMcapAndSensorContractsTests.
        }

        private static string Read(string path)
            => File.ReadAllText(Path.Combine(
                Phase16Validation.FindRepoRoot(),
                path.Replace('/', Path.DirectorySeparatorChar)));

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new Exception("[FAIL] " + label);

            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
