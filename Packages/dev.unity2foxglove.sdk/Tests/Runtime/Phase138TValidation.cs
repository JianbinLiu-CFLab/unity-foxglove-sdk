// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 138T validation for camera raw sensor_msgs/Image native DDS output.

using System;
using System.IO;
using System.Reflection;
using System.Text;
using Unity.FoxgloveSDK.Components;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Regression checks for Camera raw sensor_msgs/image native DDS output contracts.
    /// </summary>
    public static class Phase138TValidation
    {
        private static int _passed;

        /// <summary>Runs all Phase 138T checks.</summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 138T: Camera Raw Native DDS Output ===");
            _passed = 0;

            RawFrameDtoAndBuilderShape();
            RawBuilderFlipContract();
            CameraPublisherApiSurface();
            RawOnlyWiringDoesNotForceJpegOrCompressedDefaults();
            Ros2BridgeDiscoveryAndBinding();
            TransformNativeDdsBinding();
            RegistryIncludesPhase138t();

            Console.WriteLine($"Phase 138T: {_passed} checks passed.");
            Console.WriteLine();
        }

        private static void RawFrameDtoAndBuilderShape()
        {
            var dtoType = FindType("Unity.FoxgloveSDK.Schemas.Camera.SensorRawImageFrame");
            Check(dtoType != null, "138T-1A: SensorRawImageFrame DTO type exists");
            if (dtoType == null)
                return;

            Check(dtoType.GetConstructor(new[]
                {
                    typeof(ulong),
                    typeof(string),
                    typeof(int),
                    typeof(int),
                    typeof(byte[]),
                    typeof(string),
                }) != null,
                "138T-1B: SensorRawImageFrame constructor accepts unix ns/frame id/size/bytes/encoding");

            Check(dtoType.GetConstructor(new[]
                {
                    typeof(ulong),
                    typeof(string),
                    typeof(int),
                    typeof(int),
                    typeof(byte[]),
                    typeof(string),
                    typeof(int?),
                }) != null,
                "138T-1C: SensorRawImageFrame constructor also accepts optional isBigendian");

            Check(dtoType.GetProperty("Step") != null
                  && dtoType.GetProperty("Width") != null
                  && dtoType.GetProperty("Height") != null
                  && dtoType.GetProperty("Encoding") != null
                  && dtoType.GetProperty("Data") != null,
                "138T-1D: SensorRawImageFrame exposes fields needed by native bridge");
            Check(dtoType.GetProperty("IsBigendian") != null, "138T-1E: SensorRawImageFrame exposes IsBigendian");

            var builderType = FindType("Unity.FoxgloveSDK.Components.CameraRawImageFrameBuilder");
            Check(builderType != null, "138T-1F: CameraRawImageFrameBuilder exists in runtime");
            if (builderType == null)
                return;

            var buildMethod = builderType.GetMethod(
                "BuildRgb8",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            Check(buildMethod != null,
                "138T-1G: CameraRawImageFrameBuilder.BuildRgb8 exists");
        }

        private static void RawBuilderFlipContract()
        {
            var frameBuilderType = FindType("Unity.FoxgloveSDK.Components.CameraRawImageFrameBuilder");
            Check(frameBuilderType != null, "138T-2A: CameraRawImageFrameBuilder type is discoverable");
            if (frameBuilderType == null)
                return;

            var copyMethod = frameBuilderType.GetMethod(
                "CopyRgb24Rows",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                null,
                new[] { typeof(byte[]), typeof(byte[]), typeof(int), typeof(int), typeof(bool) },
                null);
            Check(copyMethod != null, "138T-2B: CameraRawImageFrameBuilder.CopyRgb24Rows overload exists");
            if (copyMethod == null)
                return;

            var source = new byte[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 };
            var destination = new byte[12];
            try
            {
                copyMethod.Invoke(null, new object[] { source, destination, 2, 2, true });
                Check(destination[0] == 6 && destination[1] == 7 && destination[2] == 8,
                    "138T-2C: Raw frame builder flips rows vertically");
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw ex.InnerException;
            }
        }

        private static void CameraPublisherApiSurface()
        {
            // 138T-3A..3L migrated to CameraPublisherVideoAndSensorContractTests, DemandGatingReplayReuseAndHarnessLifecycleStructuralContractTests, and RuntimePhase138And139SensorAndReplayContractsTests.
        }

        private static void RawOnlyWiringDoesNotForceJpegOrCompressedDefaults()
        {
            // 138T-4A and 138T-4B are covered by CameraPublisherVideoAndSensorContractTests.CameraPublisherNeutralSensorClockAndRawImageContracts.
            // 138T-4C and 138T-4D migrated to DemandGatingReplayReuseAndHarnessLifecycleStructuralContractTests.CameraRawOutputAndTransformNativeBridgeContractsHold.
        }

        private static void Ros2BridgeDiscoveryAndBinding()
        {
            // 138T-6A..6H migrated to DemandGatingReplayReuseAndHarnessLifecycleStructuralContractTests and RuntimePhase138And139SensorAndReplayContractsTests.
        }

        private static void TransformNativeDdsBinding()
        {
            // 138T-7A..7E migrated to DemandGatingReplayReuseAndHarnessLifecycleStructuralContractTests and RuntimePhase138And139SensorAndReplayContractsTests.
        }

        private static void RegistryIncludesPhase138t()
        {
            // 138T-8A..8C migrated to RuntimePhase138And139SensorAndReplayContractsTests.Phase139RemoteMcapSmokeAndRegistryContractsHold.
        }

        private static string Read(string relativePath) => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static string RepoPath(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (string.IsNullOrEmpty(root))
                throw new DirectoryNotFoundException("Could not find repository root for Phase138T validation.");
            return Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static string ReadCameraPublisherSources()
        {
            var dir = RepoPath("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers");
            var output = new StringBuilder();
            foreach (var file in Directory.GetFiles(dir, "FoxgloveCameraPublisher*.cs"))
                output.AppendLine(File.ReadAllText(file));
            return output.ToString();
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
