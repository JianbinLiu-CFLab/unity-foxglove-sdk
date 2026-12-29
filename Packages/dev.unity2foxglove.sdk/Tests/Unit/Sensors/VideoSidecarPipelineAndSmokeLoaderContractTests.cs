// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Behavioral and Roslyn AST contracts for video sidecar pipelines, optional schema diagnostics, ROS2Clock dispose guards, and Python smoke loader sys.path hygiene.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Foxglove.Schemas;
using Foxglove.Schemas.Video;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    public sealed class VideoSidecarPipelineAndSmokeLoaderContractTests
    {
        private static readonly string VideoDir =
            Path.Combine("Packages", "dev.unity2foxglove.sdk", "Runtime", "Schemas", "Proto", "Video");

        [Fact]
        public void PacketizersSupportRangeAppendAndDrainTailOnFlush()
        {
            // Behavioral check for H.264 range append with non-zero offset + flush tail drain.
            var h264Packetizer = new H264AnnexBAccessUnitPacketizer();
            var h264Nal = new byte[] { 0xFF, 0xFF, 0, 0, 0, 1, 0x67, 0x42, 0x00, 0x1E, 0, 0, 0, 1, 0x65, 0x88, 0xAA };
            h264Packetizer.Append(h264Nal, 2, h264Nal.Length - 3);
            Assert.True(h264Packetizer.Flush(out var h264Final));
            Assert.NotNull(h264Final);
            Assert.Equal(h264Nal.Length - 3, h264Final.Length);
            Assert.Equal(0x88, h264Final[^1]);
            Assert.False(h264Packetizer.TryDequeueAccessUnit(out _));

            // Behavioral check for H.265 range append with non-zero offset + flush tail drain.
            var h265Packetizer = new H265AnnexBAccessUnitPacketizer();
            var h265Nal = new byte[] { 0xEE, 0, 0, 0, 1, 0x40, 0x01, 0xAA, 0, 0, 0, 1, 0x26, 0x01, 0xBB, 0xCC };
            h265Packetizer.Append(h265Nal, 1, h265Nal.Length - 2);
            Assert.True(h265Packetizer.Flush(out var h265Final));
            Assert.NotNull(h265Final);
            Assert.Equal(h265Nal.Length - 2, h265Final.Length);
            Assert.Equal(0xBB, h265Final[^1]);
            Assert.False(h265Packetizer.TryDequeueAccessUnit(out _));

            // Behavioral check for MPEG-TS PTS-bearing command options on both FFmpeg codecs.
            var h264Args = new FfmpegH264EncoderOptions().CreateStartInfo().Arguments;
            var h265Args = new FfmpegH265EncoderOptions().CreateStartInfo().Arguments;
            foreach (var args in new[] { h264Args, h265Args })
            {
                Assert.Contains("-fps_mode passthrough", args, StringComparison.Ordinal);
                Assert.Contains("-f mpegts", args, StringComparison.Ordinal);
                Assert.Contains("-mpegts_copyts 1", args, StringComparison.Ordinal);
            }

            // Structural AST check: CopyBufferRange uses _buffer.CopyTo without manual byte loop.
            foreach (var file in new[] { "H264AnnexBAccessUnitPacketizer.cs", "H265AnnexBAccessUnitPacketizer.cs" })
            {
                var root = ParseVideoPipelineFile(Path.Combine(VideoDir, file));
                var copyRange = Assert.Single(root.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => m.Identifier.ValueText == "CopyBufferRange");
                Assert.Contains(copyRange.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("_buffer.CopyTo(offset, copy, 0, copy.Length)")));
                Assert.Empty(copyRange.DescendantNodes().OfType<ForStatementSyntax>());
            }
        }

        [Theory]
        [InlineData("FfmpegH264EncoderSidecar.cs")]
        [InlineData("FfmpegH265EncoderSidecar.cs")]
        public void FfmpegSidecarsDrainTailUseLockOnlyOutputCountersAndAppendRanges(string fileName)
        {
            var root = ParseVideoPipelineFile(Path.Combine(VideoDir, fileName));

            // MPEG-TS PTS matching types wired into the sidecar.
            var tokens = root.DescendantTokens().Select(t => t.ValueText).ToHashSet(StringComparer.Ordinal);
            Assert.Contains("MpegTsVideoDemuxer", tokens);
            Assert.Contains("FfmpegTimestampMatcher", tokens);
            Assert.Contains(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("accessUnit.Pts90k")));

            // Stdout reader drains packetizer tail after EOF flush and appends buffer ranges directly.
            var reader = Assert.Single(root.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "RunStdoutReaderForSession");
            var flushCall = Assert.Single(reader.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => SyntaxFactory.AreEquivalent(call.Expression, SyntaxFactory.ParseExpression("_packetizer.FlushPendingEvents"))
                     || SyntaxFactory.AreEquivalent(call.Expression, SyntaxFactory.ParseExpression("_packetizer.Flush")));
            var drainAfterFlush = reader.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(call => call.Expression is SimpleNameSyntax name && name.Identifier.ValueText == "DrainPacketizer"
                               && call.SpanStart > flushCall.SpanStart)
                .ToArray();
            Assert.NotEmpty(drainAfterFlush);
            Assert.Contains(reader.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("_packetizer.Append(buffer, 0, read)")));
            Assert.DoesNotContain(reader.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(),
                arr => SyntaxFactory.AreEquivalent(arr, SyntaxFactory.ParseExpression("new byte[read]")));
            Assert.DoesNotContain(reader.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => SyntaxFactory.AreEquivalent(call.Expression, SyntaxFactory.ParseExpression("Buffer.BlockCopy")));

            // EnqueueAccessUnit uses plain arithmetic under _outputLock (no Interlocked/Volatile on _outputCount).
            var enqueue = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "EnqueueAccessUnit" && m.ParameterList.Parameters.Count == 1);
            Assert.Contains(enqueue.DescendantNodes().OfType<PostfixUnaryExpressionSyntax>(),
                u => SyntaxFactory.AreEquivalent(u, SyntaxFactory.ParseExpression("_outputCount++")));
            Assert.DoesNotContain(enqueue.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => call.Expression is MemberAccessExpressionSyntax ma
                     && ma.Expression is IdentifierNameSyntax target
                     && target.Identifier.ValueText is "Interlocked" or "Volatile"
                     && call.ArgumentList.Arguments.Any(arg =>
                         arg.DescendantTokens().Any(t => t.ValueText == "_outputCount")));
        }

        [Theory]
        [InlineData("FfmpegH264EncoderSidecar.cs")]
        [InlineData("FfmpegH265EncoderSidecar.cs")]
        [InlineData("OpenH264EncoderSidecar.cs")]
        public void SidecarsCacheBoundedQueueCapacitiesOnStart(string fileName)
        {
            var root = ParseVideoPipelineFile(Path.Combine(VideoDir, fileName));
            var fields = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .ToArray();

            var maxIn = Assert.Single(fields, v => v.Identifier.ValueText == "_maxInputQueue");
            var maxOut = Assert.Single(fields, v => v.Identifier.ValueText == "_maxOutputQueue");
            Assert.True(SyntaxFactory.AreEquivalent(maxIn.Initializer.Value, SyntaxFactory.ParseExpression("2")));
            Assert.True(SyntaxFactory.AreEquivalent(maxOut.Initializer.Value, SyntaxFactory.ParseExpression("4")));

            var assignments = root.DescendantNodes().OfType<AssignmentExpressionSyntax>().ToArray();
            Assert.Contains(assignments, a =>
                SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("_maxInputQueue = Math.Max(1, _options.MaxInputQueue)")));
            Assert.Contains(assignments, a =>
                SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("_maxOutputQueue = Math.Max(1, _options.MaxOutputQueue)")));
            Assert.Contains(root.DescendantNodes().OfType<WhileStatementSyntax>(),
                loop => loop.Condition.DescendantNodesAndSelf().OfType<BinaryExpressionSyntax>().Any(bin =>
                    SyntaxFactory.AreEquivalent(bin, SyntaxFactory.ParseExpression("_inputCount >= _maxInputQueue"))));
        }

        [Fact]
        public void OptionalProtobufSchemaShapeDiagnosisAndRos2ClockAtomicDisposeContracts()
        {
            var schemaRegRoot = ParseVideoPipelineFile(
                Path.Combine("Packages", "dev.unity2foxglove.sdk", "Runtime", "Core", "Runtime", "FoxgloveRuntime.SchemaRegistration.cs"));
            var stringLiterals = schemaRegRoot.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(lit => lit.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(lit => lit.Token.ValueText)
                .ToArray();
            Assert.Contains(stringLiterals, text => text.IndexOf("RegisterSchemas was missing", StringComparison.Ordinal) >= 0);
            Assert.Contains(stringLiterals, text => text.IndexOf("incompatible signature", StringComparison.Ordinal) >= 0);
            Assert.Contains(schemaRegRoot.DescendantNodes().OfType<IfStatementSyntax>(),
                branch => SyntaxFactory.AreEquivalent(branch.Condition, SyntaxFactory.ParseExpression("type == null"))
                       && branch.Statement is ReturnStatementSyntax);

            foreach (var distro in new[] { "humble", "jazzy", "lyrical" })
            {
                var clockPath = Path.Combine(
                    "Packages",
                    $"dev.unity2foxglove.ros2forunity.runtime.{distro}.win64",
                    "Runtime", "Ros2ForUnity", "Scripts", "Time", "ROS2Clock.cs");
                var root = ParseVideoPipelineFile(clockPath);
                Assert.Contains(root.DescendantNodes().OfType<UsingDirectiveSyntax>(),
                    u => u.Name.ToString() == "System.Threading");

                var fields = root.DescendantNodes().OfType<FieldDeclarationSyntax>().ToArray();
                Assert.Contains(fields, f =>
                    f.Declaration.Type.ToString() == "object"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "timeSourceGate"));
                var disposedField = Assert.Single(fields, f =>
                    f.Declaration.Variables.Any(v => v.Identifier.ValueText == "disposed"));
                Assert.Equal("int", disposedField.Declaration.Type.ToString());

                Assert.Contains(root.DescendantNodes().OfType<LockStatementSyntax>(),
                    l => SyntaxFactory.AreEquivalent(l.Expression, SyntaxFactory.ParseExpression("timeSourceGate")));
                var calls = root.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
                Assert.Contains(calls, call =>
                    SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("Interlocked.Exchange(ref disposed, 1)")));
                Assert.Contains(calls, call =>
                    SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("Interlocked.Exchange(ref _timeSource, null)")));
                Assert.Contains(root.DescendantNodes().OfType<ThrowStatementSyntax>(),
                    t => t.Expression != null
                      && SyntaxFactory.AreEquivalent(t.Expression, SyntaxFactory.ParseExpression("new ObjectDisposedException(nameof(ROS2Clock))")));
            }
        }

        [Fact]
        public void SmokeModuleLoaderRestoresOnlyInsertedSysPathsBehaviorally()
        {
            var scriptPath = Path.Combine(TestSources.RepoRoot, "Scripts", "smoke", "test_core_smoke_scripts", "foundation.py");
            Assert.True(File.Exists(scriptPath), "Missing smoke foundation script: " + scriptPath);

            const string pythonProbe = @"
import ast, pathlib, sys, tempfile
script = pathlib.Path(sys.argv[1])
source = script.read_text(encoding='utf-8')
tree = ast.parse(source)
fn = next(n for n in ast.walk(tree) if isinstance(n, ast.FunctionDef) and n.name == 'load_smoke_module')
fn_src = ast.get_source_segment(source, fn)
assert 'inserted_paths = []' in fn_src, 'expected inserted_paths tracking'
assert 'sys.path.remove(inserted_path)' in fn_src, 'expected targeted sys.path removal'
assert 'original_path = list(sys.path)' not in fn_src, 'unexpected full sys.path copy'
assert 'sys.path[:] = original_path' not in fn_src, 'unexpected full sys.path slice overwrite'

# Behavioral check: load_smoke_module removes only the sibling path it inserted and preserves
# both pre-existing entries and entries added by the loaded module (would fail under sys.path[:] = original_path).
sys.path.insert(0, str(script.parent.parent))
import test_core_smoke_scripts.foundation as mod
pre_sentinel = '__plan229d_pre_sentinel__'
mod_sentinel = '__plan229d_mod_sentinel__'
sys.path.append(pre_sentinel)
with tempfile.TemporaryDirectory() as tmp:
    tmp_dir = pathlib.Path(tmp).resolve()
    probe_mod = tmp_dir / 'plan229d_probe_mod.py'
    probe_mod.write_text(f'import sys\nsys.path.append({mod_sentinel!r})\nVALUE = 42\n', encoding='utf-8')
    try:
        loaded = mod.load_smoke_module('plan229d_smoke_target', str(probe_mod))
        assert loaded.VALUE == 42
        assert str(tmp_dir) not in sys.path, 'loader leaked its own inserted sibling directory'
        assert pre_sentinel in sys.path, 'pre-existing sys.path sentinel was removed'
        assert mod_sentinel in sys.path, 'loader overwrote sys.path instead of removing only inserted paths'
    finally:
        for item in (pre_sentinel, mod_sentinel, str(tmp_dir)):
            while item in sys.path:
                sys.path.remove(item)
print('OK')
";

            var (exitCode, stdout, stderr) = RunSmokeLoaderPythonProbe(pythonProbe, scriptPath);
            Assert.True(exitCode == 0 && stdout.Trim().EndsWith("OK", StringComparison.Ordinal),
                $"Python smoke loader probe failed (exit={exitCode}): stdout={stdout} stderr={stderr}");
        }

        private static SyntaxNode ParseVideoPipelineFile(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath);
            Assert.True(File.Exists(fullPath), "Missing file: " + fullPath);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), CSharpParseOptions.Default, fullPath).GetRoot();
        }

        private static (int ExitCode, string Stdout, string Stderr) RunSmokeLoaderPythonProbe(string code, string scriptPath)
        {
            var candidates = OperatingSystem.IsWindows()
                ? new[] { "python", "python3" }
                : new[] { "python3", "python" };
            (int ExitCode, string Stdout, string Stderr)? lastResult = null;
            Exception lastError = null;
            foreach (var candidate in candidates)
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = candidate,
                        WorkingDirectory = TestSources.RepoRoot,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    psi.ArgumentList.Add("-c");
                    psi.ArgumentList.Add(code);
                    psi.ArgumentList.Add(scriptPath);
                    using var proc = Process.Start(psi);
                    if (proc == null)
                        continue;
                    var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                    var stderrTask = proc.StandardError.ReadToEndAsync();
                    if (!proc.WaitForExit(30000))
                    {
                        try { proc.Kill(entireProcessTree: true); } catch { }
                        Task.WaitAll(new Task[] { stdoutTask, stderrTask }, 5000);
                        return (-1, stdoutTask.IsCompletedSuccessfully ? stdoutTask.Result : string.Empty,
                            "Timed out waiting for " + candidate);
                    }
                    Task.WaitAll(new Task[] { stdoutTask, stderrTask }, 5000);
                    var stdout = stdoutTask.IsCompletedSuccessfully ? stdoutTask.Result : string.Empty;
                    var stderr = stderrTask.IsCompletedSuccessfully ? stderrTask.Result : string.Empty;
                    if (proc.ExitCode == 9009)
                    {
                        lastResult = (proc.ExitCode, stdout, stderr);
                        continue;
                    }
                    return (proc.ExitCode, stdout, stderr);
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }

            if (lastResult.HasValue)
                return lastResult.Value;
            throw new InvalidOperationException("Could not launch python/python3 for smoke loader probe.", lastError);
        }

        /// <summary>CompressedVideo protobuf builder and H.264/H.265 Annex B packetizers/options preserve expected frames and commands.</summary>
        [Fact]
        public void CompressedVideoBuilderPacketizersAndFfmpegOptionsHold()
        {
            Assert.True(FoxgloveProtoSchemaCatalog.TryGet("foxglove.CompressedVideo", out var entry));
            Assert.Equal(typeof(Foxglove.CompressedVideo), entry.ClrType);
            Assert.Equal("h264", CameraCompressedVideoBuilder.H264Format);
            Assert.Equal("h265", CameraCompressedVideoBuilder.H265Format);

            var sample264 = new byte[] { 0, 0, 0, 1, 9, 0xf0, 0, 0, 0, 1, 0x65, 0x88 };
            var sample265 = new byte[] { 0, 0, 0, 1, 70, 1, 80, 0, 0, 0, 1, 38, 1, 1 };
            foreach (var (format, sample) in new[] { ("h264", sample264), ("h265", sample265) })
            {
                var parsed = Foxglove.CompressedVideo.Parser.ParseFrom(
                    CameraCompressedVideoBuilder.Serialize(1_778_800_001_234_567_890UL, "cam", sample, format));
                Assert.Equal(1_778_800_001L, parsed.Timestamp.Seconds);
                Assert.Equal(234_567_890, parsed.Timestamp.Nanos);
                Assert.Equal("cam", parsed.FrameId);
                Assert.Equal(format, parsed.Format);
                Assert.Equal(sample, parsed.Data.ToByteArray());
            }

            Assert.True(H264AnnexBAccessUnitPacketizer.HasAnnexBStartCode(new byte[] { 0, 0, 1, 9, 0xf0 }));
            Assert.True(H264AnnexBAccessUnitPacketizer.HasAnnexBStartCode(new byte[] { 0, 0, 0, 1, 9, 0xf0 }));
            var h264Key = new H264AnnexBAccessUnitPacketizer();
            h264Key.Append(ConcatBytes(H264Nal(9, 0xf0), H264Nal(7, 0x42, 0x00, 0x1e), H264Nal(8, 0xce, 0x06, 0xe2), H264Nal(5, 0x88, 0x84)));
            Assert.False(h264Key.TryDequeueAccessUnit(out _));
            h264Key.Append(H264Nal(9, 0xf0));
            Assert.True(h264Key.TryDequeueAccessUnit(out var key264));
            Assert.True(H264AnnexBAccessUnitPacketizer.ContainsIdrNal(key264));
            Assert.True(H264AnnexBAccessUnitPacketizer.ContainsSpsNal(key264));
            Assert.True(H264AnnexBAccessUnitPacketizer.ContainsPpsNal(key264));
            Assert.True(H264AnnexBAccessUnitPacketizer.LooksLikeDecodableH264AccessUnit(key264));

            var h264Delta = new H264AnnexBAccessUnitPacketizer();
            h264Delta.Append(ConcatBytes(H264Nal(9, 0xf0), H264Nal(1, 0x9a), H264Nal(9, 0xf0)));
            Assert.True(h264Delta.TryDequeueAccessUnit(out var delta264));
            Assert.True(H264AnnexBAccessUnitPacketizer.ContainsVclNal(delta264));
            Assert.False(H264AnnexBAccessUnitPacketizer.ContainsIdrNal(delta264));

            var h264Bad = new H264AnnexBAccessUnitPacketizer();
            h264Bad.Append(new byte[] { 1, 2, 3, 4, 5, 6 });
            Assert.False(h264Bad.Flush(out _));

            var h264Split = new H264AnnexBAccessUnitPacketizer();
            h264Split.Append(new byte[] { 0, 0 });
            h264Split.Append(ConcatBytes(new byte[] { 0, 1, 9, 0xf0 }, H264Nal(1, 0x80), new byte[] { 0 }));
            h264Split.Append(new byte[] { 0, 0, 1, 9, 0xf0 });
            Assert.True(h264Split.TryDequeueAccessUnit(out var h264SplitUnit));
            Assert.True(H264AnnexBAccessUnitPacketizer.ContainsVclNal(h264SplitUnit));

            Assert.True(H265AnnexBAccessUnitPacketizer.HasAnnexBStartCode(new byte[] { 0, 0, 1, 70, 1, 80 }));
            Assert.True(H265AnnexBAccessUnitPacketizer.HasAnnexBStartCode(new byte[] { 0, 0, 0, 1, 70, 1, 80 }));
            var h265Key = new H265AnnexBAccessUnitPacketizer();
            h265Key.Append(ConcatBytes(H265Nal(35, 0x50), H265Nal(32, 0x01, 0x02), H265Nal(33, 0x03, 0x04), H265Nal(34, 0x05, 0x06), H265Nal(19, 0x88, 0x84)));
            Assert.False(h265Key.TryDequeueAccessUnit(out _));
            h265Key.Append(H265Nal(35, 0x50));
            Assert.True(h265Key.TryDequeueAccessUnit(out var key265));
            Assert.True(H265AnnexBAccessUnitPacketizer.ContainsIrapNal(key265));
            Assert.True(H265AnnexBAccessUnitPacketizer.ContainsVpsNal(key265));
            Assert.True(H265AnnexBAccessUnitPacketizer.ContainsSpsNal(key265));
            Assert.True(H265AnnexBAccessUnitPacketizer.ContainsPpsNal(key265));
            Assert.True(H265AnnexBAccessUnitPacketizer.LooksLikeDecodableH265AccessUnit(key265));

            var h265Delta = new H265AnnexBAccessUnitPacketizer();
            h265Delta.Append(ConcatBytes(H265Nal(35, 0x50), H265Nal(1, 0x9a), H265Nal(35, 0x50)));
            Assert.True(h265Delta.TryDequeueAccessUnit(out var delta265));
            Assert.True(H265AnnexBAccessUnitPacketizer.ContainsVclNal(delta265));
            Assert.False(H265AnnexBAccessUnitPacketizer.ContainsIrapNal(delta265));

            var h265Bad = new H265AnnexBAccessUnitPacketizer();
            h265Bad.Append(new byte[] { 1, 2, 3, 4, 5, 6 });
            Assert.False(h265Bad.Flush(out _));

            var h265Split = new H265AnnexBAccessUnitPacketizer();
            h265Split.Append(new byte[] { 0, 0 });
            h265Split.Append(ConcatBytes(new byte[] { 0, 1, 70, 1, 80 }, H265Nal(1, 0x80), new byte[] { 0 }));
            h265Split.Append(new byte[] { 0, 0, 1, 70, 1, 80 });
            Assert.True(h265Split.TryDequeueAccessUnit(out var h265SplitUnit));
            Assert.True(H265AnnexBAccessUnitPacketizer.ContainsVclNal(h265SplitUnit));

            var psi264 = new FfmpegH264EncoderOptions { Width = 320, Height = 240, FrameRate = 24, BitrateKbps = 1200, KeyframeInterval = 24 }.CreateStartInfo();
            Assert.False(psi264.UseShellExecute);
            Assert.True(psi264.RedirectStandardInput && psi264.RedirectStandardOutput && psi264.RedirectStandardError);
            foreach (var tok in new[] { "-f rawvideo", "-pix_fmt rgb24", "-s 320x240", "-r 24", "-c:v libx264", "-tune zerolatency", "-vf vflip", "-bf 0", "-g 24", "-b:v 1200k", "aud=1", "repeat-headers=1", "bframes=0", "-f mpegts", "pipe:1" })
                Assert.Contains(tok, psi264.Arguments, StringComparison.Ordinal);

            var psi265 = new FfmpegH265EncoderOptions { Width = 320, Height = 240, FrameRate = 24, BitrateKbps = 1200, KeyframeInterval = 24 }.CreateStartInfo();
            Assert.False(psi265.UseShellExecute);
            Assert.True(psi265.RedirectStandardInput && psi265.RedirectStandardOutput && psi265.RedirectStandardError);
            foreach (var tok in new[] { "-f rawvideo", "-pix_fmt rgb24", "-s 320x240", "-r 24", "-vf vflip", "-c:v libx265", "-pix_fmt yuv420p", "-tune zerolatency", "-bf 0", "-g 24", "-b:v 1200k", "aud=1", "repeat-headers=1", "bframes=0", "-f mpegts", "pipe:1" })
                Assert.Contains(tok, psi265.Arguments, StringComparison.Ordinal);
        }

        /// <summary>Camera output mode enum values, profiles, and FFmpeg executable resolution stay stable and fail closed.</summary>
        [Fact]
        public void CameraOutputModeProfilesAndFfmpegResolverContractsHold()
        {
            Assert.Equal(0, (int)CameraOutputMode.Jpeg);
            Assert.Equal(1, (int)CameraOutputMode.H264Ffmpeg);
            Assert.Equal(2, (int)CameraOutputMode.H265Ffmpeg);

            var jpeg = CameraVideoOutputProfile.ForMode(CameraOutputMode.Jpeg);
            Assert.Equal("/unity/camera", jpeg.DefaultTopic);
            Assert.Equal("foxglove.CompressedImage", jpeg.SchemaName);
            Assert.True(jpeg.SupportsJson && jpeg.SupportsProtobuf);

            var h264 = CameraVideoOutputProfile.ForMode(CameraOutputMode.H264Ffmpeg);
            Assert.Equal("/unity/camera", h264.DefaultTopic);
            Assert.Equal("foxglove.CompressedVideo", h264.SchemaName);
            Assert.Equal("h264", h264.VideoFormat);
            Assert.True(!h264.SupportsJson && h264.SupportsProtobuf);

            var h265 = CameraVideoOutputProfile.ForMode(CameraOutputMode.H265Ffmpeg);
            Assert.Equal("/unity/camera", h265.DefaultTopic);
            Assert.Equal("foxglove.CompressedVideo", h265.SchemaName);
            Assert.Equal("h265", h265.VideoFormat);
            Assert.Contains("HEVC", h265.DisplayName, StringComparison.Ordinal);
            Assert.True(!h265.SupportsJson && h265.SupportsProtobuf);

            var tempDir = Path.Combine(Path.GetTempPath(), "u2f-ffmpeg-res-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var exeName = Path.DirectorySeparatorChar == '\\' ? "ffmpeg.exe" : "ffmpeg";
                var missing = Path.Combine(tempDir, "missing", exeName);
                Assert.Equal(FfmpegExecutableStatus.Missing, FfmpegExecutableCheck.Check(missing, 250).Status);

                var exePath = Path.Combine(tempDir, exeName);
                File.WriteAllText(exePath, string.Empty);
                Assert.Equal(Path.GetFullPath(exePath), FfmpegExecutableResolver.ResolveExecutablePath(tempDir));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        /// <summary>OpenH264 options reject compressed bz2 DLLs, hash verifier pins SHA-256, helper sources stay identical, and process runner drains stderr and enforces timeouts.</summary>
        [Fact]
        public void OpenH264OptionsHashVerifierAndEditorProcessRunnerContractsHold()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "u2f-openh264-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var helper = Path.Combine(tempDir, "openh264_probe_encoder.exe");
                var compressed = Path.Combine(tempDir, "openh264-2.6.0-win64.dll.bz2");
                File.WriteAllBytes(helper, new byte[] { 0 });
                File.WriteAllBytes(compressed, new byte[] { 0 });
                var options = new OpenH264EncoderOptions
                {
                    HelperExecutablePath = helper,
                    OpenH264DllPath = compressed,
                    Width = 16,
                    Height = 16,
                    FrameRate = 1,
                    BitrateKbps = 64,
                    KeyframeInterval = 1
                };
                Assert.False(options.Validate(out var optionErr));
                Assert.Contains(".bz2", optionErr, StringComparison.Ordinal);

                var bin = Path.Combine(tempDir, "artifact.bin");
                File.WriteAllBytes(bin, new byte[] { 0x01, 0x02, 0x03 });
                var sha = OpenH264ArtifactHashVerifier.ComputeSha256(bin);
                Assert.Equal(64, sha.Length);
                Assert.True(OpenH264ArtifactHashVerifier.TryVerifySha256(bin, sha, "test", out var okActual, out var okErr));
                Assert.Equal(sha, okActual);
                Assert.True(string.IsNullOrEmpty(okErr));
                Assert.False(OpenH264ArtifactHashVerifier.TryVerifySha256(bin, new string('0', 64), "test", out var badActual, out var badErr));
                Assert.Equal(sha, badActual);
                Assert.Contains("SHA256 mismatch", badErr, StringComparison.Ordinal);
                Assert.Contains("Expected", badErr, StringComparison.Ordinal);
                Assert.Contains("actual", badErr, StringComparison.Ordinal);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }

            using (var pkgDoc = System.Text.Json.JsonDocument.Parse(
                File.ReadAllBytes(Path.Combine(TestSources.RepoRoot, "Packages/dev.unity2foxglove.sdk/package.json"))))
            {
                AssertJsonHasNoToken(pkgDoc.RootElement, "openh264");
            }

            var pkgHelper = File.ReadAllBytes(Path.Combine(TestSources.RepoRoot, "Packages/dev.unity2foxglove.sdk/Editor/Native/OpenH264/openh264_probe_encoder.cpp"));
            var scriptHelper = File.ReadAllBytes(Path.Combine(TestSources.RepoRoot, "Scripts/native/openh264_probe/openh264_probe_encoder.cpp"));
            Assert.Equal(pkgHelper, scriptHelper);

            foreach (var root in new[] { Path.Combine(TestSources.RepoRoot, "Packages"), Path.Combine(TestSources.RepoRoot, "Unity2Foxglove", "Assets") })
            {
                if (!Directory.Exists(root)) continue;
                var offenders = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                    .Where(p => Path.GetFileName(p).IndexOf("openh264", StringComparison.OrdinalIgnoreCase) >= 0)
                    .Where(p => new[] { ".dll", ".exe", ".lib", ".a", ".so", ".dylib" }.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase))
                    .ToArray();
                Assert.Empty(offenders);
            }

            var isWin = Path.DirectorySeparatorChar == '\\';
            var payload = new string('x', 4096);
            var floodPsi = isWin
                ? new ProcessStartInfo("cmd.exe", $"/c for /L %i in (1,1,32) do @echo stderr-line-{payload} 1>&2")
                : new ProcessStartInfo("/bin/sh", $"-c \"i=0; while [ $i -lt 32 ]; do echo stderr-line-{payload} >&2; i=$((i+1)); done\"");
            var flood = FoxgloveEditorProcessRunner.Run(floodPsi, 10000);
            Assert.False(flood.TimedOut);
            Assert.Equal(0, flood.ExitCode);
            Assert.True(flood.Stderr.Length > 100000);

            var slowPsi = isWin
                ? new ProcessStartInfo("cmd.exe", "/c ping -n 6 127.0.0.1 > nul")
                : new ProcessStartInfo("/bin/sh", "-c \"sleep 5\"");
            var slow = FoxgloveEditorProcessRunner.Run(slowPsi, 250);
            Assert.True(slow.TimedOut);
            Assert.Equal(-1, slow.ExitCode);
        }

        /// <summary>Camera frame budget, drop-oldest queue, monotonic order policy, and managed JPEG markers stay valid.</summary>
        [Fact]
        public void CameraFrameBudgetDropOldestJpegAndMonotonicOrderContractsHold()
        {
            var queue = new DropOldestBoundedQueue<int>(capacity: 2);
            Assert.False(queue.Enqueue(1));
            Assert.False(queue.Enqueue(2));
            Assert.True(queue.Enqueue(3));
            Assert.Equal(2, queue.Count);
            Assert.True(queue.TryDequeue(out var first) && first == 2);
            Assert.True(queue.TryDequeue(out var second) && second == 3);

            Assert.False(CameraJpegPublishOrderPolicy.ShouldPublish(100, 100));
            Assert.False(CameraJpegPublishOrderPolicy.ShouldPublish(99, 100));
            Assert.True(CameraJpegPublishOrderPolicy.ShouldPublish(101, 100));

            var rgb = new byte[] { 255, 0, 0, 0, 255, 0, 0, 0, 255, 255, 255, 255 };
            var jpeg = ManagedJpegEncoder.EncodeRgb24(rgb, width: 2, height: 2, quality: 70, flipVertical: false);
            Assert.True(jpeg.Length > 32);
            Assert.Equal((byte)0xff, jpeg[0]);
            Assert.Equal((byte)0xd8, jpeg[1]);
            Assert.Equal((byte)0xff, jpeg[^2]);
            Assert.Equal((byte)0xd9, jpeg[^1]);
            Assert.Contains((byte)0xc0, jpeg);
            Assert.Contains((byte)0xda, jpeg);

            var vga = new byte[640 * 480 * 3];
            var vgaJpeg = ManagedJpegEncoder.EncodeRgb24(vga, 640, 480, quality: 70, flipVertical: false);
            Assert.True(vgaJpeg.Length > 1024);
        }

        /// <summary>FFmpeg preset validation rejects unknown presets and Annex B packetizers drop oversized pending access units.</summary>
        [Fact]
        public void FfmpegPresetValidationAndPacketizerOversizedAccessUnitLimitsHold()
        {
            Assert.False(new FfmpegH264EncoderOptions { Preset = "ultrafast -vf scale=1:1" }.Validate(out var h264Err));
            Assert.Contains("preset", h264Err, StringComparison.Ordinal);
            Assert.False(new FfmpegH265EncoderOptions { Preset = "veryfast -vf scale=1:1" }.Validate(out var h265Err));
            Assert.Contains("preset", h265Err, StringComparison.Ordinal);
            Assert.True(new FfmpegH264EncoderOptions { Preset = "slower" }.Validate(out _));
            Assert.True(new FfmpegH265EncoderOptions { Preset = "medium" }.Validate(out _));

            var p264 = new H264AnnexBAccessUnitPacketizer(16);
            p264.Append(ConcatBytes(H264Nal(9, 0xf0), H264Nal(1, Enumerable.Repeat((byte)0x55, 64).ToArray())));
            Assert.True(p264.DroppedAccessUnits > 0);
            Assert.Contains("exceeds", p264.LastError, StringComparison.OrdinalIgnoreCase);

            var p265 = new H265AnnexBAccessUnitPacketizer(16);
            p265.Append(ConcatBytes(H265Nal(35, 0x50), H265Nal(1, Enumerable.Repeat((byte)0x66, 64).ToArray())));
            Assert.True(p265.DroppedAccessUnits > 0);
            Assert.Contains("exceeds", p265.LastError, StringComparison.OrdinalIgnoreCase);
        }

        private static void AssertJsonHasNoToken(System.Text.Json.JsonElement element, string token)
        {
            switch (element.ValueKind)
            {
                case System.Text.Json.JsonValueKind.Object:
                    foreach (var prop in element.EnumerateObject())
                    {
                        Assert.DoesNotContain(token, prop.Name, StringComparison.OrdinalIgnoreCase);
                        AssertJsonHasNoToken(prop.Value, token);
                    }
                    break;
                case System.Text.Json.JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                        AssertJsonHasNoToken(item, token);
                    break;
                case System.Text.Json.JsonValueKind.String:
                    Assert.DoesNotContain(token, element.GetString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
                    break;
            }
        }

        private static byte[] H264Nal(byte type, params byte[] payload)
        {
            var nal = new byte[5 + payload.Length];
            nal[3] = 1;
            nal[4] = type;
            Buffer.BlockCopy(payload, 0, nal, 5, payload.Length);
            return nal;
        }

        private static byte[] H265Nal(byte type, params byte[] payload)
        {
            var nal = new byte[6 + payload.Length];
            nal[3] = 1;
            nal[4] = unchecked((byte)(type << 1));
            nal[5] = 1;
            Buffer.BlockCopy(payload, 0, nal, 6, payload.Length);
            return nal;
        }

        private static byte[] ConcatBytes(params byte[][] chunks)
        {
            var result = new byte[chunks.Sum(c => c.Length)];
            var offset = 0;
            foreach (var c in chunks)
            {
                Buffer.BlockCopy(c, 0, result, offset, c.Length);
                offset += c.Length;
            }
            return result;
        }

        [Fact]
        public void MediaFoundationModeNormalizerOptionsAndGuidTableHold()
        {
            Assert.Equal(3, (int)CameraOutputMode.H264OpenH264);
            Assert.Equal(4, (int)CameraOutputMode.H264MediaFoundationExperimental);
            var profile = CameraVideoOutputProfile.ForMode(CameraOutputMode.H264MediaFoundationExperimental);
            Assert.Equal("/unity/camera", profile.DefaultTopic);
            Assert.Equal("foxglove.CompressedVideo", profile.SchemaName);
            Assert.Equal("h264", profile.VideoFormat);
            Assert.Contains("Windows Native", profile.DisplayName, StringComparison.Ordinal);
            Assert.Contains("Experimental", profile.DisplayName, StringComparison.Ordinal);
            Assert.False(profile.SupportsJson);
            Assert.True(profile.SupportsProtobuf);

            var annexBKey = ConcatBytes(H264Nal(7, 0x67, 0x64), H264Nal(8, 0x68, 0xee), H264Nal(5, 0x65, 0x88));
            var normalizer = new H264AccessUnitNormalizer();
            Assert.True(normalizer.TryNormalizeSample(annexBKey, out var annexBOut));
            Assert.Equal(annexBKey, annexBOut);

            var avccKey = AvccSample(new byte[] { 7, 0x11 }, new byte[] { 8, 0x22 }, new byte[] { 5, 0x33 });
            Assert.True(normalizer.TryNormalizeSample(avccKey, out var avccOut));
            Assert.True(H264AnnexBAccessUnitPacketizer.HasAnnexBStartCode(avccOut));
            Assert.True(H264AnnexBAccessUnitPacketizer.ContainsSpsNal(avccOut));
            Assert.True(H264AnnexBAccessUnitPacketizer.ContainsPpsNal(avccOut));
            Assert.True(H264AnnexBAccessUnitPacketizer.ContainsIdrNal(avccOut));

            var cached = new H264AccessUnitNormalizer();
            cached.CacheParameterSets(AvccSample(new byte[] { 7, 0x44 }, new byte[] { 8, 0x55 }));
            Assert.False(cached.TryNormalizeSample(AvccSample(new byte[] { 6, 0x06 }), out _));
            Assert.True(cached.TryNormalizeSample(AvccSample(new byte[] { 5, 0x66 }), out var cachedOut));
            Assert.True(H264AnnexBAccessUnitPacketizer.ContainsSpsNal(cachedOut));
            Assert.True(H264AnnexBAccessUnitPacketizer.ContainsPpsNal(cachedOut));
            Assert.True(H264AnnexBAccessUnitPacketizer.ContainsIdrNal(cachedOut));

            var delta = new H264AccessUnitNormalizer();
            Assert.True(delta.TryNormalizeSample(AvccSample(new byte[] { 1, 0x77 }), out var deltaOut));
            Assert.True(H264AnnexBAccessUnitPacketizer.ContainsVclNal(deltaOut));
            Assert.False(H264AnnexBAccessUnitPacketizer.ContainsIdrNal(deltaOut));

            var options = new MediaFoundationH264EncoderOptions { Width = 640, Height = 480, FrameRate = 30, BitrateKbps = 4000, KeyframeInterval = 30, MaxInputQueue = 1, MaxOutputQueue = 4 };
            Assert.Equal(640 * 480 * 3, options.Rgb24FrameByteCount);
            Assert.Equal(640 * 480 * 3 / 2, options.Nv12FrameByteCount);
            Assert.True(options.Validate(out _));
            var odd = new MediaFoundationH264EncoderOptions { Width = 641, Height = 480 };
            Assert.False(odd.Validate(out var oddError));
            Assert.Contains("even", oddError, StringComparison.Ordinal);
            Assert.True(new MediaFoundationH264EncoderOptions { Width = 1920, Height = 1080 }.HasManagedConversionCostWarning);
            Assert.True(typeof(ICameraVideoEncoderSidecar).IsAssignableFrom(typeof(MediaFoundationH264EncoderSidecar)));

            var guidTable = typeof(MediaFoundationH264EncoderSidecar).GetNestedType("MfGuids", System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(guidTable);
            var guidFields = guidTable.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static).Where(f => f.FieldType == typeof(Guid)).ToArray();
            Assert.True(guidFields.Length >= 10);
            Assert.All(guidFields, f => Assert.NotEqual(Guid.Empty, (Guid)f.GetValue(null)));
            Assert.Equal(new Guid("AD76A80B-2D5C-4E0B-B375-64E520137036"), (Guid)guidTable.GetField("MF_MT_MPEG2_PROFILE").GetValue(null));
            Assert.Equal(new Guid("3C036DE7-3AD0-4C9E-9216-EE6D6AC21CB3"), (Guid)guidTable.GetField("MF_MT_MPEG_SEQUENCE_HEADER").GetValue(null));
            Assert.Equal(new Guid("9C27891A-ED7A-40E1-88E8-B22727A024EE"), (Guid)guidTable.GetField("CODECAPI_AVLowLatencyMode").GetValue(null));
            Assert.Equal(new Guid("95F31B26-95A4-41AA-9303-246A7FC6EEF1"), (Guid)guidTable.GetField("CODECAPI_AVEncMPVGOPSize").GetValue(null));
            Assert.Equal(new Guid("8D390AAC-DC5C-4200-B57F-814D04BABAB2"), (Guid)guidTable.GetField("CODECAPI_AVEncMPVDefaultBPictureCount").GetValue(null));
        }

        private static MediaFoundationH264EncoderOptions CreateNativeSmokeOptions()
            => new MediaFoundationH264EncoderOptions { Width = 640, Height = 480, FrameRate = 30, BitrateKbps = 4000, KeyframeInterval = 30, MaxOutputQueue = 64 };

        private static bool IsMissingMediaFoundationEncoderError(string error)
            => error != null
               && error.IndexOf("Could not create the Windows Media Foundation H.264 encoder MFT.", StringComparison.OrdinalIgnoreCase) >= 0
               && error.IndexOf("HRESULT=0x80040154", StringComparison.OrdinalIgnoreCase) >= 0;

        private static string s_mediaFoundationProbeFailure;

        [WindowsMediaFoundationSmokeFact]
        public void MediaFoundationNativeSmokeProducesLowLatencyAccessUnits()
        {
            Assert.Null(s_mediaFoundationProbeFailure);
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
                s_mediaFoundationProbeFailure = null;
                var pendingBefore = CameraVideoSidecarRetirementRegistry.PendingCountForTests;
                string missingError = null;
                using (var sidecar = new MediaFoundationH264EncoderSidecar())
                {
                    if (!sidecar.Start(CreateNativeSmokeOptions()) && IsMissingMediaFoundationEncoderError(sidecar.LastError))
                        missingError = sidecar.LastError;
                }
                var pendingAfter = CameraVideoSidecarRetirementRegistry.PendingCountForTests;
                if (pendingAfter != pendingBefore)
                    s_mediaFoundationProbeFailure = $"Media Foundation probe leaked pending retirement entries: before={pendingBefore}, after={pendingAfter}";
                else if (missingError != null)
                    Skip = "NATIVE_SMOKE_SKIPPED: " + missingError;
            }
        }

        private static byte[] AvccSample(params byte[][] nals)
        {
            var result = new byte[nals.Sum(n => 4 + n.Length)];
            var offset = 0;
            foreach (var nal in nals)
            {
                var len = nal.Length;
                result[offset] = (byte)((len >> 24) & 0xff);
                result[offset + 1] = (byte)((len >> 16) & 0xff);
                result[offset + 2] = (byte)((len >> 8) & 0xff);
                result[offset + 3] = (byte)(len & 0xff);
                offset += 4;
                Buffer.BlockCopy(nal, 0, result, offset, len);
                offset += len;
            }
            return result;
        }
    }
}
