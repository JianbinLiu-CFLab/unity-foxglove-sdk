// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    public sealed class VideoEncoderConcurrencyContractTests
    {
        private const string VideoPath = "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/";

        [Theory]
        [InlineData("FfmpegH264EncoderSidecar", "_lastStderrLine")]
        [InlineData("FfmpegH265EncoderSidecar", "_lastStderrLine")]
        [InlineData("OpenH264EncoderSidecar", "_lastDiagnosticLine")]
        [InlineData("MediaFoundationH264EncoderSidecar", null)]
        public void QueueCountersAndDiagnosticsUseTheirSynchronizationBoundary(string name, string diagnostic)
        {
            var files = EncoderParts(name);
            var queue = diagnostic == null ? "_output" : "_input";
            var declarations = files.SelectMany(f => f.DescendantNodes().OfType<FieldDeclarationSyntax>());
            var gate = Assert.Single(declarations, f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == queue + "Lock"));
            Assert.True(gate.Modifiers.Any(SyntaxKind.ReadOnlyKeyword));
            var changes = files.SelectMany(f => f.DescendantNodes().OfType<PostfixUnaryExpressionSyntax>())
                .Where(op => EncoderEquivalent(op.Operand, queue + "Count")).ToArray();
            Assert.Contains(changes, op => op.IsKind(SyntaxKind.PostIncrementExpression));
            Assert.Contains(changes, op => op.IsKind(SyntaxKind.PostDecrementExpression));
            foreach (var change in changes)
                Assert.Contains(change.Ancestors().OfType<LockStatementSyntax>(), l => EncoderEquivalent(l.Expression, queue + "Lock"));
            if (diagnostic == null)
            {
                var drain = EncoderOperation(files, "DrainEncoderOutput");
                var size = drain.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                    .Single(v => EncoderEquivalent(v.Initializer?.Value, "Math.Max(info.cbSize, Math.Max(1, _options.Nv12FrameByteCount))"));
                Assert.Contains(drain.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    call => EncoderEquivalent(call, $"NativeMethods.MFCreateMemoryBuffer({size.Identifier.ValueText}, out buffer)"));
                return;
            }
            var dequeue = EncoderOperation(files, "TryDequeueInputFrame");
            Assert.Contains(changes, op => op.IsKind(SyntaxKind.PostDecrementExpression) && op.Ancestors().Contains(dequeue));
            foreach (var field in new[] { diagnostic, "_lastError" })
            {
                var properties = files.SelectMany(f => f.DescendantNodes().OfType<PropertyDeclarationSyntax>());
                Assert.Contains(properties, p =>
                {
                    var calls = p.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
                    return calls.Any(i => EncoderEquivalent(i, $"Volatile.Read(ref {field})"))
                        && calls.Any(i => EncoderEquivalent(i, $"Volatile.Write(ref {field}, value)"));
                });
            }
        }

        [Theory]
        [InlineData("FfmpegH264EncoderSidecar")]
        [InlineData("FfmpegH265EncoderSidecar")]
        public void EncoderShutdownPassesOneDeadlineToEveryWait(string name)
        {
            var files = EncoderParts(name);
            var deadline = Assert.Single(files.SelectMany(f => f.DescendantNodes().OfType<VariableDeclaratorSyntax>()),
                v => EncoderEquivalent(v.Initializer?.Value, "DateTime.UtcNow.AddMilliseconds(ShutdownTimeoutMs)"));
            var scope = deadline.Ancestors().OfType<BlockSyntax>().First();
            var calls = scope.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
            Assert.Contains(calls, i => EncoderEquivalent(i, "process.WaitForExit(RemainingMilliseconds(deadlineUtc))"));
            foreach (var stream in new[] { "stdin", "stdout", "stderr" })
                Assert.Contains(calls, i => EncoderEquivalent(i, $"WaitForTask({stream}Task, \"{stream}\", deadlineUtc)"));
            var wait = EncoderOperation(files, "WaitForTask");
            Assert.Contains(wait.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => EncoderEquivalent(i, "task.Wait(RemainingMilliseconds(deadlineUtc))"));
            Assert.Contains(wait.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => EncoderEquivalent(a.Left, "LastError") && a.Right.DescendantNodes().OfType<IdentifierNameSyntax>()
                    .Any(id => id.Identifier.ValueText == "taskName"));
        }

        [Fact]
        public void ExecutableProbeStartsBothPipeReadersBeforeWaitingAndUsesOnePathPerScope()
        {
            var files = EncoderParts("FfmpegExecutableCheck");
            var probe = EncoderOperation(files, "Check");
            var calls = probe.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
            var wait = calls.Single(c => EncoderEquivalent(c, "process.WaitForExit(processTimeoutMs)"));
            var drain = calls.Last(c => EncoderEquivalent(c, "WaitForReaderTasks(stdoutTask, stderrTask, PostExitReaderDrainTimeoutMs)"));
            Assert.True(wait.Span.End < drain.SpanStart);
            foreach (var stream in new[] { ("StandardOutput", "stdoutTask"), ("StandardError", "stderrTask") })
            {
                var read = calls.Single(c => EncoderEquivalent(c, $"process.{stream.Item1}.ReadToEndAsync()"));
                Assert.True(read.Span.End < wait.SpanStart);
                Assert.Contains(calls, c => c.SpanStart > drain.Span.End && EncoderEquivalent(c, $"CompletedText({stream.Item2})"));
            }
            var path = EncoderOperation(files, "PathEnvironmentValues");
            var windows = path.DescendantNodes().OfType<IfStatementSyntax>().Single(i => EncoderEquivalent(i.Condition, "IsWindows()"));
            var values = windows.Statement.DescendantNodes().OfType<YieldStatementSyntax>().ToArray();
            Assert.Equal(4, values.Length);
            Assert.True(values.Last().IsKind(SyntaxKind.YieldBreakStatement));
            Assert.True(EncoderEquivalent(values[0].Expression,
                "FirstNonEmpty(Environment.GetEnvironmentVariable(\"Path\"), Environment.GetEnvironmentVariable(\"PATH\"))"));
            foreach (var target in new[] { "User", "Machine" })
                Assert.Contains(values, value => EncoderEquivalent(value.Expression,
                    $"FirstNonEmpty(SafeGetEnvironmentVariable(\"Path\", EnvironmentVariableTarget.{target}), SafeGetEnvironmentVariable(\"PATH\", EnvironmentVariableTarget.{target}))"));
        }

        [Theory]
        [InlineData("H264AnnexBAccessUnitPacketizer")]
        [InlineData("H265AnnexBAccessUnitPacketizer")]
        public void AnnexBParsingAdvancesTheCursorWithoutAllocatingSubLists(string name)
        {
            var files = EncoderParts(name);
            var parse = EncoderOperation(files, "ParseBufferedBytes");
            var calls = parse.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
            var copy = calls.Single(c => EncoderEquivalent(c, "CopyBufferRange(_bufferStart, nextStart - _bufferStart)"));
            var advance = parse.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Single(a => EncoderEquivalent(a, "_bufferStart = nextStart"));
            var compact = calls.Single(c => EncoderEquivalent(c, "CompactBufferIfNeeded()"));
            Assert.True(copy.Span.End < advance.SpanStart && advance.Span.End < compact.SpanStart);
            Assert.DoesNotContain(files.SelectMany(f => f.DescendantNodes().OfType<MemberAccessExpressionSyntax>()),
                access => access.Name.Identifier.ValueText == "GetRange");
        }

        [Theory]
        [InlineData("H264AccessUnitNormalizer", "H264AccessUnitNormalizer", "latest SPS and PPS only")]
        [InlineData("ICameraVideoEncoderSidecar", "TrySubmitFrame", "implementation-specific", "RGB24 for FFmpeg", "I420 for the OpenH264 helper")]
        [InlineData("OpenH264EncoderOptions", "FrameByteCount", "I420/YUV420")]
        [InlineData("MediaFoundationH264EncoderOptions", "Rgb24FrameByteCount", "RGB24")]
        [InlineData("MediaFoundationH264EncoderOptions", "Nv12FrameByteCount", "NV12")]
        public void CodecDocumentationBelongsToItsDeclaredMember(string file, string name, params string[] terms)
        {
            var tree = EncoderParts(file).First();
            var member = tree.DescendantNodes().OfType<MemberDeclarationSyntax>().First(m => m switch
            {
                MethodDeclarationSyntax method => method.Identifier.ValueText == name,
                PropertyDeclarationSyntax property => property.Identifier.ValueText == name,
                ClassDeclarationSyntax type => type.Identifier.ValueText == name,
                _ => false
            });
            var summary = member.GetLeadingTrivia().Select(t => t.GetStructure())
                .OfType<DocumentationCommentTriviaSyntax>().SelectMany(d => d.Content.OfType<XmlElementSyntax>())
                .Single(e => e.StartTag.Name.LocalName.ValueText == "summary");
            var content = string.Join(" ", summary.DescendantTokens().Select(t => t.ValueText)
                .SelectMany(text => text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)));
            foreach (var term in terms)
                Assert.Contains(term, content, StringComparison.Ordinal);
        }

        private static CompilationUnitSyntax[] EncoderParts(string name)
        {
            var folder = Path.Combine(TestSources.RepoRoot, VideoPath);
            var paths = Directory.GetFiles(folder, name + "*.cs").Where(p =>
                Path.GetFileName(p).Split('.')[0] == name).ToList();
            if (name is "FfmpegH264EncoderSidecar" or "FfmpegH265EncoderSidecar")
                paths.AddRange(Directory.GetFiles(folder, "FfmpegVideoEncoderSidecarCore*.cs"));
            var partials = Path.Combine(folder, "Decomposed", name);
            if (Directory.Exists(partials))
                paths.AddRange(Directory.GetFiles(partials, "*.cs", SearchOption.AllDirectories));
            Assert.NotEmpty(paths);
            return paths.Select(p => SyntaxFactory.ParseCompilationUnit(File.ReadAllText(p))).ToArray();
        }

        private static MethodDeclarationSyntax EncoderOperation(CompilationUnitSyntax[] files, string name)
            => files.SelectMany(f => f.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Single(m => m.Identifier.ValueText == name);

        private static bool EncoderEquivalent(ExpressionSyntax actual, string expected)
            => actual != null && SyntaxFactory.AreEquivalent(actual, SyntaxFactory.ParseExpression(expected));
    }
}
