// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Foxglove.Schemas.Video;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    public sealed class VideoFrameGeometryContractTests
    {
        [Fact]
        public void SidecarsUseTheByteCountOfTheirRawInputAndConversionFormats()
        {
            Assert.Equal(921600, new FfmpegH264EncoderOptions { Width = 640, Height = 480 }.FrameByteCount);
            Assert.Equal(921600, new FfmpegH265EncoderOptions { Width = 640, Height = 480 }.FrameByteCount);
            Assert.Equal(460800, new OpenH264EncoderOptions { Width = 640, Height = 480 }.FrameByteCount);
            var media = new MediaFoundationH264EncoderOptions { Width = 640, Height = 480 };
            Assert.Equal(921600, media.Rgb24FrameByteCount);
            Assert.Equal(460800, media.Nv12FrameByteCount);
        }

        [Fact]
        public void OverflowingGeometryFailsBeforeEncoderLaunch()
        {
            var limit = CameraVideoFrameGeometry.MaxDimension.ToString();
            var avc = new FfmpegH264EncoderOptions { Width = int.MaxValue, Height = int.MaxValue };
            var hevc = new FfmpegH265EncoderOptions { Width = int.MaxValue, Height = int.MaxValue };
            var media = new MediaFoundationH264EncoderOptions { Width = 50000, Height = 50000 };
            Assert.Equal(0, avc.FrameByteCount);
            Assert.Equal(0, hevc.FrameByteCount);
            Assert.Equal(0, media.Rgb24FrameByteCount);
            Assert.Equal(0, media.Nv12FrameByteCount);
            Assert.False(avc.Validate(out var avcError));
            Assert.False(hevc.Validate(out var hevcError));
            Assert.False(media.Validate(out var mediaError));
            Assert.Contains(limit, avcError);
            Assert.Contains(limit, hevcError);
            Assert.Contains(limit, mediaError);

            var folder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N")));
            try
            {
                var open = new OpenH264EncoderOptions
                {
                    Width = 50000, Height = 50000,
                    HelperExecutablePath = Path.Combine(folder.FullName, "missing.exe"),
                    OpenH264DllPath = Path.Combine(folder.FullName, "codec.dll")
                };
                File.WriteAllBytes(open.HelperExecutablePath, Array.Empty<byte>());
                File.WriteAllBytes(open.OpenH264DllPath, Array.Empty<byte>());
                Assert.Equal(0, open.FrameByteCount);
                Assert.False(open.Validate(out var openError));
                Assert.Contains(limit, openError);
                using var first = new FfmpegH264EncoderSidecar();
                using var second = new FfmpegH265EncoderSidecar();
                var missing = Path.Combine(folder.FullName, "nonexistent-ffmpeg.exe");
                Assert.False(first.Start(new FfmpegH264EncoderOptions { FfmpegPath = missing, Width = 50000, Height = 50000 }));
                Assert.False(second.Start(new FfmpegH265EncoderOptions { FfmpegPath = missing, Width = 50000, Height = 50000 }));
                Assert.Contains(limit, first.LastError);
                Assert.Contains(limit, second.LastError);
            }
            finally { folder.Delete(true); }
        }

        [Fact]
        public void InvalidFrameSizesRejectSubmissionsWithoutQueueing()
        {
            using var process = Process.GetCurrentProcess();
            foreach (var (encoder, format) in new (ICameraVideoEncoderSidecar, string)[]
            {
                (new FfmpegH264EncoderSidecar(), "RGB24"),
                (new FfmpegH265EncoderSidecar(), "RGB24"),
                (new OpenH264EncoderSidecar(), "I420"),
                (new MediaFoundationH264EncoderSidecar(), "RGB24")
            })
            {
                using (encoder)
                {
                    var media = encoder is MediaFoundationH264EncoderSidecar;
                    var target = encoder is FfmpegH264EncoderSidecar h264
                        ? (object)h264.Core
                        : encoder is FfmpegH265EncoderSidecar h265
                            ? h265.Core
                            : encoder;
                    const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
                    var active = target.GetType().GetField(media ? "_isRunning" : "_process", fields);
                    var options = target.GetType().GetField("_options", fields);
                    options.SetValue(target, null);
                    active.SetValue(target, media ? (object)true : process);
                    try
                    {
                        Assert.False(encoder.TrySubmitFrame(new byte[] { 1 }));
                        Assert.Contains("invalid " + format + " frame size", encoder.LastError);
                        Assert.Equal(0, encoder.InputQueueDepth);
                    }
                    finally { active.SetValue(target, media ? (object)false : null); }
                }
            }
        }

        [Fact]
        public void FfmpegPresetsRejectControlsAndAcceptOrdinaryNames()
        {
            Assert.False(new FfmpegH264EncoderOptions { Preset = "ultra\nfast" }.Validate(out var avcError));
            Assert.False(new FfmpegH265EncoderOptions { Preset = "ultra\u007ffast" }.Validate(out var hevcError));
            Assert.Contains("control characters", avcError);
            Assert.Contains("control characters", hevcError);
            Assert.True(new FfmpegH264EncoderOptions { Preset = "ultrafast" }.Validate(out _));
            Assert.True(new FfmpegH265EncoderOptions { Preset = "veryfast" }.Validate(out _));
        }

        [Fact]
        public void AnnexBBuilderOmitsNullAndEmptyNalsWithoutPadding()
        {
            var method = typeof(H264AccessUnitNormalizer).GetMethod("BuildAnnexB", BindingFlags.Static | BindingFlags.NonPublic);
            var nals = new byte[][] { null, Array.Empty<byte>(), new byte[] { 0x67 }, null, new byte[] { 0x65, 1 }, Array.Empty<byte>() };
            Assert.Equal(new byte[] { 0, 0, 0, 1, 0x67, 0, 0, 0, 1, 0x65, 1 },
                Assert.IsType<byte[]>(method.Invoke(null, new object[] { nals })));
        }
    }
}
