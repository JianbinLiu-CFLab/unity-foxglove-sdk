// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class SensorVideoTimestampContractsTests
    {
        private static readonly string UsvRepoRoot = UsvFindRepoRoot();

        [Fact]
        public void OpenH264SidecarAndProbeTimestampContractsHold()
        {
            var sidecarWorker = UsvParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/Decomposed/OpenH264EncoderSidecar/WorkerLifecycle.cs");
            var writer = UsvSingleMethod(sidecarWorker, "RunStdinWriter");
            Assert.True(writer.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(ma => ma.ToString() == "OpenH264AllocationPolicy.ProtocolHeaderBytes"));
            Assert.True(writer.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "ArrayPool<byte>.Shared.Rent"));
            var populateCall = writer.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "PopulateProtocolHeader"
                    && inv.ArgumentList.Arguments.Count >= 1
                    && inv.ArgumentList.Arguments[0].ToString() == "protocolHeader");
            var writeHeaderCall = writer.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "stream.WriteAsync"
                    && inv.ArgumentList.Arguments.Count >= 1
                    && inv.ArgumentList.Arguments[0].ToString() == "protocolHeader");
            Assert.True(populateCall.SpanStart < writeHeaderCall.SpanStart);

            var reader = UsvSingleMethod(sidecarWorker, "RunStdoutReaderForSession");
            Assert.True(reader.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v =>
                v.Identifier.ValueText == "payload" && v.Initializer?.Value.ToString() == "new byte[length]"));

            var populateDecl = UsvSingleMethod(sidecarWorker, "PopulateProtocolHeader");
            var readU64Decl = UsvSingleMethod(sidecarWorker, "ReadUInt64LittleEndian");
            Assert.True(populateDecl.SpanStart < readU64Decl.SpanStart);

            var probeSidecar = UsvParse("Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbeSidecar.cs");
            Assert.True(probeSidecar.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Any(f => f.Declaration.Type.ToString() == "ConcurrentQueue<ProbeInputFrame>"));
            Assert.True(probeSidecar.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m =>
                m.Identifier.ValueText == "TrySubmitFrame"
                && m.ParameterList.Parameters.Count == 2
                && m.ParameterList.Parameters[0].Type.ToString() == "byte[]"
                && m.ParameterList.Parameters[0].Identifier.ValueText == "i420Frame"
                && m.ParameterList.Parameters[1].Type.ToString() == "ulong"
                && m.ParameterList.Parameters[1].Identifier.ValueText == "timestampNs"));
            Assert.True(probeSidecar.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "_encodedFrameTimestamps.Enqueue"
                && inv.ArgumentList.Arguments.Count == 1
                && inv.ArgumentList.Arguments[0].ToString() == "frame.TimestampNs"));
            Assert.True(probeSidecar.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m =>
                m.Identifier.ValueText == "TryDequeueEncodedAccessUnit"
                && m.ParameterList.Parameters.Count == 1
                && m.ParameterList.Parameters[0].Modifiers.Any(mod => mod.IsKind(SyntaxKind.OutKeyword))
                && m.ParameterList.Parameters[0].Type.ToString() == "EncodedVideoAccessUnit"));

            var probePublisher = UsvParse("Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbePublisher.cs");
            Assert.True(probePublisher.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v =>
                v.Identifier.ValueText == "renderUnixNs" && v.Initializer?.Value.ToString() == "CurrentLogTimeNs"));
            Assert.True(probePublisher.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "OnReadbackComplete"
                && inv.ArgumentList.Arguments.Count == 6
                && inv.ArgumentList.Arguments[4].ToString() == "i420Bytes"
                && inv.ArgumentList.Arguments[5].ToString() == "renderUnixNs"));
            Assert.True(probePublisher.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "sidecar.TrySubmitFrame"
                && inv.ArgumentList.Arguments.Count == 2
                && inv.ArgumentList.Arguments[0].ToString() == "_i420Buffer"
                && inv.ArgumentList.Arguments[1].ToString() == "renderUnixNs"));
            Assert.True(probePublisher.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "sidecar.TryDequeueEncodedAccessUnit"
                && inv.ArgumentList.Arguments.Count == 1
                && inv.ArgumentList.Arguments[0].ToString() == "out EncodedVideoAccessUnit timestampedAccessUnit"));
            Assert.True(probePublisher.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v =>
                v.Identifier.ValueText == "unixNs"
                && v.Initializer?.Value.ToString() == "timestampedAccessUnit.TimestampNs"));
        }

        [Fact]
        public void CompressedVideoTimestampSkipContractHolds()
        {
            var videoRoot = UsvParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCompressedVideoCameraPublisher.cs");
            Assert.True(videoRoot.DescendantNodes().OfType<IfStatementSyntax>().Any(ifs =>
                ifs.Condition.ToString() == "accessUnit.TimestampNs == 0UL"
                && ifs.Statement is ContinueStatementSyntax));
        }

        private static MethodDeclarationSyntax UsvSingleMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static bool UsvHasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
        {
            var actual = member.Modifiers.Select(m => m.Kind()).OrderBy(k => k).ToArray();
            var wanted = expected.OrderBy(k => k).ToArray();
            return actual.SequenceEqual(wanted);
        }

        private static SyntaxNode UsvParse(string relativePath)
        {
            var full = Path.Combine(UsvRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetRoot();
        }

        private static string UsvFindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || File.Exists(Path.Combine(dir.FullName, ".git"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }
    }
}
