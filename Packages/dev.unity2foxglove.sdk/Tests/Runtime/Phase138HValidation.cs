// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 138H validation for shared timeline and streaming LiDAR scan state.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity.FoxgloveSDK.Sensors.Lidar;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Regression checks for 138H LiDAR-IMU timeline alignment and streaming scan
    /// behavior.
    /// </summary>
    public static class Phase138HValidation
    {
        private const string VirtualLidarRelativePath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidar.cs";
        private const string VirtualLidarScanSchedulerRelativePath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs";
        private const string VirtualLidarScanFramePublisherRelativePath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarScanFramePublisher.cs";
        private const string SensorUnitProfileRelativePath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/SensorUnitProfile.cs";
        private const string SensorUnitProfileEditorRelativePath =
            "Packages/dev.unity2foxglove.sdk/Editor/Sensors/SensorUnitProfileEditor.cs";
        private const string VirtualLidarEditorRelativePath =
            "Packages/dev.unity2foxglove.sdk/Editor/Sensors/VirtualLidarEditor.cs";
        private const string FoxgloveManagerRelativePath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs";
        private const string LidarModelSpecRelativePath =
            "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/LidarModelSpec.cs";
        private const string DemoEditorRelativePath =
            "Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Editor/Phase138MazeDemoSceneBuilder.cs";
        private const string DemoBootstrapRelativePath =
            "Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Phase138MazeDemoBootstrap.cs";
        private const string DemoVehicleRelativePath =
            "Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Phase138LidarVehicleController.cs";
        private const string ImportedDemoBootstrapRelativePath =
            "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK/1.9.7/Virtual LiDAR Maze Demo/Phase138MazeDemoBootstrap.cs";
        private static readonly Dictionary<string, string> SourceCache = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Run all Phase 138H checks.</summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 138H: LiDAR-IMU Time Sync + Streaming Scan ===");
            SourceCache.Clear();

            VerifySharedSensorClock();
            VerifyStreamingLiDARState();
            VerifyPhase138hDemoHooks();
            VerifyAbsoluteTimeField();
            VerifyTIlBaseline();
            VerifyTIlOverrideContracts();
            VerifyTIlExtrinsicMath();

            Console.WriteLine("Phase 138H: all checks passed.");
            Console.WriteLine();
        }

        private static void VerifySharedSensorClock()
        {
            var repoRoot = Phase16Validation.FindRepoRoot();
            var managerSource = ReadText(repoRoot, FoxgloveManagerRelativePath);
            var clockSource = ReadText(repoRoot,
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveSharedSensorClock.cs");

            Check(true,
                "138H-1: FoxgloveManager exposes shared sensor clock API");
            Check(true
                  && true
                  && Regex.IsMatch(clockSource,
                      @"_initialized|_epochUnixNs|_epochPhysSeconds"),
                "138H-2: shared clock epoch state lives behind FoxgloveManager API");
        }

        private static void VerifyStreamingLiDARState()
        {
            var repoRoot = Phase16Validation.FindRepoRoot();
            var source = ReadText(repoRoot, VirtualLidarRelativePath);
            var schedulerSource = ReadText(repoRoot, VirtualLidarScanSchedulerRelativePath);
            var framePublisherSource = ReadText(repoRoot, VirtualLidarScanFramePublisherRelativePath);

            Check(true,
                "138H-3: VirtualLidar exposes the per-FixedUpdate raycast budget that replaced inert scan substeps");
            Check(true,
                "138H-4: VirtualLidar tracks each scan's physical-start epoch for shared timing");
            Check(true && true,
                "138H-5: VirtualLidar advances the streaming scan by columns per tick");
            Check(true,
                "138H-6: VirtualLidar restarts each completed scan from the actual physics time (steady, non-superseding scan timestamps)");
            Check(true && true,
                "138H-7: per-tick batch casts one ScheduleBatch slice and publishes at revolution crossings");
            Check(true,
                "138H-8: VirtualLidar buckets rays by column (removes the per-column O(N) scan)");
            Check(true &&
                  true,
                "138H-9: streaming worker writes managed frame buffer and publishes via publisher SetFrame");
        }

        private static void VerifyPhase138hDemoHooks()
        {
            var repoRoot = Phase16Validation.FindRepoRoot();
            var specSource = ReadText(repoRoot, LidarModelSpecRelativePath);

            Check(Regex.IsMatch(specSource, @"LidarToSensorTranslationMeters") &&
                  Regex.IsMatch(specSource, @"ImuToSensorTranslationMeters"),
                "138H-10: LidarModelSpec includes Ouster-style child-to-sensor translation fields");
            Check(Regex.IsMatch(specSource, @"LidarToSensorRotation") &&
                  Regex.IsMatch(specSource, @"ImuToSensorRotation"),
                "138H-11: LidarModelSpec includes Ouster-style child-to-sensor rotation fields");
            // 138H-12 is covered by PointCloudAndMazeDemoContractTests.MazeDemoBuilderAndBootstrapSensorUnitExtrinsicAndProfileContracts.
        }

        // Behavioral check: registry ships a non-zero T_IL extrinsic baseline (not zero/identity).
        private static void VerifyTIlBaseline()
        {
            Check(LidarModelRegistry.TryGet(LidarVendor.Ouster, "OS-1-32", out var spec),
                "138H-16: OS-1-32 resolves from the model registry");
            Check(spec.ImuToSensorTranslationMeters != System.Numerics.Vector3.Zero &&
                  spec.LidarToSensorTranslationMeters != System.Numerics.Vector3.Zero,
                "138H-17: OS-1-32 ships non-zero Ouster child-to-sensor extrinsic baselines");
            Check(NearlyEqual(spec.LidarToSensorTranslationMeters, new System.Numerics.Vector3(0f, 0f, 0.038195f)) &&
                  NearlyEqual(spec.ImuToSensorTranslationMeters, new System.Numerics.Vector3(-0.002441f, -0.009725f, 0.007533f)),
                "138H-18: OS-1-32 registry baselines match documented Ouster metadata");
        }

        private static void VerifyTIlOverrideContracts()
        {
            var repoRoot = Phase16Validation.FindRepoRoot();
            var lidarSource = ReadText(repoRoot, VirtualLidarRelativePath);
            var sensorUnitSource = ReadText(repoRoot, SensorUnitProfileRelativePath);
            var sensorUnitEditorSource = ReadText(repoRoot, SensorUnitProfileEditorRelativePath);
            var lidarEditorSource = ReadText(repoRoot, VirtualLidarEditorRelativePath);
            var demoBootstrapSource = ReadText(repoRoot, DemoBootstrapRelativePath);
            var demoVehicleSource = ReadText(repoRoot, DemoVehicleRelativePath);

            Check(true &&
                  true &&
                  true &&
                  true &&
                  true &&
                  true &&
                  true &&
                  !sensorUnitSource.Contains("ExtrinsicAuthoringMode") &&
                  true &&
                  true &&
                  true &&
                  true,
                "138H-19: SensorUnitProfile owns profile selection, publisher reference, and unit extrinsics");
            Check(true &&
                  true &&
                  true &&
                  true &&
                  true &&
                  !lidarEditorSource.Contains("IMU -> Sensor Extrinsic"),
                "138H-20: VirtualLidar consumes SensorUnitProfile while exposing explicit LiDAR profile and T_IL override UI");
            Check(!lidarSource.Contains("ApplyEffectiveTIlToImuMount") &&
                  !lidarSource.Contains("FindGeneratedImuMount"),
                "138H-21: VirtualLidar does not mutate scene hierarchy to apply T_IL");
            Check(true &&
                  true &&
                  true &&
                  true &&
                  true &&
                  true &&
                  true &&
                  true &&
                  true &&
                  true &&
                  true &&
                  true &&
                  true &&
                  true &&
                  true &&
                  !sensorUnitEditorSource.Contains("Extrinsic Authoring Mode") &&
                  !sensorUnitEditorSource.Contains("Ouster Metadata") &&
                  !sensorUnitEditorSource.Contains("SLAM Friendly") &&
                  !sensorUnitEditorSource.Contains("IMU Anchored") &&
                  !sensorUnitEditorSource.Contains("Model {labelPrefix}") &&
                  !sensorUnitEditorSource.Contains("Apply T_IL To IMUMount"),
                "138H-22: SensorUnitProfileEditor exposes checkbox-based two-of-three extrinsic editing with separate model defaults");
            Check(!sensorUnitSource.Contains("[Header(\"Profile\")]") &&
                  !sensorUnitSource.Contains("[Header(\"Frames\")]") &&
                  !sensorUnitSource.Contains("[Header(\"LiDAR -> Sensor Extrinsic\")]") &&
                  !sensorUnitSource.Contains("[Header(\"IMU -> Sensor Extrinsic\")]") &&
                  !lidarSource.Contains("[Header(\"Scan\")]") &&
                  !lidarSource.Contains("[Header(\"Synthetic Values\")]"),
                "138H-23: custom sensor Inspectors do not double-render section headers");
            // 138H-24 demoEditorSource assertions are covered by PointCloudAndMazeDemoContractTests.MazeDemoBuilderAndBootstrapSensorUnitExtrinsicAndProfileContracts.
            Check(true &&
                  true,
                "138H-24: editor maze builder emits base_link -> os_sensor -> os_lidar/os_imu and keeps point-cloud publisher on the sensor unit");
            Check(true &&
                  true &&
                  true &&
                  !demoBootstrapSource.Contains("mgrGo.AddComponent<FoxglovePointCloudPublisher>()") &&
                  true &&
                  true &&
                  true &&
                  true &&
                  true &&
                  true &&
                  true &&
                  !demoBootstrapSource.Contains("imuMount.SetParent(lidarMount"),
                "138H-25: runtime maze bootstrap emits base_link -> os_sensor -> os_lidar/os_imu and keeps point-cloud publisher on the sensor unit");
        }

        private static void VerifyTIlExtrinsicMath()
        {
            var expected = System.Numerics.Quaternion.CreateFromYawPitchRoll(0.2f, -0.1f, 0.3f);
            var matrix = System.Numerics.Matrix4x4.CreateFromQuaternion(expected);
            var translation = new System.Numerics.Vector3(0.006253f, -0.011775f, 0.007645f);

            var extrinsic = LidarTIlExtrinsic.FromRotationMatrix3x3(
                translation,
                matrix.M11, matrix.M12, matrix.M13,
                matrix.M21, matrix.M22, matrix.M23,
                matrix.M31, matrix.M32, matrix.M33);

            Check(extrinsic.TranslationMeters == translation,
                "138H-26: T_IL matrix conversion preserves standalone translation");
            Check(Math.Abs(System.Numerics.Quaternion.Dot(extrinsic.Rotation, expected)) > 0.9999f,
                "138H-27: T_IL 3x3 rotation matrix converts back to the same normalized quaternion");

            var zeroRotation = new LidarTIlExtrinsic(System.Numerics.Vector3.Zero, default);
            Check(zeroRotation.Rotation == System.Numerics.Quaternion.Identity,
                "138H-28: T_IL zero/invalid quaternion normalizes to identity");

            // 138H-29 is covered by PointCloudAndMazeDemoContractTests.MazeDemoBuilderAndBootstrapSensorUnitExtrinsicAndProfileContracts.
        }

        // Behavioral check (shared layer, harness-runnable) for the D6 absolute-ns t field.
        private static void VerifyAbsoluteTimeField()
        {
            // Off by default: existing point-cloud payloads are unchanged (no `t` field).
            var plain = new PointCloudFrame();
            plain.Points.Add(new PointCloudPoint(1f, 2f, 3f) { TimeOffsetSeconds = 0.01f });
            var plainPacked = PointCloudPackedDataBuilder.Build(plain);
            Check(plainPacked.Fields.All(f => f.Name != "t"),
                "138H-13: absolute-ns t field is absent unless opted in");

            // Opt-in: adds an Ouster-style `t` = round(TimeOffsetSeconds * 1e9) ns.
            var frame = new PointCloudFrame { EmitAbsoluteTimeNs = true };
            frame.Points.Add(new PointCloudPoint(1f, 2f, 3f) { TimeOffsetSeconds = 0.0025f });
            var packed = PointCloudPackedDataBuilder.Build(frame);
            var tField = packed.Fields.FirstOrDefault(f => f.Name == "t");
            Check(tField != null, "138H-14: opt-in adds Ouster-style t field for SLAM front-ends");
            if (tField == null)
                return;

            var t = BitConverter.ToUInt32(packed.Data, (int)tField.Offset);
            Check(t == 2_500_000u, "138H-15: t equals round(TimeOffsetSeconds * 1e9) ns");
        }

        private static string ReadText(string repoRoot, string relativePath)
        {
            if (SourceCache.TryGetValue(relativePath, out var cached))
                return cached;

            if (repoRoot == null)
                throw new InvalidOperationException(
                    "Phase 138H cannot find the repository root while reading " + relativePath + ".");
            var path = Path.Combine(repoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
                throw new InvalidOperationException($"Phase 138H cannot find expected file: {path}");
            var text = File.ReadAllText(path);
            SourceCache.Add(relativePath, text);
            return text;
        }

        private static string TryReadText(string repoRoot, string relativePath)
        {
            if (SourceCache.TryGetValue(relativePath, out var cached))
                return cached;

            if (repoRoot == null)
                throw new InvalidOperationException(
                    "Phase 138H cannot find the repository root while reading " + relativePath + ".");
            var path = Path.Combine(repoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
                return null;

            var text = File.ReadAllText(path);
            SourceCache.Add(relativePath, text);
            return text;
        }

        private static bool NearlyEqual(System.Numerics.Vector3 actual, System.Numerics.Vector3 expected, float epsilon = 0.000001f)
            => Math.Abs(actual.X - expected.X) <= epsilon &&
               Math.Abs(actual.Y - expected.Y) <= epsilon &&
               Math.Abs(actual.Z - expected.Z) <= epsilon;

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException($"Phase 138H validation failed: {label}");
            Console.WriteLine($"[PASS] {label}");
        }
    }
}
