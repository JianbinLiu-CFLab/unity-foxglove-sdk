// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-18 validation for virtual LiDAR, IMU, and sensor simulation fixes.

using System;
using System.IO;
using System.Numerics;
using System.Text;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Sensors.Imu;
using Unity.FoxgloveSDK.Sensors.Lidar;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_18Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-18: Virtual LiDAR, IMU, and Sensor Simulation ===");
            _passed = 0;

            VirtualLidarScanClockRejectsNonFiniteDelta();
            SpinningPatternRetainsFinalPartialColumnStep();
            RosettePatternUsesSpinningPositiveAzimuthConvention();
            ImuQueueReportsDroppedSamples();
            ImuSubStepTimestampsRoundFractionalNanoseconds();
            LidarDiagnosticsSeparateTimingAndProfileInvalidations();
            VirtualLidarWarnsWhenOwnLayerIsIncluded();
            VirtualLidarSchedulerDoesNotConsumePartialColumns();
            VirtualImuGuardsConflictingPhysicsOverrides();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 163-18: {_passed} checks passed.");
        }

        private static void VirtualLidarScanClockRejectsNonFiniteDelta()
        {
            var clock = new VirtualLidarScanClock();
            Check(clock.EnsureInitialized(10.0, _ => 1_000_000_000UL),
                "163-18A-1: scan clock initializes a stable Unix epoch");

            Check(clock.GetScanStartUnixNs(double.NaN) == 1_000_000_000UL,
                "163-18A-2: scan clock maps NaN physics time back to the epoch");
            Check(clock.GetScanStartUnixNs(double.PositiveInfinity) == 1_000_000_000UL,
                "163-18A-3: scan clock maps infinite physics time back to the epoch");
            Check(clock.GetScanStartUnixNs(10.25) == 1_250_000_000UL,
                "163-18A-4: scan clock rounds finite positive deltas in nanoseconds");
        }

        private static void SpinningPatternRetainsFinalPartialColumnStep()
        {
            var pattern = SpinningScanPattern.FromUniformFov(
                "test",
                scanRateHz: 10.0,
                minRangeMeters: 0.1,
                rings: 1,
                columns: 1024,
                columnStep: 3,
                fovTopDeg: 0.0,
                fovBottomDeg: 0.0);

            Check(pattern.RayCount == 342,
                "163-18B-1: spinning pattern uses ceiling column-step count");
            Check(pattern.TryGetRay(341, 0, out var _, out var timeOffset)
                  && Math.Abs(timeOffset - (1023f / 1024f)) < 0.000001f,
                "163-18B-2: spinning pattern maps the final partial step to the last physical column");
        }

        private static void RosettePatternUsesSpinningPositiveAzimuthConvention()
        {
            var rosette = new RosetteScanPattern(
                "livox",
                scanRateHz: 10.0,
                minRangeMeters: 0.1,
                fovHDeg: 80.0,
                fovVDeg: 10.0,
                beamsPerFrame: 256);

            var foundPositiveAzimuth = false;
            for (var i = 0; i < rosette.RayCount; i++)
            {
                if (!rosette.TryGetRay(i, 0, out var direction, out _))
                    continue;

                if (direction.X > 0.2f)
                {
                    foundPositiveAzimuth = true;
                    break;
                }
            }

            Check(foundPositiveAzimuth,
                "163-18C-1: rosette positive azimuth points toward +X like spinning LiDAR");
        }

        private static void ImuQueueReportsDroppedSamples()
        {
            var queue = new ImuSampleQueue();
            queue.Resize(2, minCapacity: 2);
            queue.Enqueue(default);
            queue.Enqueue(default);
            queue.Enqueue(default);

            Check(queue.Count == 2 && queue.DroppedCount == 1,
                "163-18D-1: IMU queue reports overwritten oldest samples");
            queue.Resize(3, minCapacity: 2);
            Check(queue.DroppedCount == 1,
                "163-18D-2: IMU queue drop counter remains cumulative across capacity changes");
        }

        private static void ImuSubStepTimestampsRoundFractionalNanoseconds()
        {
            Check(ImuSubStep.SampleTimestampNs(100UL, sampleIndex: 1, targetRateHz: 333) == 3_003_103UL,
                "163-18E-1: IMU sub-step timestamps round fractional nanoseconds instead of truncating");
        }

        private static void LidarDiagnosticsSeparateTimingAndProfileInvalidations()
        {
            var diagnostics = new LidarScanDiagnostics();
            LidarScanDiagnosticSnapshot snapshot = default;
            for (var i = 0; i < 59; i++)
            {
                Check(!diagnostics.Record(
                        enabled: true,
                        scanId: i,
                        rayCount: 1,
                        validPointCount: 1,
                        completeMs: 0.1,
                        buildMs: 0.0,
                        appendMs: 0.0,
                        asyncOverrun: false,
                        profileInvalidation: false,
                        fixedDeltaTimeSeconds: 1.0f,
                        out snapshot),
                    "163-18F-1: LiDAR diagnostics waits for the interval before snapshot " + i);
            }

            Check(diagnostics.Record(
                    enabled: true,
                    scanId: 60,
                    rayCount: 1,
                    validPointCount: 0,
                    completeMs: 0.1,
                    buildMs: 0.0,
                    appendMs: 0.0,
                    asyncOverrun: false,
                    profileInvalidation: true,
                    fixedDeltaTimeSeconds: 1.0f,
                    out snapshot),
                "163-18F-2: LiDAR diagnostics emits an interval snapshot");
            Check(snapshot.TimingOverruns == 0 && snapshot.ProfileInvalidations == 1,
                "163-18F-3: LiDAR diagnostics keeps timing overruns separate from profile invalidations");
        }

        private static void VirtualLidarWarnsWhenOwnLayerIsIncluded()
        {
            // 163-18G-1..3 migrated to McapConformanceDataLoaderSessionAndSensorStructuralContractTests.VirtualLidarAndImuSafetyGuardContractsHold.
        }

        private static void VirtualLidarSchedulerDoesNotConsumePartialColumns()
        {
            // 163-18H-1 and 163-18H-2 migrated to McapConformanceDataLoaderSessionAndSensorStructuralContractTests.VirtualLidarAndImuSafetyGuardContractsHold.
        }

        private static void VirtualImuGuardsConflictingPhysicsOverrides()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Imu/VirtualImu.cs");

            // Positive 163-18I-1, 163-18I-4 and 163-18I-5 migrated to McapConformanceDataLoaderSessionAndSensorStructuralContractTests.VirtualLidarAndImuSafetyGuardContractsHold.
            Check(!source.Contains("_fixedDeltaOverrideTargetHz", StringComparison.Ordinal)
                  && !source.Contains("Time.fixedDeltaTime =", StringComparison.Ordinal),
                "architecture guard: 163-18I-1: VirtualImu treats the configured rate as local sampling state without global conflict ownership");
        }

        private static void PhaseWiringIsPresent()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            // 163-18J-1 migrated to McapConformanceDataLoaderSessionAndSensorStructuralContractTests.VirtualLidarAndImuSafetyGuardContractsHold.
            Check(registry.Contains("--phase163-18", StringComparison.Ordinal)
                  && registry.Contains("Phase163_18Validation.Validate", StringComparison.Ordinal),
                "163-18J-2: validation registry exposes --phase163-18");
        }

        private static string ReadRepoText(string relativePath)
        {
            var path = Path.Combine(Phase16Validation.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            return File.ReadAllText(path, Encoding.UTF8);
        }

        private static void Check(bool condition, string name)
        {
            if (!condition)
                throw new InvalidOperationException(name);

            _passed++;
            Console.WriteLine("[PASS] " + name);
        }
    }
}
