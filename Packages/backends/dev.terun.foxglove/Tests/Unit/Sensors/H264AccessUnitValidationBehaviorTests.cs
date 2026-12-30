// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Runtime behavior tests for H.264 Annex-B access-unit validation used by OpenH264 executable checking and sidecar packetization.

using System;
using System.Diagnostics;
using Foxglove.Schemas.Video;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    public sealed class H264AccessUnitValidationBehaviorTests
    {
        [Fact]
        public void AcceptsKeyFrameWithSpsPpsAndIdrAndRejectsIncompleteOrNonVclPayloads()
        {
            var sps = new byte[] { 0x00, 0x00, 0x00, 0x01, 0x67, 0x42, 0x00, 0x0A };
            var pps = new byte[] { 0x00, 0x00, 0x00, 0x01, 0x68, 0xCE, 0x38, 0x80 };
            var idr = new byte[] { 0x00, 0x00, 0x00, 0x01, 0x65, 0x88, 0x84, 0x00 };
            var nonIdrSlice = new byte[] { 0x00, 0x00, 0x00, 0x01, 0x41, 0x9A, 0x24, 0x00 };

            Assert.True(H264AnnexBAccessUnitPacketizer.LooksLikeDecodableH264AccessUnit(Concat(sps, pps, idr)));
            Assert.True(H264AnnexBAccessUnitPacketizer.LooksLikeDecodableH264AccessUnit(nonIdrSlice));
            Assert.False(H264AnnexBAccessUnitPacketizer.LooksLikeDecodableH264AccessUnit(Array.Empty<byte>()));
            Assert.False(H264AnnexBAccessUnitPacketizer.LooksLikeDecodableH264AccessUnit(Concat(sps, pps)));
            Assert.False(H264AnnexBAccessUnitPacketizer.LooksLikeDecodableH264AccessUnit(idr));
            Assert.False(H264AnnexBAccessUnitPacketizer.LooksLikeDecodableH264AccessUnit(Concat(sps, idr)));
            Assert.False(H264AnnexBAccessUnitPacketizer.LooksLikeDecodableH264AccessUnit(Concat(pps, idr)));
            Assert.False(H264AnnexBAccessUnitPacketizer.LooksLikeDecodableH264AccessUnit(new byte[] { 0x11, 0x22, 0x33, 0x44 }));
        }

        private static byte[] Concat(params byte[][] parts)
        {
            var total = 0;
            foreach (var part in parts)
                total += part.Length;
            var buffer = new byte[total];
            var offset = 0;
            foreach (var part in parts)
            {
                Buffer.BlockCopy(part, 0, buffer, offset, part.Length);
                offset += part.Length;
            }
            return buffer;
        }

#if !UNITY2FOXGLOVE_ROS2_FOR_UNITY
        private static MediaFoundationH264EncoderOptions CreateNativeSmokeOptions()
            => new MediaFoundationH264EncoderOptions { Width = 640, Height = 480, FrameRate = 30, BitrateKbps = 4000, KeyframeInterval = 30, MaxOutputQueue = 64 };

        private static bool IsMissingMediaFoundationEncoderError(string error)
            => error != null
               && error.IndexOf("Could not create the Windows Media Foundation H.264 encoder MFT.", StringComparison.OrdinalIgnoreCase) >= 0
               && error.IndexOf("HRESULT=0x80040154", StringComparison.OrdinalIgnoreCase) >= 0;

        [WindowsMediaFoundationSmokeFact]
        public void MediaFoundationNativeSmokeProducesLowLatencyAccessUnits()
        {
            var options = CreateNativeSmokeOptions();
            var pendingBefore = CameraVideoSidecarRetirementRegistry.PendingCountForTests;
            try
            {
                using (var sidecar = new MediaFoundationH264EncoderSidecar())
                {
                    if (!sidecar.Start(options))
                        Assert.Fail("Native H.264 start failed: " + sidecar.LastError);

                    var frame = new byte[options.Rgb24FrameByteCount];
                    for (var i = 0; i < frame.Length; i += 3) { frame[i] = 32; frame[i + 1] = 128; frame[i + 2] = 32; }
                    var accessUnits = 0;
                    var firstOutputAfterInput = -1;
                    for (var i = 0; i < 60; i++)
                    {
                        var deadline = Stopwatch.GetTimestamp() + (long)(200 * (double)Stopwatch.Frequency / 1000.0);
                        var submitted = false;
                        while (!submitted && Stopwatch.GetTimestamp() < deadline)
                        {
                            if (sidecar.InputQueueDepth < sidecar.MaxInputQueue)
                                submitted = sidecar.TrySubmitFrame(frame, (ulong)(i + 1));
                            if (!submitted)
                                System.Threading.Thread.Sleep(1);
                        }
                        Assert.True(submitted, "Native H.264 frame submit failed: " + sidecar.LastError);

                        deadline = Stopwatch.GetTimestamp() + (long)(200 * (double)Stopwatch.Frequency / 1000.0);
                        while (Stopwatch.GetTimestamp() < deadline)
                        {
                            var drained = false;
                            while (sidecar.TryDequeueAccessUnit(out _))
                            {
                                drained = true;
                                if (firstOutputAfterInput < 0) firstOutputAfterInput = i + 1;
                                accessUnits++;
                            }
                            if (drained || firstOutputAfterInput >= 0)
                                break;
                            System.Threading.Thread.Sleep(1);
                        }
                    }
                    var finalDeadline = Stopwatch.GetTimestamp() + (long)(2000 * (double)Stopwatch.Frequency / 1000.0);
                    while (Stopwatch.GetTimestamp() < finalDeadline && accessUnits < 60)
                    {
                        while (sidecar.TryDequeueAccessUnit(out _))
                        {
                            if (firstOutputAfterInput < 0) firstOutputAfterInput = 60;
                            accessUnits++;
                        }
                        System.Threading.Thread.Sleep(1);
                    }
                    Assert.True(accessUnits >= 57, $"Expected >=57 access units, got {accessUnits}");
                    Assert.InRange(firstOutputAfterInput, 1, 3);
                    Assert.Equal(0L, sidecar.DroppedInputFrames);
                }
            }
            finally
            {
                Assert.Equal(pendingBefore, CameraVideoSidecarRetirementRegistry.PendingCountForTests);
            }
        }

        private sealed class WindowsMediaFoundationSmokeFactAttribute : FactAttribute
        {
            public WindowsMediaFoundationSmokeFactAttribute()
            {
                if (!System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows))
                {
                    Skip = "Windows Media Foundation native smoke requires Windows.";
                    return;
                }
                if (!string.Equals(Environment.GetEnvironmentVariable("TERUN_RUN_MF_SMOKE"), "1", StringComparison.Ordinal))
                {
                    Skip = "Opt-in via TERUN_RUN_MF_SMOKE=1 (invoked by run_ci.py --only mediafoundation-native-smoke).";
                    return;
                }
                var pendingBefore = CameraVideoSidecarRetirementRegistry.PendingCountForTests;
                string missingError = null;
                using (var sidecar = new MediaFoundationH264EncoderSidecar())
                {
                    if (!sidecar.Start(CreateNativeSmokeOptions()) && IsMissingMediaFoundationEncoderError(sidecar.LastError))
                        missingError = sidecar.LastError;
                }
                var pendingAfter = CameraVideoSidecarRetirementRegistry.PendingCountForTests;
                if (pendingAfter != pendingBefore)
                    throw new InvalidOperationException($"Media Foundation probe leaked pending retirement entries: before={pendingBefore}, after={pendingAfter}");
                if (missingError != null)
                    Skip = "NATIVE_SMOKE_SKIPPED: " + missingError;
            }
        }
#endif
    }
}
