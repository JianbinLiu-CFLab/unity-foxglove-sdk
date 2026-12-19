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
            var editor = Read("Packages/dev.unity2foxglove.sdk/Editor/Sensors/VirtualImuEditor.cs");

            Check(!editor.Contains("EditorGUI.LabelField(labelRect", StringComparison.Ordinal)
                  && !editor.Contains("EditorGUILayout.PrefixLabel", StringComparison.Ordinal),
                "architecture guard: 138S-2M3: VirtualImu covariance matrix uses fixed row rects to keep columns aligned");
            Check(!editor.Contains("Publish On Start", StringComparison.Ordinal)
                  && !editor.Contains("Enable Noise", StringComparison.Ordinal)
                  && !editor.Contains("Noise (future)", StringComparison.Ordinal),
                "architecture guard: 138S-2N: VirtualImu Inspector hides legacy publish-start and unimplemented noise controls");
        }

        private static void UpdatePublishesNativeFrameFromDequeuedSample()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Imu/VirtualImu.cs");
            var update = ExtractMethod(source, "private void Update()");
            Check(!update.Contains("_queue.Dequeue()", StringComparison.Ordinal),
                "architecture guard: 138S-3B: VirtualImu uses the queue's non-throwing drain contract");
            Check(!update.Contains("_publishImuNative", StringComparison.Ordinal),
                "architecture guard: 138S-3C2: VirtualImu native frame emission is subscriber-driven, not gated by a second Inspector toggle");
            Check(!update.Contains("return; //", StringComparison.Ordinal),
                "architecture guard: 138S-3E: VirtualImu update path contains no accidental early native-frame bypass");
        }

        private static void ImuMessageBuilderMapping()
        {
            var builder = Read("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityImuMessageBuilder.cs");
            Check(!builder.Contains("Orientation_covariance = ", StringComparison.Ordinal)
                  && !builder.Contains("Angular_velocity_covariance = ", StringComparison.Ordinal)
                  && !builder.Contains("Linear_acceleration_covariance = ", StringComparison.Ordinal),
                "architecture guard: 138S-6F2: IMU ROS2 builder does not assign read-only generated covariance arrays");
        }

        private static void RegistryIncludesPhase138s()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("Ci(\"--phase138s\"", StringComparison.Ordinal),
                "architecture guard: 138S-7A: phase 138s is registered in validation registry");
            var phaseEntry = ExtractRegistryEntry(registry, "Ci(\"--phase138s\"");
            Check(phaseEntry.Contains("includeInDefault: false", StringComparison.Ordinal),
                "architecture guard: 138S-7B: phase 138s is available as explicit CI phase and not in default");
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

        private static string ExtractRegistryEntry(string registry, string startToken)
        {
            var start = registry.IndexOf(startToken, StringComparison.Ordinal);
            if (start < 0)
                return "";
            var end = registry.IndexOf(");", start, StringComparison.Ordinal);
            return end < start ? registry.Substring(start) : registry.Substring(start, end - start + 2);
        }

        private static bool ContainsSignature(string source, string signature)
            => source.Contains(signature, StringComparison.Ordinal);

        private static string ExtractMethod(string source, string signature)
        {
            var index = source.IndexOf(signature, StringComparison.Ordinal);
            if (index < 0)
                return "";

            var brace = source.IndexOf('{', index);
            if (brace < 0)
                return "";

            var depth = 0;
            for (var i = brace; i < source.Length; i++)
            {
                if (source[i] == '{')
                    depth++;
                else if (source[i] == '}')
                {
                    depth--;
                    if (depth == 0)
                        return source.Substring(index, i - index + 1);
                }
            }

            return "";
        }

        private static string ExtractProperty(string source, string signature)
        {
            var index = source.IndexOf(signature, StringComparison.Ordinal);
            if (index < 0)
                return "";

            var semicolon = source.IndexOf(';', index + signature.Length);
            var brace = source.IndexOf('{', index + signature.Length);
            if (semicolon >= 0 && (brace < 0 || semicolon < brace))
                return source.Substring(index, semicolon - index + 1);

            if (brace < 0)
                return "";

            var depth = 0;
            for (var i = brace; i < source.Length; i++)
            {
                if (source[i] == '{')
                    depth++;
                else if (source[i] == '}')
                {
                    depth--;
                    if (depth == 0)
                        return source.Substring(index, i - index + 1);
                }
            }

            return "";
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
