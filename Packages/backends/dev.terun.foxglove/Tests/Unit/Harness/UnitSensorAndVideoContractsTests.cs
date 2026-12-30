// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class UnitSensorAndVideoContractsTests
    {
        private static readonly string UsvRepoRoot = UsvFindRepoRoot();

        [Fact]
        public void LaserScanReplayAndImuLifecycleContractsHold()
        {
            var laserRoot = UsvParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveLaserScanPublisher.cs");
            Assert.True(laserRoot.DescendantNodes().OfType<LocalDeclarationStatementSyntax>().Any(ld =>
                ld.Declaration.Type.ToString() == "long"
                && ld.Declaration.Variables.Any(v => v.Identifier.ValueText == "generation")));
            var genAssign = laserRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Single(a => a.Left.ToString() == "generation" && a.Right.ToString() == "_publishGeneration");
            var copyCall = laserRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(inv => inv.Expression.ToString() == "CopyRequiredValues");
            var staleCheck = laserRoot.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .Single(b => b.IsKind(SyntaxKind.NotEqualsExpression)
                    && b.Left.ToString() == "generation"
                    && b.Right.ToString() == "_publishGeneration");
            Assert.True(genAssign.SpanStart < copyCall.SpanStart);
            Assert.True(copyCall.SpanStart < staleCheck.SpanStart);
            Assert.True(laserRoot.DescendantNodes().OfType<PostfixUnaryExpressionSyntax>()
                .Any(p => p.IsKind(SyntaxKind.PostIncrementExpression) && p.Operand.ToString() == "_publishGeneration"));
            Assert.True(laserRoot.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(id => id.Identifier.ValueText == "SuppressLivePublishersForReplay"));
            Assert.True(laserRoot.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(b =>
                b.IsKind(SyntaxKind.NotEqualsExpression)
                && b.Left.ToString() == "_startAngleDegrees"
                && b.Right.ToString() == "_cachedStartAngleDegrees"));
            Assert.True(laserRoot.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(b =>
                b.IsKind(SyntaxKind.NotEqualsExpression)
                && b.Left.ToString() == "_endAngleDegrees"
                && b.Right.ToString() == "_cachedEndAngleDegrees"));

            var transformRoot = UsvParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveTransformPublisher.cs");
            Assert.True(transformRoot.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(id => id.Identifier.ValueText == "SuppressLivePublishersForReplay"));

            var runtimeReplayRoot = UsvParse("Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/FoxgloveRuntime.RecordingAndReplay.cs");
            Assert.True(runtimeReplayRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Any(p => p.Identifier.ValueText == "ReplaySuppressesLivePublishing"));
            Assert.True(runtimeReplayRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "SetReplayLiveSuppression"));

            var imuRoot = UsvParse("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Imu/VirtualImu.cs");
            Assert.True(imuRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Any(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_lifecycleGeneration")));
            Assert.True(imuRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "RetireQueuedSamplesForLifecycleTransition"));
            foreach (var lifecycleName in new[] { "OnDisable", "OnEnable" })
            {
                var method = UsvSingleMethod(imuRoot, lifecycleName);
                Assert.True(UsvHasExactMods(method, SyntaxKind.PrivateKeyword), lifecycleName);
                Assert.Equal("void", method.ReturnType.ToString());
                Assert.Empty(method.ParameterList.Parameters);
            }
            Assert.True(imuRoot.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(id => id.Identifier.ValueText == "SuppressLivePublishersForReplay"));
            Assert.True(imuRoot.DescendantNodes().OfType<IfStatementSyntax>().Any(ifs =>
                ifs.Condition.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "ShouldSuppressLiveOutputForReplay")));
        }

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
        public void PointCloudPolicyHandoffImuBuilderJpegAndVideoTimestampContractsHold()
        {
            var pcRoot = UsvParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            var pcUpdate = UsvSingleMethod(pcRoot, "Update");
            var managerGuard = pcUpdate.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(ifs => ifs.Condition.ToString() == "_manager == null"
                    && ifs.Statement is ReturnStatementSyntax r && r.Expression == null);
            var suppressGuard = pcUpdate.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(ifs => ifs.Condition.ToString() == "_manager.SuppressLivePublishersForReplay"
                    && ifs.Statement is ReturnStatementSyntax r && r.Expression == null);
            var ensurePipelines = pcUpdate.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "EnsureEncodePipelines"
                    && inv.ArgumentList.Arguments.Count == 0);
            Assert.True(managerGuard.SpanStart < suppressGuard.SpanStart);
            Assert.True(suppressGuard.SpanStart < ensurePipelines.SpanStart);

            Assert.True(pcRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.Left.ToString() == "prepared"
                && a.Right.ToString() == "CloneFrameForAsyncEncoding(prepared, logTimeNs)"));
            var cloneMethod = UsvSingleMethod(pcRoot, "CloneFrameForAsyncEncoding");
            Assert.True(UsvHasExactMods(cloneMethod, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword));
            Assert.Equal("PointCloudFrame", cloneMethod.ReturnType.ToString());
            Assert.True(cloneMethod.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "clone.Points.AddRange"
                && inv.ArgumentList.Arguments.Count == 1
                && inv.ArgumentList.Arguments[0].ToString() == "frame.Points"));

            var imuBuilderRoot = UsvParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Builders/ImuMessageBuilder.cs");
            Assert.True(imuBuilderRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "double.IsNaN"));
            Assert.True(imuBuilderRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "double.IsInfinity"));
            Assert.True(imuBuilderRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "ValidateFiniteVector"));

            var jpegRoot = UsvParse("Packages/backends/dev.terun.foxglove/Runtime/Utilities/ManagedJpegEncoder.cs");
            Assert.True(jpegRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "ArrayPool<byte>.Shared.Rent"));
            Assert.True(jpegRoot.DescendantNodes().OfType<FinallyClauseSyntax>().Any(fc =>
                fc.Block.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "ArrayPool<byte>.Shared.Return")));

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
