// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class PointCloudPoolAndPackingContractsTests
    {
        private static readonly string PcPoolRepoRoot = PcPoolFindRepoRoot();

        [Fact]
        public void DracoNativeEncoderAndMsgPackContractsHold()
        {
            var dracoRoot = PcPoolParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/PointCloud/DracoPointCloudNativeEncoder.cs");
            var tryEncode = PcPoolFindMethod(dracoRoot, "TryEncode");
            var tryEncodeLidar = PcPoolFindMethod(dracoRoot, "TryEncodeVirtualLidarPoints");
            var tryEncodeCap = PcPoolFindMethod(dracoRoot, "TryEncodeWithCapacity");

            foreach (var method in new[] { tryEncode, tryEncodeLidar })
            {
                Assert.True(method.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "ArrayPool<float>.Shared.Rent"));
                Assert.True(method.DescendantNodes().OfType<TryStatementSyntax>()
                    .Any(t => t.Finally != null && t.Finally.DescendantNodes().OfType<InvocationExpressionSyntax>()
                        .Any(inv => inv.Expression.ToString() == "ArrayPool<float>.Shared.Return")));
            }

            var tryEncodeCalls = tryEncode.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
            var validateCalls = tryEncodeCalls
                .Where(inv => (inv.Expression is IdentifierNameSyntax id && id.Identifier.ValueText == "ValidateInputBudget"
                    || inv.Expression is MemberAccessExpressionSyntax ma && ma.Name.Identifier.ValueText == "ValidateInputBudget")
                    && inv.ArgumentList.Arguments.Count > 0)
                .Select(inv => inv.SpanStart)
                .ToArray();
            var scratchCalls = tryEncodeCalls
                .Where(inv => inv.Expression.ToString() == "ArrayPool<float>.Shared.Rent"
                    || (inv.Expression is IdentifierNameSyntax id && id.Identifier.ValueText == "FillXyzArray")
                    || (inv.Expression is MemberAccessExpressionSyntax ma && ma.Name.Identifier.ValueText == "FillXyzArray"))
                .Select(inv => inv.SpanStart)
                .ToArray();
            Assert.NotEmpty(validateCalls);
            Assert.NotEmpty(scratchCalls);
            Assert.True(scratchCalls.Min() > validateCalls.Max(),
                "DracoPointCloudNativeEncoder.TryEncode must validate input budget before allocating or filling XYZ scratch.");
            Assert.True(dracoRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(ma => ma.ToString() == "PointCloudPackedDataBuilder.MaxPackedDataBytes"));

            Assert.True(tryEncode.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .Any(b => b.IsKind(SyntaxKind.MultiplyExpression)
                    && b.Left.ToString() == "pointCount"
                    && b.Right.ToString() == "XyzBytesPerPoint"));
            Assert.True(tryEncodeLidar.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .Any(b => b.IsKind(SyntaxKind.MultiplyExpression)
                    && b.Left.ToString() == "validCount"
                    && b.Right.ToString() == "XyzBytesPerPoint"));
            Assert.True(tryEncodeCap.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "GCHandle.Alloc"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].ToString() == "xyz"
                    && inv.ArgumentList.Arguments[1].ToString() == "GCHandleType.Pinned"));

            var dracoPubRoot = PcPoolParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Draco.cs");
            var publishDraco = PcPoolFindMethod(dracoPubRoot, "PublishCompletedDracoPayload");
            var policyCall = publishDraco.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "DracoWebSocketPublicationPolicy.Publish");
            Assert.Equal(3, policyCall.ArgumentList.Arguments.Count);
            Assert.True(policyCall.ArgumentList.Arguments[1].DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "TryPublishComponentMessagePackDraco"));
            Assert.True(policyCall.ArgumentList.Arguments[2].DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "PublishProto"
                    && inv.ArgumentList.Arguments.Count >= 1
                    && inv.ArgumentList.Arguments[0].ToString() == "result.WebSocketPayload"));
        }

        [Fact]
        public void ByteBufferPoolEvictionAndPreferredRetentionContractsHold()
        {
            var packedBuilderRoot = PcPoolParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/PointCloud/PointCloudPackedDataBuilder.cs");
            var rentMethod = PcPoolFindMethod(packedBuilderRoot, "Rent", paramCount: 2);
            var returnMethod = PcPoolFindMethod(packedBuilderRoot, "Return", paramCount: 2);
            var evictMethod = PcPoolFindMethod(packedBuilderRoot, "EvictNonPreferredBuffersFor");
            var buildPooled = PcPoolFindMethod(packedBuilderRoot, "BuildPooled");
            var buildByFrame = PcPoolFindMethod(packedBuilderRoot, "Build", paramCount: 1);
            var packMethod = PcPoolFindMethod(packedBuilderRoot, "Pack", paramCount: 3);

            Assert.True(rentMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "BuffersBySize.Remove"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "length"));
            Assert.True(evictMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "BuffersBySize.Remove"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "emptySizeToRemove.Value"));

            var returnStatements = returnMethod.DescendantNodes().OfType<IfStatementSyntax>().ToArray();
            var budgetIdx = Array.FindIndex(returnStatements,
                s => s.Condition.ToString() == "RetainedBytes + buffer.Length > MaxRetainedBytes");
            var lookupIdx = Array.FindIndex(returnStatements,
                s => s.Condition.ToString().StartsWith("!BuffersBySize.TryGetValue(buffer.Length", StringComparison.Ordinal));
            Assert.True(budgetIdx >= 0 && lookupIdx > budgetIdx);

            Assert.True(packedBuilderRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Any(v => v.Identifier.ValueText == "MaxPreferredSizes"));
            Assert.True(returnMethod.DescendantNodes().OfType<ParameterSyntax>()
                .Any(p => p.Identifier.ValueText == "preferRetention"));
            Assert.True(returnMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "EvictNonPreferredBuffersFor"));
            Assert.NotNull(PcPoolFindMethod(packedBuilderRoot, "RecycleData"));
            Assert.NotNull(buildPooled);
            Assert.True(buildByFrame.DescendantNodes().OfType<ReturnStatementSyntax>()
                .Any(r => r.Expression != null && r.Expression.ToString() == "Build(frame, layout)"));
            Assert.True(packMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "PointCloudPackedByteBufferPool.Rent"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "capacity"));
            Assert.True(packMethod.DescendantNodes().OfType<CatchClauseSyntax>()
                .Any(c => c.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "PointCloudPackedByteBufferPool.Return"
                        && inv.ArgumentList.Arguments.Count == 1
                        && inv.ArgumentList.Arguments[0].ToString() == "data")));

            var msgBuilderRoot = PcPoolParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Builders/PointCloudMessageBuilder.cs");
            Assert.True(msgBuilderRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "packed.RecycleData"));

            foreach (var rosRel in new[]
            {
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Builders/Ros2CdrPointCloudBuilder.cs",
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Builders/Ros2CdrSensorPointCloud2Builder.cs"
            })
            {
                var rosRoot = PcPoolParse(rosRel);
                Assert.True(rosRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "packed.Dispose"));
            }

            var frameRoot = PcPoolParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/PointCloud/PackedPointCloudFrame.cs");
            Assert.True(frameRoot.DescendantNodes().OfType<ParameterSyntax>()
                .Any(p => p.Identifier.ValueText == "ownsPooledData"));
            var frameRecycle = PcPoolFindMethod(frameRoot, "RecycleData");
            Assert.True(frameRecycle.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword)));
            Assert.True(frameRecycle.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "PointCloudPackedByteBufferPool.Return"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].ToString() == "Data"
                    && inv.ArgumentList.Arguments[1].ToString() == "_preferPooledDataRetention"));
        }

        [Fact]
        public void PackedDataBuildersAndWorkerSlotWidthContractsHold()
        {
            var pc2Root = PcPoolParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/PointCloud/PackedPointCloudDataBuilder.cs");
            var buildArray = pc2Root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "BuildVirtualLidarFullStride"
                    && m.ParameterList.Parameters.Count == 7
                    && m.ParameterList.Parameters[0].Type.ToString() == "VirtualLidarPointData[]");
            var buildCore = pc2Root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "BuildVirtualLidarFullStride"
                    && m.ParameterList.Parameters.Count == 10);
            var buildIReadOnly = pc2Root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "BuildVirtualLidarFullStride"
                    && m.ParameterList.Parameters.Count == 4
                    && m.ParameterList.Parameters[0].Type.ToString() == "IReadOnlyList<VirtualLidarPointData>");
            Assert.NotNull(buildArray);
            Assert.True(buildCore.ParameterList.Parameters.Any(p => p.Identifier.ValueText == "preferPooledBufferRetention"));
            Assert.True(buildIReadOnly.DescendantNodes().OfType<LocalDeclarationStatementSyntax>()
                .Any(l => l.ToString() == "var data = new byte[capacity];"));

            var coreText = buildCore.Body.Statements.Select(s => s.ToString()).ToArray();
            Assert.True(buildCore.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Any(v => v.Identifier.ValueText == "validCount"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "CountValid(points, pointCount)"));
            Assert.True(buildCore.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Any(v => v.Identifier.ValueText == "packedPointCount"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "preserveSourcePointCount ? pointCount : validCount"));
            Assert.True(buildCore.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Any(v => v.Identifier.ValueText == "capacity"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "ValidatePackedDataBudget(packedPointCount, stride)"));
            Assert.True(buildCore.DescendantNodes().OfType<ForStatementSyntax>()
                .Any(f => f.Declaration != null && f.Declaration.ToString() == "var i = 0"
                    && f.Condition != null && f.Condition.ToString() == "i < pointCount"));
            Assert.True(buildCore.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "PointCloudPackedByteBufferPool.Rent"));
            Assert.True(buildCore.DescendantNodes().OfType<CatchClauseSyntax>()
                .Any(c => c.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "PointCloudPackedByteBufferPool.Return")));
            Assert.True(coreText.Length > 0);

            var countValid = pc2Root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "CountValid"
                    && m.ParameterList.Parameters[0].Type.ToString() == "VirtualLidarPointData[]");
            Assert.True(countValid.DescendantNodes().OfType<PostfixUnaryExpressionSyntax>()
                .Any(p => p.IsKind(SyntaxKind.PostIncrementExpression) && p.Operand.ToString() == "validCount"));
            var writeSingle = PcPoolFindMethod(pc2Root, "WriteSingleLittleEndian");
            Assert.True(writeSingle.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "BitConverter.SingleToInt32Bits"));
            Assert.True(PcPoolFindMethod(pc2Root, "WriteUInt16LittleEndian").DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "BinaryPrimitives.WriteUInt16LittleEndian"));
            Assert.True(PcPoolFindMethod(pc2Root, "WriteUInt32LittleEndian").DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "BinaryPrimitives.WriteUInt32LittleEndian"));

            var workerRoot = PcPoolParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudWorkerEncoders.cs");
            var encodePacked = PcPoolFindMethod(workerRoot, "EncodePackedPointCloudRequest");
            var scanRef = PcPoolFindMethod(workerRoot, "BuildScanReferenceDeskewedPackedPointCloudFrame");

            var rawPackStartDecl = encodePacked.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == "rawPackStart");
            var packedDecl = encodePacked.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == "packed");
            var motionIf = encodePacked.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(s => s.Condition.ToString() == "request.HasMotionCompensation");
            Assert.True(rawPackStartDecl.SpanStart < packedDecl.SpanStart);
            Assert.True(packedDecl.SpanStart < motionIf.SpanStart);
            Assert.DoesNotContain(packedDecl, motionIf.DescendantNodes());
            var packedInv = packedDecl.Initializer.Value as InvocationExpressionSyntax;
            Assert.NotNull(packedInv);
            Assert.Equal("PackedPointCloudDataBuilder.BuildVirtualLidarFullStridePooled", packedInv.Expression.ToString());
            Assert.True(PcPoolHasNamedBoolArg(packedInv, "useAcquisitionFrameCoordinates", "true"));
            Assert.True(PcPoolHasNamedBoolArg(packedInv, "preferPooledBufferRetention", "true"));

            var scanRefInv = scanRef.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == "compensatedPacked")
                .Initializer.Value as InvocationExpressionSyntax;
            Assert.NotNull(scanRefInv);
            Assert.True(PcPoolHasNamedBoolArg(scanRefInv, "preserveSourcePointCount", "true"));

            var conventionIf = motionIf.Statement.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(s => s.Condition.ToString() == "request.MotionCompensation.InputConvention == PointCloudMotionCompensationInputConvention.ScanReferenceSensorFrame");
            Assert.NotNull(conventionIf.Else);
            var legacyElse = conventionIf.Else.Statement;
            var scratchRentAssign = legacyElse.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Single(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "compensatedScratch"
                    && a.Right is InvocationExpressionSyntax ri
                    && ri.Expression.ToString() == "ArrayPool<VirtualLidarPointData>.Shared.Rent");
            var legacyCompIf = legacyElse.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(s => s.Condition is PrefixUnaryExpressionSyntax notExpr
                    && notExpr.IsKind(SyntaxKind.LogicalNotExpression)
                    && notExpr.Operand is InvocationExpressionSyntax ci
                    && ci.Expression.ToString() == "PointCloudMotionCompensator.TryCompensateVirtualLidarInto");
            var tryCompInv = (InvocationExpressionSyntax)((PrefixUnaryExpressionSyntax)legacyCompIf.Condition).Operand;
            Assert.NotNull(legacyCompIf.Else);
            var legacySuccessElse = legacyCompIf.Else.Statement;
            var compPackedDecl = legacySuccessElse.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == "compensatedPacked");
            var compPackedInv = compPackedDecl.Initializer.Value as InvocationExpressionSyntax;
            Assert.NotNull(compPackedInv);
            Assert.Equal("PackedPointCloudDataBuilder.BuildVirtualLidarFullStridePooled", compPackedInv.Expression.ToString());
            Assert.True(PcPoolHasNamedBoolArg(compPackedInv, "preserveSourcePointCount", "true"));
            Assert.True(PcPoolHasNamedBoolArg(compPackedInv, "preferPooledBufferRetention", "true"));
            var legacyFrameBuild = legacySuccessElse.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Single(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "motionCompensatedNativeFrame"
                    && a.Right is InvocationExpressionSyntax fi
                    && fi.Expression.ToString() == "BuildPackedPointCloudFrame");
            Assert.True(scratchRentAssign.SpanStart < tryCompInv.SpanStart);
            Assert.True(tryCompInv.SpanStart < compPackedDecl.SpanStart);
            Assert.True(compPackedDecl.SpanStart < legacyFrameBuild.SpanStart);

            Assert.True(encodePacked.DescendantNodes().OfType<TryStatementSyntax>()
                .Any(t => t.Finally != null && t.Finally.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "ArrayPool<VirtualLidarPointData>.Shared.Return"
                        && inv.ArgumentList.Arguments.Count == 2
                        && inv.ArgumentList.Arguments[0].Expression.ToString() == "compensatedScratch"
                        && PcPoolHasNamedBoolArg(inv, "clearArray", "false"))));
            Assert.False(RuntimeHelpers.IsReferenceOrContainsReferences<VirtualLidarPointData>());
            Assert.True(encodePacked.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Any(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "success"
                    && a.Right.ToString() == "string.IsNullOrEmpty(error)"));
            Assert.True(encodePacked.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Any(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "payloadBytes"
                    && a.Right.ToString() == "nativeFrame.Data.Length"));

            var compRoot = PcPoolParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudMotionCompensator.cs");
            var tryComp = PcPoolFindMethod(compRoot, "TryCompensateVirtualLidarInto");
            Assert.True(tryComp.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "SensorMotionPoseHistoryMath.TryInterpolateMonotonic"));
            Assert.True(tryComp.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Any(v => v.Identifier.ValueText == "lastOffsetNs"));

            var payloadsRoot = PcPoolParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudWorkerPayloads.cs");
            var packedResultCls = payloadsRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "PackedPointCloudResult");
            var recycleRes = PcPoolFindMethod(packedResultCls, "RecycleResultPayloads");
            var recycleStmts = recycleRes.Body.Statements.Select(s => s.ToString()).ToArray();
            var deskewIdx = Array.FindIndex(recycleStmts, s => s == "MotionCompensatedNativeFrame?.RecycleData();");
            var rawIdx = Array.FindIndex(recycleStmts, s => s == "NativeFrame?.RecycleData();");
            Assert.True(deskewIdx >= 0 && rawIdx > deskewIdx);

            var pcPipelineRoot = PcPoolParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudEncodePipeline.cs");
            var dropResult = PcPoolFindMethod(pcPipelineRoot, "DropResult");
            Assert.True(dropResult.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "result.RecycleResultPayloads"
                    && inv.ArgumentList.Arguments.Count == 0));
        }

        private static bool PcPoolHasNamedBoolArg(InvocationExpressionSyntax inv, string name, string value)
            => inv.ArgumentList.Arguments.Any(a => a.NameColon != null
                && a.NameColon.Name.Identifier.ValueText == name
                && a.Expression.ToString() == value);

        private static MethodDeclarationSyntax PcPoolFindMethod(SyntaxNode scope, string name, int? paramCount = null)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name
                    && (paramCount == null || m.ParameterList.Parameters.Count == paramCount.Value));

        private static SyntaxNode PcPoolParse(string relativePath)
            => CSharpSyntaxTree.ParseText(PcPoolReadText(relativePath)).GetRoot();

        private static string PcPoolReadText(string relativePath)
        {
            var full = Path.Combine(PcPoolRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return File.ReadAllText(full);
        }

        private static string PcPoolFindRepoRoot()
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
