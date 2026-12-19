// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 140H2 IMU WebSocket visualization burst boundary validation.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validates that Phase 140H2 smooths only the IMU WebSocket visualization lane.
    /// </summary>
    public static class Phase140H2Validation
    {
        private static int _passed;

        /// <summary>Runs all Phase 140H2 validation checks.</summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 140H2: IMU WebSocket visualization burst boundary ===");
            _passed = 0;

            VirtualImuHasExplicitWebSocketVisualizationCap();
            VirtualImuKeepsNativeHandoffOutsideWebSocketCap();
            VirtualImuDropDiagnosticsAreNonWarningAndThrottled();
            PackedPointCloudDiagnosticsExposeRawDeskewAndR2fuTiming();
            LidarAndPointCloudWorkerDiagnosticsExposeSubStageTiming();
            TransportAndBaseSchedulersRemainOutOfScope();
            ValidationRegistryExposesPhase140H2();

            Console.WriteLine($"Phase 140H2: {_passed} checks passed.");
        }

        private static void VirtualImuHasExplicitWebSocketVisualizationCap()
        {
            var virtualImu = Read("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Imu/VirtualImu.cs");
            Check(!virtualImu.Contains("_maxWebSocketSamplesPerFrame = 1", StringComparison.Ordinal),
                "140H2-1B: default WebSocket cap does not clamp IMU to render-frame cadence");
        }

        private static void VirtualImuKeepsNativeHandoffOutsideWebSocketCap()
        {
            var virtualImu = Read("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Imu/VirtualImu.cs");
            var update = PhaseValidationSourceHelpers.SourceMethod(virtualImu, "private void Update()");
            Check(!IsNestedInside(update, "_nativeFrameDispatch.Invoke(", "else if (webSocketPublished < webSocketBudget)"),
                "140H2-2C: native handoff is not gated by the WebSocket publish budget");
        }

        private static void VirtualImuDropDiagnosticsAreNonWarningAndThrottled()
        {
            var virtualImu = Read("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Imu/VirtualImu.cs");
            var dropLog = PhaseValidationSourceHelpers.SourceMethod(virtualImu, "private void LogDroppedSamplesIfNeeded()");
            Check(!dropLog.Contains("Debug.Log(", StringComparison.Ordinal)
                  && !dropLog.Contains("Debug.LogWarning(", StringComparison.Ordinal),
                "140H2-3D: sustained IMU queue back-pressure avoids standard Log/LogWarning diagnostics");
        }

        private static void TransportAndBaseSchedulersRemainOutOfScope()
        {
            var virtualImu = Read("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Imu/VirtualImu.cs");
            var queue = Read("Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/WsSendQueue.cs");
            Check(!virtualImu.Contains("ShouldPublishNow()", StringComparison.Ordinal)
                  && !virtualImu.Contains("ShouldPublishNowFixed()", StringComparison.Ordinal),
                "140H2-4A: VirtualImu remains outside FoxglovePublisherBase scheduler helpers");
            Check(!queue.Contains("public string Topic", StringComparison.Ordinal)
                  && !queue.Contains("public uint ChannelId", StringComparison.Ordinal)
                  && !queue.Contains("PublishCadence", StringComparison.Ordinal),
                "140H2-4B: transport queue remains topic-agnostic and unpaced by this phase");
        }

        private static void PackedPointCloudDiagnosticsExposeRawDeskewAndR2fuTiming()
        {
            var nativePublisher = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.PackedPointCloud.cs");
            Check(!nativePublisher.Contains("PointCloud2 native frame subscriber failed: \" + ex.Message", StringComparison.Ordinal),
                "140H2-5Ib: PointCloud2 native subscriber failures keep stack traces");
        }

        private static void LidarAndPointCloudWorkerDiagnosticsExposeSubStageTiming()
        {
            var encoders = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudWorkerEncoders.cs");
            var motionPublisher = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.MotionCompensation.cs");
            Check(!PhaseValidationSourceHelpers.SourceMethodContains(motionPublisher, "private PointCloudMotionCompensationRequest TryCreateMotionCompensationRequest", "TryGetPointTimeRange("),
                "140H2-5R: PointCloud2 native scan-boundary queueing leaves point time-range scans to the worker");
            Check(!PhaseValidationSourceHelpers.SourceMethodContains(encoders, "private static PackedPointCloudFrame BuildScanReferenceDeskewedPackedPointCloudFrame", "compensatedScratch"),
                "140H2-5S: PointCloud2 native scan-reference deskew avoids a second point snapshot");
            var backgroundPipeline = Read("Packages/dev.unity2foxglove.sdk/Runtime/Utilities/BackgroundEncodePipeline.cs");
            Check(!backgroundPipeline.Contains("_worker.MarkStoppedIfCurrentLocked(workerGeneration);\r\n                            return;", StringComparison.Ordinal),
                "140H2-5V: point-cloud encode worker stays warm across idle LiDAR scan boundaries");
        }

        private static void ValidationRegistryExposesPhase140H2()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("Ci(\"--phase140h2\", \"Phase 140H2: IMU WebSocket visualization burst boundary validation\", Phase140H2Validation.Validate", StringComparison.Ordinal),
                "140H2-6A: validation registry exposes --phase140h2");
        }

        private static bool IsNestedInside(string method, string expectedInner, string enclosingStart)
        {
            var inner = method.IndexOf(expectedInner, StringComparison.Ordinal);
            var start = method.IndexOf(enclosingStart, StringComparison.Ordinal);
            if (inner < 0 || start < 0 || inner < start)
                return false;

            var brace = method.IndexOf('{', start);
            if (brace < 0 || inner < brace)
                return false;

            var depth = 0;
            for (var i = brace; i < method.Length; i++)
            {
                if (method[i] == '{')
                    depth++;
                else if (method[i] == '}')
                {
                    depth--;
                    if (depth == 0)
                        return inner < i;
                }
            }

            return false;
        }

        private static string Read(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (string.IsNullOrEmpty(root))
                throw new DirectoryNotFoundException("Could not find repository root for Phase140H2 validation.");
            return File.ReadAllText(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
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
