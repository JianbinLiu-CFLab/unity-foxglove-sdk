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
using Foxglove.Schemas.Video;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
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
    }
}
