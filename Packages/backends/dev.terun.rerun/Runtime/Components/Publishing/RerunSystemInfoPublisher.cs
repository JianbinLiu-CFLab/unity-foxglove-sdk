// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Publishing
// Purpose: Publishes frame rate, memory use and a description of the device.

using System;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Unity;
using UnityEngine;
using UnityEngine.Profiling;

namespace Unity.RerunSDK.Unity.Publishers
{
    /// <summary>
    /// Publishes frame rate and memory use, and describes the device once per recording. Unity reports most memory
    /// values only in the Editor and in development builds; other builds leave them out.
    /// </summary>
    [AddComponentMenu("Rerun/Publishers/Rerun System Info Publisher")]
    public class RerunSystemInfoPublisher : RerunPublisherBase
    {
        private const string DefaultSystemEntityPath = "system";
        private const float DefaultRateHz = 0.2f;
        private const float MaximumRateHz = 5f;

        private RerunOutputSession _describedRecording;
        private int _lastFrame;
        private double _lastTime;
        private double _frameTimeMs;

        public RerunSystemInfoPublisher()
        {
            _publishRateHz = DefaultRateHz;
        }

        internal override string DefaultEntityPathOnEnable => DefaultSystemEntityPath;

        internal override float LimitPublishRate(float hz) => hz <= 0f ? MaximumRateHz : Mathf.Min(hz, MaximumRateHz);

        // The rate of the Manager is meant for sensors and far too high here.
        protected override void Reset()
        {
        }

        protected override void OnEnable()
        {
            if (string.IsNullOrEmpty(_entityPath))
                _entityPath = DefaultSystemEntityPath;
            _lastFrame = 0;
            base.OnEnable();
        }

        protected override void PublishNowCore(RerunManager manager, string entityPath)
        {
            if (_describedRecording != manager.RunningSession)
            {
                _describedRecording = manager.RunningSession;
                manager.LogText(RerunEntityPath.Child(entityPath, "info"), DescribeDevice());
            }

            MeasureFrameTime();
            if (_frameTimeMs > 0)
            {
                manager.LogScalar(RerunEntityPath.Child(entityPath, "fps"), 1000.0 / _frameTimeMs);
                manager.LogScalar(RerunEntityPath.Child(entityPath, "frame_time_ms"), _frameTimeMs);
            }
            LogMegabytes(manager, RerunEntityPath.Child(entityPath, "gc_memory_mb"), GC.GetTotalMemory(false));
            LogMegabytes(manager, RerunEntityPath.Child(entityPath, "mono_used_mb"), Profiler.GetMonoUsedSizeLong());
            LogMegabytes(manager, RerunEntityPath.Child(entityPath, "allocated_mb"), Profiler.GetTotalAllocatedMemoryLong());
            LogMegabytes(manager, RerunEntityPath.Child(entityPath, "reserved_mb"), Profiler.GetTotalReservedMemoryLong());
        }

        /// The average since the last publish says more than the single frame it falls into.
        private void MeasureFrameTime()
        {
            var frame = Time.frameCount;
            var time = Time.realtimeSinceStartupAsDouble;
            if (_lastFrame == 0)
                _frameTimeMs = Time.unscaledDeltaTime * 1000.0;
            else if (frame > _lastFrame)
                _frameTimeMs = (time - _lastTime) * 1000.0 / (frame - _lastFrame);
            else
                return;
            _lastFrame = frame;
            _lastTime = time;
        }

        private static void LogMegabytes(RerunManager manager, string entityPath, long bytes)
        {
            if (bytes > 0)
                manager.LogScalar(entityPath, bytes / (1024.0 * 1024.0));
        }

        private static string DescribeDevice() => string.Join("\n",
            $"Application: {Application.productName} {Application.version} on {Application.platform}",
            $"Unity: {Application.unityVersion}",
            $"System: {SystemInfo.operatingSystem}",
            $"Device: {SystemInfo.deviceModel}",
            $"Processor: {SystemInfo.processorType} ({SystemInfo.processorCount} threads)",
            $"Memory: {SystemInfo.systemMemorySize} MB",
            $"Graphics: {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsMemorySize} MB, "
                + $"{SystemInfo.graphicsDeviceType})");
    }
}
