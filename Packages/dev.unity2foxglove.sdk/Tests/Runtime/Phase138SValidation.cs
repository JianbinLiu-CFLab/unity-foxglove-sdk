// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 138S IMU native DDS output contract checks.

using System;
using System.IO;
using System.Numerics;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Regression checks for VirtualImu native sensor_msgs/msg/Imu DDS output.
    /// </summary>
    public static class Phase138SValidation
    {
        private static int _passed;

        /// <summary>Runs all Phase 138S checks.</summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 138S: IMU Native DDS Output ===");
            _passed = 0;

            ImuNativeFrameShape();
            VirtualImuInspectorSurface();
            UpdatePublishesNativeFrameFromDequeuedSample();
            ImuMessageBuilderMapping();
            RegistryIncludesPhase138s();

            Console.WriteLine($"Phase 138S: {_passed} checks passed.");
            Console.WriteLine();
        }

        private static void ImuNativeFrameShape()
        {
            var dtoType = FindType("Unity.FoxgloveSDK.Schemas.Imu.ImuNativeFrame");
            Check(dtoType != null, "138S-1A: ImuNativeFrame DTO type exists in runtime");
            Check(dtoType != null && dtoType.GetConstructor(new[]
                {
                    typeof(ulong), typeof(string), typeof(Vector3), typeof(Vector3), typeof(Quaternion), typeof(bool)
                }) != null,
                "138S-1B: ImuNativeFrame exposes ROS-converted value payload and HasOrientation");
            Check(dtoType != null && dtoType.GetProperty("UnixNs") != null
                  && dtoType.GetProperty("FrameId") != null
                  && dtoType.GetProperty("LinearAcceleration") != null
                  && dtoType.GetProperty("AngularVelocity") != null
                  && dtoType.GetProperty("Orientation") != null
                  && dtoType.GetProperty("HasOrientation") != null,
                "138S-1C: ImuNativeFrame exposes frame fields required by native bridge");
            Check(File.Exists(RepoPath("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Imu.meta")),
                "138S-1D: new Runtime/Schemas/Imu folder has a tracked Unity meta file");
        }

        private static void VirtualImuInspectorSurface()
        {
            // 138S-2M3 and 138S-2N migrated to RuntimePhase138And139SensorAndReplayContractsTests.Phase138SAnd138TImuAndCameraDdsContractsHold.
        }

        private static void UpdatePublishesNativeFrameFromDequeuedSample()
        {
            // 138S-3B, 138S-3C2, and 138S-3E migrated to RuntimePhase138And139SensorAndReplayContractsTests.Phase138SAnd138TImuAndCameraDdsContractsHold.
        }

        private static void ImuMessageBuilderMapping()
        {
            // 138S-6F2 migrated to RuntimePhase138And139SensorAndReplayContractsTests.Phase138SAnd138TImuAndCameraDdsContractsHold.
        }

        private static void RegistryIncludesPhase138s()
        {
            // 138S-7A and 138S-7B migrated to RuntimePhase138And139SensorAndReplayContractsTests.Phase139RemoteMcapSmokeAndRegistryContractsHold.
        }

        private static string Read(string relativePath)
            => File.ReadAllText(RepoPath(relativePath));

        private static string RepoPath(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (string.IsNullOrEmpty(root))
                throw new DirectoryNotFoundException("Could not find repository root for Phase138S validation.");
            return Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);

            _passed++;
            Console.WriteLine("[PASS] " + label);
        }

        private static Type FindType(string typeName)
            => Type.GetType(typeName + ", FoxgloveSdk.Runtime")
               ?? Type.GetType(typeName + ", FoxgloveSdk.Tests")
               ?? Type.GetType(typeName);
    }
}
