// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Behavioral tests for video encoder sidecar timestamped contract, hard-stop vs tail-dispose queue hygiene, bounded stderr reading, and compressed camera builders.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Foxglove.Schemas;
using Foxglove.Schemas.Video;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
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
            const int configuredMaxBytes = 32;
            var expectedTruncatedLine = new string('E', configuredMaxBytes) + " [truncated]";

            await VerifySidecarProcessStderrConsumption(
                sidecarFactory: () => new FfmpegH264EncoderSidecar(),
                optionsFactory: () => new FfmpegH264EncoderOptions
                {
                    Width = 2,
                    Height = 2,
                    MaxStderrLineBytes = configuredMaxBytes,
                    MaxStderrRetainedBytes = configuredMaxBytes
                },
                startStderrReader: (sidecar, process, token, _) =>
                {
                    var core = ((FfmpegH264EncoderSidecar)sidecar).Core;
                    var method = core.GetType().GetMethod(
                        "RunStderrReader",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    Assert.NotNull(method);
                    return (Task)method.Invoke(core, new object[] { process, token });
                },
                readLastDiagnostic: sidecar => ((FfmpegH264EncoderSidecar)sidecar).LastStderrLine,
                expectedTruncatedLine: expectedTruncatedLine,
                expectedFollowUpLine: "short_after_truncation");

            await VerifySidecarProcessStderrConsumption(
                sidecarFactory: () => new FfmpegH265EncoderSidecar(),
                optionsFactory: () => new FfmpegH265EncoderOptions
                {
                    Width = 2,
                    Height = 2,
                    MaxStderrLineBytes = configuredMaxBytes,
                    MaxStderrRetainedBytes = configuredMaxBytes
                },
                startStderrReader: (sidecar, process, token, _) =>
                {
                    var core = ((FfmpegH265EncoderSidecar)sidecar).Core;
                    var method = core.GetType().GetMethod(
                        "RunStderrReader",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    Assert.NotNull(method);
                    return (Task)method.Invoke(core, new object[] { process, token });
                },
                readLastDiagnostic: sidecar => ((FfmpegH265EncoderSidecar)sidecar).LastStderrLine,
                expectedTruncatedLine: expectedTruncatedLine,
                expectedFollowUpLine: "short_after_truncation");

            await VerifySidecarProcessStderrConsumption(
                sidecarFactory: () => new OpenH264EncoderSidecar(),
                optionsFactory: () => new OpenH264EncoderOptions
                {
                    Width = 2,
                    Height = 2,
                    MaxStderrLineBytes = configuredMaxBytes,
                    MaxStderrRetainedBytes = configuredMaxBytes
                },
                startStderrReader: (sidecar, process, token, sessionId) =>
                {
                    var method = typeof(OpenH264EncoderSidecar).GetMethod(
                        "RunStderrReaderForSession",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    Assert.NotNull(method);
                    return (Task)method.Invoke(sidecar, new object[] { process, token, sessionId });
                },
                readLastDiagnostic: sidecar => ((OpenH264EncoderSidecar)sidecar).LastDiagnosticLine,
                expectedTruncatedLine: expectedTruncatedLine,
                expectedFollowUpLine: "short_after_truncation");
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

        private static object UnwrapCore(object sidecar)
            => sidecar is FfmpegH264EncoderSidecar h264
                ? (object)h264.Core
                : sidecar is FfmpegH265EncoderSidecar h265
                    ? h265.Core
                    : sidecar;

        private static void SeedPendingAccessUnitForStopTest(
            ITimestampedCameraVideoEncoderSidecar sidecar,
            byte[] payload,
            ulong timestampNs)
        {
            var target = UnwrapCore(sidecar);
            var type = target.GetType();
            var queueField = type.GetField("_outputAccessUnits", BindingFlags.Instance | BindingFlags.NonPublic);
            var countField = type.GetField("_outputCount", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(queueField);
            Assert.NotNull(countField);

            var queue = (ConcurrentQueue<EncodedVideoAccessUnit>)queueField.GetValue(target);
            queue.Enqueue(new EncodedVideoAccessUnit(payload, timestampNs));
            countField.SetValue(target, (int)countField.GetValue(target) + 1);
        }

        private static int ReadPrivateSidecarOutputCount(ITimestampedCameraVideoEncoderSidecar sidecar)
        {
            var countField = sidecar.GetType().GetField("_outputCount", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(countField);
            return (int)countField.GetValue(sidecar);
        }

        private static async Task VerifySidecarProcessStderrConsumption(
            Func<ICameraVideoEncoderSidecar> sidecarFactory,
            Func<object> optionsFactory,
            Func<ICameraVideoEncoderSidecar, Process, CancellationToken, long, Task> startStderrReader,
            Func<ICameraVideoEncoderSidecar, string> readLastDiagnostic,
            string expectedTruncatedLine,
            string expectedFollowUpLine)
        {
            var tempDir = Path.Combine(
                Path.GetTempPath(),
                "u2f-sidecar-stderr-contract-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            Process process = null;
            using var stopCts = new CancellationTokenSource();
            using var sidecar = sidecarFactory();
            try
            {
                var childDll = Path.Combine(tempDir, "StderrEmitterChild.dll");
                File.WriteAllBytes(childDll, StderrEmitterChildAssembly.Value);
                File.WriteAllText(
                    Path.ChangeExtension(childDll, ".runtimeconfig.json"),
                    "{\"runtimeOptions\":{\"tfm\":\"net10.0\",\"framework\":{\"name\":\"Microsoft.NETCore.App\",\"version\":\"10.0.0\"}}}");

                var startInfo = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
                {
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                startInfo.ArgumentList.Add(childDll);
                startInfo.ArgumentList.Add(expectedFollowUpLine);

                process = Process.Start(startInfo);
                Assert.NotNull(process);

                var target = UnwrapCore(sidecar);
                var type = target.GetType();
                const long sessionId = 42L;
                type.GetField("_options", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(target, optionsFactory());
                type.GetField("_process", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(target, process);
                type.GetField("_sessionId", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(target, sessionId);

                var stderrTask = startStderrReader(sidecar, process, stopCts.Token, sessionId);
                Assert.Equal(
                    "FIRST_STDERR_SENT",
                    await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)));

                Assert.True(
                    SpinWait.SpinUntil(
                        () => string.Equals(readLastDiagnostic(sidecar), expectedTruncatedLine, StringComparison.Ordinal),
                        TimeSpan.FromSeconds(5)),
                    $"Sidecar {type.Name} did not publish bounded truncated stderr line. Actual: '{readLastDiagnostic(sidecar)}'");

                await process.StandardInput.WriteLineAsync("NEXT");
                await process.StandardInput.FlushAsync();

                await stderrTask.WaitAsync(TimeSpan.FromSeconds(10));
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));

                Assert.Equal(expectedFollowUpLine, readLastDiagnostic(sidecar));
            }
            finally
            {
                stopCts.Cancel();
                if (process != null)
                {
                    try { if (!process.HasExited) process.Kill(); } catch (InvalidOperationException) { }
                    try { process.WaitForExit(5000); } catch (InvalidOperationException) { }
                    process.Dispose();
                }

                var target = UnwrapCore(sidecar);
                target.GetType().GetField("_process", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(target, null);
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        private static readonly Lazy<byte[]> StderrEmitterChildAssembly = new Lazy<byte[]>(() =>
        {
            const string source = @"
using System;
internal static class StderrEmitterProgram
{
    public static int Main(string[] args)
    {
        var followUp = args.Length > 0 ? args[0] : ""short"";
        Console.Error.Write(new string('E', 240) + ""\n"");
        Console.Error.Flush();
        Console.Out.WriteLine(""FIRST_STDERR_SENT"");
        Console.Out.Flush();
        Console.In.ReadLine();
        Console.Error.Write(followUp + ""\n"");
        Console.Error.Flush();
        return 0;
    }
}";
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(path => MetadataReference.CreateFromFile(path));
            var compilation = CSharpCompilation.Create(
                "StderrEmitterChild",
                new[] { CSharpSyntaxTree.ParseText(source, path: "StderrEmitterChild.cs") },
                references,
                new CSharpCompilationOptions(OutputKind.ConsoleApplication));
            using var output = new MemoryStream();
            var emit = compilation.Emit(output);
            Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
            return output.ToArray();
        });
    }
}
