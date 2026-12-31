// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 173-079 runtime review regression checks.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Numerics;
using Foxglove.Schemas;
using Foxglove.Schemas.Video;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Sensors.Lidar;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{


public sealed partial class SensorCameraPoseDrainTests
    {
        [Fact]
        public void VideoDrainUsesAStablePerTickBudget()
        {
            var session = new CameraVideoSidecarSession();
            var sidecar = new FakeVideoSidecar(5);
            typeof(CameraVideoSidecarSession)
                .GetField("_sidecar", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(session, sidecar);
            typeof(CameraVideoSidecarSession)
                .GetField("_mode", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(session, CameraOutputMode.H264Ffmpeg);

            var published = new List<ulong>();
            Assert.True(session.TryDrain(
                () => 900UL,
                (_, timestamp, _) => published.Add(timestamp),
                null));
            Assert.Equal(4, published.Count);
            Assert.Equal(1, sidecar.Remaining);

            Assert.True(session.TryDrain(
                () => 900UL,
                (_, timestamp, _) => published.Add(timestamp),
                null));
            Assert.Equal(5, published.Count);
            Assert.Equal(0, sidecar.Remaining);
        }

        [Fact]
        public void VideoDrainCountsTimestampedUnitsWithoutTimestampsAgainstBudget()
        {
            var session = new CameraVideoSidecarSession();
            var sidecar = new FakeTimestampedVideoSidecar(new[]
            {
                new EncodedVideoAccessUnit(new byte[] { 1 }, 0UL),
                new EncodedVideoAccessUnit(new byte[] { 2 }, 0UL),
                new EncodedVideoAccessUnit(new byte[] { 3 }, 0UL),
                new EncodedVideoAccessUnit(new byte[] { 4 }, 400UL),
                new EncodedVideoAccessUnit(new byte[] { 5 }, 500UL)
            });
            typeof(CameraVideoSidecarSession)
                .GetField("_sidecar", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(session, sidecar);
            typeof(CameraVideoSidecarSession)
                .GetField("_mode", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(session, CameraOutputMode.H264Ffmpeg);

            var published = new List<ulong>();
            Assert.True(session.TryDrain(
                () => 900UL,
                (_, timestamp, _) => published.Add(timestamp),
                null,
                maxAccessUnits: 4));
            Assert.Equal(new[] { 400UL }, published);
            Assert.Equal(1, sidecar.Remaining);

            Assert.True(session.TryDrain(
                () => 900UL,
                (_, timestamp, _) => published.Add(timestamp),
                null,
                maxAccessUnits: 4));
            Assert.Equal(new[] { 400UL, 500UL }, published);
            Assert.Equal(0, sidecar.Remaining);
        }

        [Fact]
        public void RetiredReadbackTrackerReleasesEachGenerationAfterItsOwnDrain()
        {
            var tracker = new CameraReadbackGenerationTracker();
            tracker.Register(1);
            tracker.Register(1);
            tracker.Register(2);

            Assert.True(tracker.HasPending(1));
            Assert.False(tracker.Complete(1));
            Assert.True(tracker.HasPending(1));
            Assert.True(tracker.Complete(1));
            Assert.False(tracker.HasPending(1));
            Assert.True(tracker.HasPending(2));
            Assert.True(tracker.Complete(2));
            Assert.False(tracker.HasPending(2));
        }

        [Fact]
        public void CameraReadbackResizeKeepsOldGenerationUntilItsCallbackDrains()
        {
            var tracker = new CameraReadbackGenerationTracker();
            tracker.Register(10);
            Assert.False(tracker.IsDrained(10));

            var currentGeneration = 11;
            tracker.Register(currentGeneration);
            Assert.False(CameraCaptureGenerationPolicy.Accepts(
                destroyed: false,
                active: true,
                callbackGeneration: 10,
                currentGeneration: currentGeneration));
            Assert.False(tracker.IsDrained(10));

            Assert.True(tracker.Complete(10));
            Assert.True(tracker.IsDrained(10));
            Assert.True(tracker.HasPending(currentGeneration));
            Assert.True(CameraCaptureGenerationPolicy.Accepts(
                destroyed: false,
                active: true,
                callbackGeneration: currentGeneration,
                currentGeneration: currentGeneration));
        }

        [Theory]
        [InlineData(true, true, false, false, true)]
        [InlineData(true, true, true, false, true)]
        [InlineData(true, false, false, true, false)]
        [InlineData(false, false, true, true, true)]
        [InlineData(false, false, true, false, false)]
        [InlineData(false, false, false, true, false)]
        public void CameraInfoProjectionPolicyUsesPublishedImageAuthority(
            bool hasImageSourceCamera,
            bool imageSourceIsOrthographic,
            bool autoFromCamera,
            bool fallbackSourceIsOrthographic,
            bool expected)
        {
            Assert.Equal(
                expected,
                CameraInfoProjectionPolicy.ShouldSuppressOrthographic(
                    hasImageSourceCamera,
                    imageSourceIsOrthographic,
                    autoFromCamera,
                    fallbackSourceIsOrthographic));
        }

        [Fact]
        public void CameraInfoAuthoritySelectsOneImageCameraSnapshotForAllCalibrationFields()
        {
            var imageCamera = new CameraAuthorityProbe(1920, 1080, 900, 901, 960, 540, false);
            var configuredCamera = new CameraAuthorityProbe(640, 480, 300, 301, 320, 240, false);

            var selected = CameraInfoAuthorityPolicy.Select(true, imageCamera, configuredCamera);

            Assert.Equal(imageCamera.Width, selected.Width);
            Assert.Equal(imageCamera.Height, selected.Height);
            Assert.Equal(imageCamera.Fx, selected.Fx);
            Assert.Equal(imageCamera.Fy, selected.Fy);
            Assert.Equal(imageCamera.Cx, selected.Cx);
            Assert.Equal(imageCamera.Cy, selected.Cy);
        }

        [Fact]
        public void CameraInfoFallbackRetriesAfterAnInitiallyUnavailableCamera()
        {
            var resolved = false;
            var cached = default(CameraAuthorityProbe);
            var available = false;

            var first = CameraInfoAuthorityPolicy.ResolveFallback(
                ref cached,
                ref resolved,
                () => available
                    ? new CameraAuthorityProbe(640, 480, 300, 301, 320, 240, false)
                    : default,
                probe => probe.Width != 0);

            Assert.Equal(0U, first.Width);
            Assert.False(resolved);

            available = true;
            var second = CameraInfoAuthorityPolicy.ResolveFallback(
                ref cached,
                ref resolved,
                () => new CameraAuthorityProbe(640, 480, 300, 301, 320, 240, false),
                probe => probe.Width != 0);

            Assert.Equal(640U, second.Width);
            Assert.True(resolved);
        }

        [Fact]
        public void LidarTransformAuthorityUsesSensorPoseInsteadOfPublisherPose()
        {
            var selected = SensorTransformAuthorityPolicy.Select(
                sensorTransform: 1,
                publisherTransform: 100,
                isValid: value => value > 0);

            Assert.Equal(1, selected);
            Assert.Equal(
                100,
                SensorTransformAuthorityPolicy.Select(0, 100, value => value > 0));
        }

        [Fact]
        public void VirtualLidarPlayModeWarningIsLimitedToOnePerEnable()
        {
            var gate = new PlayModeConfigurationWarningGate();
            Assert.True(gate.TryIssue(true));
            Assert.False(gate.TryIssue(true));
            gate.Reset();
            Assert.True(gate.TryIssue(true));
        }

        [Fact]
        public void VirtualLidarRuntimeConfigurationRemainsStableUntilTheNextEnableCycle()
        {
            var active = new LidarRuntimeConfiguration(
                "scan-a",
                50f,
                7,
                publishEmptyFrames: false,
                logPerformanceDiagnostics: false,
                maxRaycastCommandsPerFixedUpdate: 6144,
                syntheticReflectivity: 0.25f,
                syntheticIntensity: 0.75f);

            var editedFrameId = "scan-b";
            var editedMaxRange = 10f;

            Assert.Equal("scan-a", active.FrameId);
            Assert.Equal(50f, active.MaxRangeMeters);
            Assert.Equal(7, active.LayerMaskValue);
            Assert.Equal(6144, active.MaxRaycastCommandsPerFixedUpdate);

            var refreshed = new LidarRuntimeConfiguration(
                editedFrameId,
                editedMaxRange,
                3,
                publishEmptyFrames: true,
                logPerformanceDiagnostics: true,
                maxRaycastCommandsPerFixedUpdate: 1024,
                syntheticReflectivity: 0.5f,
                syntheticIntensity: 0.5f);

            Assert.Equal("scan-b", refreshed.FrameId);
            Assert.Equal(10f, refreshed.MaxRangeMeters);
            Assert.True(refreshed.PublishEmptyFrames);
            Assert.True(refreshed.LogPerformanceDiagnostics);
            Assert.Equal(1024, refreshed.MaxRaycastCommandsPerFixedUpdate);
        }

        [Fact]
        public void LidarConfigurationLifecycleRequiresReenableToApplyEditedValues()
        {
            var lifecycle = new LidarRuntimeConfigurationLifecycle();
            var initial = new LidarRuntimeConfiguration(
                "initial", 50f, 1, false, false, 256, 1f, 1f);
            var edited = new LidarRuntimeConfiguration(
                "edited", 10f, 2, true, true, 512, 0.5f, 0.5f);

            lifecycle.Activate(initial);
            Assert.True(lifecycle.IsActive);
            Assert.Equal("initial", lifecycle.Configuration.FrameId);
            lifecycle.Deactivate();
            Assert.False(lifecycle.IsActive);
            lifecycle.Activate(edited);
            Assert.Equal("edited", lifecycle.Configuration.FrameId);
        }

        /// <summary>CameraVideoSidecarSession.Stop drains queued access units both before and after disposing the sidecar.</summary>
        [Fact]
        public void StopDrainsQueuedAccessUnitsBeforeAndAfterSidecarDispose()
        {
            var events = new List<string>();
            var session = new CameraVideoSidecarSession();
            var sidecar = new StopOrderVideoSidecar(events);
            typeof(CameraVideoSidecarSession)
                .GetField("_sidecar", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(session, sidecar);

            session.Stop(() => events.Add("drain"));

            Assert.Equal(new[] { "drain", "dispose", "drain" }, events);
        }

        private sealed class StopOrderVideoSidecar : ICameraVideoEncoderSidecar
        {
            private readonly List<string> _events;
            internal StopOrderVideoSidecar(List<string> events) => _events = events;
            public bool IsRunning => true;
            public int OutputQueueDepth => 0;
            public int MaxOutputQueue => 1;
            public int InputQueueDepth => 0;
            public int MaxInputQueue => 1;
            public string LastDiagnosticLine => "";
            public string LastError => "";
            public bool TrySubmitFrame(byte[] frame) => true;
            public bool TryDequeueAccessUnit(out byte[] accessUnit)
            {
                accessUnit = null;
                return false;
            }
            public void Dispose() => _events.Add("dispose");
        }

    }
}
