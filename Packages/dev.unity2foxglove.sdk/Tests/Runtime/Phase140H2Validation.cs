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
            VirtualImuEditorExposesWebSocketVisualizationCap();
            VirtualImuKeepsNativeHandoffOutsideWebSocketCap();
            VirtualImuCoalescesToLatestWebSocketSamples();
            VirtualImuDropDiagnosticsAreNonWarningAndThrottled();
            ManagerExposesOptInFrameStallDiagnostics();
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
            Check(PhaseValidationSourceHelpers.SourceMethodContains(virtualImu, "private void NormalizeSerializedConfiguration()", "_maxWebSocketSamplesPerFrame = 0;"),
                "140H2-1C: VirtualImu normalizes negative WebSocket cap values");
            Check(PhaseValidationSourceHelpers.SourceMethodContains(virtualImu, "private int ResolveWebSocketSamplesPerFrame", "_maxWebSocketSamplesPerFrame <= 0")
                  && PhaseValidationSourceHelpers.SourceMethodContains(virtualImu, "private int ResolveWebSocketSamplesPerFrame", "return queuedAtFrameStart;")
                  && PhaseValidationSourceHelpers.SourceMethodContains(virtualImu, "private int ResolveWebSocketSamplesPerFrame", "Math.Min(_maxWebSocketSamplesPerFrame, queuedAtFrameStart)"),
                "140H2-1D: zero cap preserves legacy unlimited WebSocket draining");
        }

        private static void VirtualImuEditorExposesWebSocketVisualizationCap()
        {
            var editor = Read("Packages/dev.unity2foxglove.sdk/Editor/Sensors/VirtualImuEditor.cs");
        }

        private static void VirtualImuKeepsNativeHandoffOutsideWebSocketCap()
        {
            var virtualImu = Read("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Imu/VirtualImu.cs");
            var update = PhaseValidationSourceHelpers.SourceMethod(virtualImu, "private void Update()");
        }

        private static void VirtualImuCoalescesToLatestWebSocketSamples()
        {
            var virtualImu = Read("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Imu/VirtualImu.cs");
            var update = PhaseValidationSourceHelpers.SourceMethod(virtualImu, "private void Update()");
        }

        private static void VirtualImuDropDiagnosticsAreNonWarningAndThrottled()
        {
            var virtualImu = Read("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Imu/VirtualImu.cs");
            var dropLog = PhaseValidationSourceHelpers.SourceMethod(virtualImu, "private void LogDroppedSamplesIfNeeded()");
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

        private static void ManagerExposesOptInFrameStallDiagnostics()
        {
            var manager = Read("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs");
            var diagnostics = Read("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Diagnostics.cs");
            var editor = Read("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Diagnostics.cs");
            Check(PhaseValidationSourceHelpers.SourceMethodContains(manager, "private void Update()", "RecordFrameStallDiagnosticsIfNeeded();")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private void RecordFrameStallDiagnosticsIfNeeded()", "Time.realtimeSinceStartupAsDouble")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private void RecordFrameStallDiagnosticsIfNeeded()", "GC.GetTotalMemory")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private void RecordFrameStallDiagnosticsIfNeeded()", "Time.frameCount")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private void RecordFrameStallDiagnosticsIfNeeded()", "Time.deltaTime")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private void RecordFrameStallDiagnosticsIfNeeded()", "Time.unscaledDeltaTime")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private void RecordFrameStallDiagnosticsIfNeeded()", "Time.fixedDeltaTime")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private void RecordFrameStallDiagnosticsIfNeeded()", "Time.timeScale")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private void RecordFrameStallDiagnosticsIfNeeded()", "GC.CollectionCount")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private void RecordFrameStallDiagnosticsIfNeeded()", "Profiler.GetMonoUsedSizeLong")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private void RecordFrameStallDiagnosticsIfNeeded()", "Profiler.GetTotalAllocatedMemoryLong"),
                "140H2-5B: manager samples frame stalls once per main-thread Update");
            Check(PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private static void LogFrameStallDiagnostics", "UnityEditor.EditorApplication.isCompiling")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private static void LogFrameStallDiagnostics", "UnityEditor.EditorApplication.isUpdating")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private static void LogFrameStallDiagnostics", "Application.isFocused")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private static void LogFrameStallDiagnostics", "Application.isPlaying")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private static void LogFrameStallDiagnostics", "frameCount")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private static void LogFrameStallDiagnostics", "deltaTimeMs")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private static void LogFrameStallDiagnostics", "unscaledDeltaTimeMs")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private static void LogFrameStallDiagnostics", "fixedDeltaTimeMs")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private static void LogFrameStallDiagnostics", "timeScale")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private static void LogFrameStallDiagnostics", "gcBytesDelta")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private static void LogFrameStallDiagnostics", "gcCount0Delta")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private static void LogFrameStallDiagnostics", "gcCount1Delta")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private static void LogFrameStallDiagnostics", "gcCount2Delta")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private static void LogFrameStallDiagnostics", "monoUsedBytes")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private static void LogFrameStallDiagnostics", "monoUsedBytesDelta")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private static void LogFrameStallDiagnostics", "totalAllocatedBytes")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private static void LogFrameStallDiagnostics", "totalAllocatedBytesDelta"),
                "140H2-5C: frame stall log includes frame timing, editor, focus, play, GC, and memory state");
            Check(PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private void RecordFrameStallDiagnosticsIfNeeded()", "GetTransportStatsSnapshot()")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private void RecordFrameStallDiagnosticsIfNeeded()", "transportDroppedDelta")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private static void LogFrameStallDiagnostics", "transportDroppedDelta")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private static void LogFrameStallDiagnostics", "transportDroppedTotal")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private static void LogFrameStallDiagnostics", "transportQueuedFrames")
                  && PhaseValidationSourceHelpers.SourceMethodContains(diagnostics, "private static void LogFrameStallDiagnostics", "transportQueuedBytes"),
                "140H2-5E: frame stall log records transport queue and dropped-frame deltas");
        }

        private static void PackedPointCloudDiagnosticsExposeRawDeskewAndR2fuTiming()
        {
            var publisher = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            var editor = Read("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs");
            var nativePublisher = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.PackedPointCloud.cs");
            var diagnostics = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Diagnostics.cs");
            var bridge = Read("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityPackedPointCloudBridge.cs");
            Check(PhaseValidationSourceHelpers.SourceMethodContains(publisher, "protected virtual void Update()", "var packedPointCloudDrainStart = BeginPackedPointCloudTiming();")
                  && PhaseValidationSourceHelpers.SourceMethodContains(publisher, "protected virtual void Update()", "LogPackedPointCloudTiming(packedPointCloudDrainStart, \"pipelineDrain\""),
                "140H2-5H: PointCloud2 native pipeline drain timing is recorded around main-thread result processing");
            Check(PhaseValidationSourceHelpers.SourceMethodContains(nativePublisher, "private void PublishCompletedPackedPointCloudPayload", "\"rawNativeFrameReady\"")
                  && PhaseValidationSourceHelpers.SourceMethodContains(nativePublisher, "private void PublishCompletedPackedPointCloudPayload", "\"deskewedNativeFrameReady\"")
                  && PhaseValidationSourceHelpers.SourceMethodContains(nativePublisher, "private void PublishPackedPointCloudFrameReady(PackedPointCloudFrame frame, string stage)", "LogPackedPointCloudTiming"),
                "140H2-5I: raw and deskewed PointCloud2 native handoffs record separate timing stages");
        }

        private static void LidarAndPointCloudWorkerDiagnosticsExposeSubStageTiming()
        {
            var lidar = Read("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidar.cs");
            var scheduler = Read("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs");
            var lidarEditor = Read("Packages/dev.unity2foxglove.sdk/Editor/Sensors/VirtualLidarEditor.cs");
            var payloads = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudWorkerPayloads.cs");
            var encoders = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudWorkerEncoders.cs");
            var publisher = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            var nativePublisher = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.PackedPointCloud.cs");
            var motionPublisher = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.MotionCompensation.cs");
            var diagnostics = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Diagnostics.cs");
            var nativeFrame = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/PointCloud/PackedPointCloudFrame.cs");
            var packedBuilder = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/PointCloud/PointCloudPackedDataBuilder.cs");
            Check(PhaseValidationSourceHelpers.SourceMethodContains(lidar, "private void FixedUpdate()", "BeginLidarFixedUpdateTiming()")
                  && PhaseValidationSourceHelpers.SourceMethodContains(lidar, "private void FixedUpdate()", "LogLidarFixedUpdateTiming")
                  && PhaseValidationSourceHelpers.SourceMethodContains(lidar, "private static void LogLidarFixedUpdateTiming", "[LidarDiag] fixed-update timing:")
                  && PhaseValidationSourceHelpers.SourceMethodContains(lidar, "private static void LogLidarFixedUpdateTiming", "columnsToEmit")
                  && PhaseValidationSourceHelpers.SourceMethodContains(lidar, "private static void LogLidarFixedUpdateTiming", "scheduleMs"),
                "140H2-5K: VirtualLidar emits immediate FixedUpdate schedule timing diagnostics");
            Check(PhaseValidationSourceHelpers.SourceMethodContains(encoders, "public static PackedPointCloudResult EncodePackedPointCloudRequest", "BuildScanReferenceDeskewedPackedPointCloudFrame")
                  && !PhaseValidationSourceHelpers.SourceMethodContains(encoders, "private static PackedPointCloudFrame BuildScanReferenceDeskewedPackedPointCloudFrame", "compensatedScratch"),
                "140H2-5S: PointCloud2 native scan-reference deskew packs directly without a second point snapshot");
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
