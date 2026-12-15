// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Behavioral tests for video encoder sidecar timestamped contract, hard-stop vs tail-dispose queue hygiene, bounded stderr reading, and compressed camera builders.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Foxglove.Schemas;
using Foxglove.Schemas.Video;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    public sealed class VideoSidecarContractBehaviorTests
    {
        [Fact]
        public void AllVideoEncoderSidecarsImplementTimestampedContractAndExposeStderrCapOptions()
        {
            var sidecars = new ICameraVideoEncoderSidecar[]
            {
                new FfmpegH264EncoderSidecar(),
                new FfmpegH265EncoderSidecar(),
                new OpenH264EncoderSidecar(),
                new MediaFoundationH264EncoderSidecar()
            };

            try
            {
                foreach (var sidecar in sidecars)
                {
                    Assert.IsAssignableFrom<ITimestampedCameraVideoEncoderSidecar>(sidecar);
                }
            }
            finally
            {
                foreach (var sidecar in sidecars)
                    sidecar.Dispose();
            }

            Assert.True(new FfmpegH264EncoderOptions().MaxStderrLineBytes > 0);
            Assert.True(new FfmpegH265EncoderOptions().MaxStderrLineBytes > 0);
            Assert.True(new OpenH264EncoderOptions().MaxStderrLineBytes > 0);

            var unit = new EncodedVideoAccessUnit(new byte[] { 0, 0, 0, 1, 0x65 }, 9_876_543_210UL);
            Assert.Equal(9_876_543_210UL, unit.TimestampNs);
            Assert.Equal(5, unit.Data.Length);
        }

        [Fact]
        public void VideoSidecarHardStopClearsQueuedOutputWhileTailDisposePreservesQueuedAccessUnits()
        {
            VerifySidecarStopAndDisposeQueueContract(
                () => new FfmpegH264EncoderSidecar(),
                sidecar => ((FfmpegH264EncoderSidecar)sidecar).Stop(),
                sidecar => ((FfmpegH264EncoderSidecar)sidecar).OutputQueueDepth);

            VerifySidecarStopAndDisposeQueueContract(
                () => new FfmpegH265EncoderSidecar(),
                sidecar => ((FfmpegH265EncoderSidecar)sidecar).Stop(),
                sidecar => ((FfmpegH265EncoderSidecar)sidecar).OutputQueueDepth);

            VerifySidecarStopAndDisposeQueueContract(
                () => new OpenH264EncoderSidecar(),
                sidecar => ((OpenH264EncoderSidecar)sidecar).Stop(),
                sidecar => ReadPrivateSidecarOutputCount(sidecar));

            VerifySidecarStopAndDisposeQueueContract(
                () => new MediaFoundationH264EncoderSidecar(),
                sidecar => ((MediaFoundationH264EncoderSidecar)sidecar).Start(
                    new MediaFoundationH264EncoderOptions { Width = 0, Height = 0 }),
                sidecar => ((MediaFoundationH264EncoderSidecar)sidecar).OutputQueueDepth);
        }

        [Fact]
        public async Task VideoSidecarDiagnosticStreamReaderBoundsOversizedStderrLines()
        {
            var sidecarTypes = new[]
            {
                typeof(FfmpegH264EncoderSidecar),
                typeof(FfmpegH265EncoderSidecar),
                typeof(OpenH264EncoderSidecar)
            };

            var longLine = new string('E', 120) + "\nshort\n";
            var payload = Encoding.UTF8.GetBytes(longLine);

            foreach (var sidecarType in sidecarTypes)
            {
                var readerMethod = sidecarType.GetMethod(
                    "ReadBoundedDiagnosticStream",
                    BindingFlags.Static | BindingFlags.NonPublic);
                Assert.NotNull(readerMethod);

                var lines = new List<string>();
                Action<string> capture = line => lines.Add(line);
                using var stream = new MemoryStream(payload);
                var task = (Task)readerMethod.Invoke(
                    null,
                    new object[] { stream, capture, CancellationToken.None, 32, 32 });
                await task;

                Assert.Equal(2, lines.Count);
                Assert.EndsWith("[truncated]", lines[0], StringComparison.Ordinal);
                Assert.True(lines[0].Length <= 32 + " [truncated]".Length);
                Assert.Equal("short", lines[1]);
            }
        }

        [Fact]
        public void CompressedCameraBuildersConvertUnixTimestampsConsistentlyWithProtoBuilderUtil()
        {
            const ulong sampleNs = 1_712_345_678_901_234_567UL;
            var expected = FoxgloveProtoBuilderUtil.ToTimestamp(sampleNs);

            var image = CameraCompressedImageBuilder.Create(sampleNs, "cam_front", new byte[] { 0xFF, 0xD8 }, "jpeg");
            Assert.Equal(expected.Seconds, image.Timestamp.Seconds);
            Assert.Equal(expected.Nanos, image.Timestamp.Nanos);
            Assert.Equal("cam_front", image.FrameId);
            Assert.Equal("jpeg", image.Format);

            var video = CameraCompressedVideoBuilder.Create(sampleNs, "cam_front", new byte[] { 0, 0, 0, 1, 0x65 }, "h264");
            Assert.Equal(expected.Seconds, video.Timestamp.Seconds);
            Assert.Equal(expected.Nanos, video.Timestamp.Nanos);
            Assert.Equal("cam_front", video.FrameId);
            Assert.Equal("h264", video.Format);

            var zeroImage = CameraCompressedImageBuilder.Create(0UL, "cam_zero", Array.Empty<byte>(), "jpeg");
            Assert.Equal(0, zeroImage.Timestamp.Seconds);
            Assert.Equal(0, zeroImage.Timestamp.Nanos);
        }

        private static void VerifySidecarStopAndDisposeQueueContract(
            Func<ITimestampedCameraVideoEncoderSidecar> buildSidecar,
            Action<ITimestampedCameraVideoEncoderSidecar> triggerHardStop,
            Func<ITimestampedCameraVideoEncoderSidecar, int> readOutputDepth)
        {
            var hardStopInstance = buildSidecar();
            try
            {
                SeedPendingAccessUnitForStopTest(hardStopInstance, new byte[] { 1, 2, 3 }, 111_000UL);
                SeedPendingAccessUnitForStopTest(hardStopInstance, new byte[] { 4, 5, 6 }, 222_000UL);
                Assert.Equal(2, readOutputDepth(hardStopInstance));

                triggerHardStop(hardStopInstance);

                Assert.Equal(0, readOutputDepth(hardStopInstance));
                Assert.False(hardStopInstance.TryDequeueEncodedAccessUnit(out _));
            }
            finally
            {
                hardStopInstance.Dispose();
            }

            var tailDisposeInstance = buildSidecar();
            SeedPendingAccessUnitForStopTest(tailDisposeInstance, new byte[] { 7, 8, 9 }, 333_000UL);
            Assert.Equal(1, readOutputDepth(tailDisposeInstance));

            tailDisposeInstance.Dispose();

            Assert.Equal(1, readOutputDepth(tailDisposeInstance));
            Assert.True(tailDisposeInstance.TryDequeueEncodedAccessUnit(out var drained));
            Assert.Equal(333_000UL, drained.TimestampNs);
            Assert.Equal(new byte[] { 7, 8, 9 }, drained.Data);
            Assert.Equal(0, readOutputDepth(tailDisposeInstance));
        }

        private static void SeedPendingAccessUnitForStopTest(
            ITimestampedCameraVideoEncoderSidecar sidecar,
            byte[] payload,
            ulong timestampNs)
        {
            var type = sidecar.GetType();
            var queueField = type.GetField("_outputAccessUnits", BindingFlags.Instance | BindingFlags.NonPublic);
            var countField = type.GetField("_outputCount", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(queueField);
            Assert.NotNull(countField);

            var queue = (ConcurrentQueue<EncodedVideoAccessUnit>)queueField.GetValue(sidecar);
            queue.Enqueue(new EncodedVideoAccessUnit(payload, timestampNs));
            countField.SetValue(sidecar, (int)countField.GetValue(sidecar) + 1);
        }

        private static int ReadPrivateSidecarOutputCount(ITimestampedCameraVideoEncoderSidecar sidecar)
        {
            var countField = sidecar.GetType().GetField("_outputCount", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(countField);
            return (int)countField.GetValue(sidecar);
        }
    }
}
