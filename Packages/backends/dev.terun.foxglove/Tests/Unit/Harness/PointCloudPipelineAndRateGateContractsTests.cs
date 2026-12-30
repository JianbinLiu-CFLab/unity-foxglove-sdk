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
    public sealed class PointCloudPipelineAndRateGateContractsTests
    {
        private static readonly string PcPipeRepoRoot = PcPipeFindRepoRoot();

        [Fact]
        public void VirtualLidarSnapshotPoolingAndRepresentationContractsHold()
        {
            var schedulerRoot = PcPipeParse("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs");
            Assert.True(schedulerRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "VirtualLidarPointSnapshotPool.Rent"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "scanBuffers.EffectiveRayCount"));

            var lidarRoot = PcPipeParse("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidar.cs");
            Assert.NotNull(PcPipeFindMethod(lidarRoot, "EnsureActiveScanSnapshotCapacity"));
            Assert.NotNull(PcPipeFindMethod(lidarRoot, "ReleaseActiveScanSnapshot"));
            Assert.True(lidarRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Any(f => f.Declaration.Type.ToString() == "VirtualLidarScanRepresentation"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_activeScanRepresentation")));
            Assert.True(lidarRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Any(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_activeScanRepresentation"
                    && a.Right is ObjectCreationExpressionSyntax oc
                    && oc.Type.ToString() == "VirtualLidarScanRepresentation"));
            Assert.True(lidarRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(ma => ma.ToString() == "_activeScanRepresentation.UseNativeSnapshot"));
            Assert.True(lidarRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(ma => ma.ToString() == "_activeScanRepresentation.RequiresNativeAcquisitionFrame"));

            var poolRoot = PcPipeParse("Packages/backends/dev.terun.foxglove/Runtime/Utilities/VirtualLidarPointSnapshotPool.cs");
            Assert.True(PcPipeFindMethod(poolRoot, "Rent").DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "ArrayPool<VirtualLidarPointData>.Shared.Rent"));
            Assert.True(PcPipeFindMethod(poolRoot, "Return").DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "ArrayPool<VirtualLidarPointData>.Shared.Return"));

            var payloadsRoot = PcPipeParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudWorkerPayloads.cs");
            var recycleMethods = payloadsRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Where(m => m.Identifier.ValueText == "RecycleSourceSnapshot" && m.Body != null)
                .ToArray();
            Assert.Equal(2, recycleMethods.Length);
            Assert.True(recycleMethods.All(m => m.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "VirtualLidarPointSnapshotPool.Return")));

            var bgRoot = PcPipeParse("Packages/backends/dev.terun.foxglove/Runtime/Utilities/BackgroundEncodePipeline.cs");
            var bgCtor = bgRoot.DescendantNodes().OfType<ConstructorDeclarationSyntax>().Single();
            Assert.True(bgCtor.ParameterList.Parameters.Any(p => p.Identifier.ValueText == "onDropRequest"
                && p.Type.ToString() == "Action<TRequest>"));
            Assert.True(bgCtor.ParameterList.Parameters.Any(p => p.Identifier.ValueText == "onDropResult"
                && p.Type.ToString() == "Action<TResult>"));
            Assert.True(bgRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "DropRequest"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "replacedRequest"));
            Assert.True(bgRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "DropResult"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "droppedResult"));

            var pcPipeRoot = PcPipeParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudEncodePipeline.cs");
            Assert.True(PcPipeFindMethod(pcPipeRoot, "DropResult").DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "result.Request.RecycleSourceSnapshot"));

            var scanPubRoot = PcPipeParse("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidarScanFramePublisher.cs");
            var tryPub = PcPipeFindMethod(scanPubRoot, "TryPublishActiveScan");
            Assert.True(tryPub.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Name.Identifier.ValueText == "AppendValidSnapshotPoints"));
            Assert.True(tryPub.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Any(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "snapshot"
                    && a.Right.ToString() == "null"));
            Assert.True(tryPub.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Any(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "snapshotCount"
                    && a.Right.ToString() == "0"));
        }

        [Fact]
        public void EncodeWorkerWarmSignalAndDropDiagnosticsContractsHold()
        {
            var bgRoot = PcPipeParse("Packages/backends/dev.terun.foxglove/Runtime/Utilities/BackgroundEncodePipeline.cs");
            Assert.True(bgRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Any(f => f.Declaration.Type.ToString() == "AutoResetEvent"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_workerSignal")));
            Assert.True(PcPipeFindMethod(bgRoot, "Enqueue").DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_workerSignal.Set"
                    && inv.ArgumentList.Arguments.Count == 0));
            Assert.True(PcPipeFindMethod(bgRoot, "RunWorker").DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_workerSignal.WaitOne"
                    && inv.ArgumentList.Arguments.Count == 0));

            var pcPipeRoot = PcPipeParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudEncodePipeline.cs");
            Assert.True(pcPipeRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Any(f => f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                    && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword))
                    && f.Declaration.Type.ToString() == "Action<string>"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_logDropDiagnostic")));
            Assert.True(PcPipeFindMethod(pcPipeRoot, "Queue").DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_logDropDiagnostic"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "_replacedPendingWarning"));
            Assert.True(PcPipeFindMethod(pcPipeRoot, "Drain").DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_logDropDiagnostic"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "_droppedCompletedWarning(droppedCompletedResults)"));

            var pubRoot = PcPipeParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            var logDrop = PcPipeFindMethod(pubRoot, "LogPointCloudDropDiagnostic");
            Assert.True(logDrop.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                && logDrop.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));
            Assert.True(logDrop.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "Debug.LogFormat"
                    && inv.ArgumentList.Arguments.Count == 5
                    && inv.ArgumentList.Arguments[0].ToString() == "LogType.Log"
                    && inv.ArgumentList.Arguments[1].ToString() == "LogOption.NoStacktrace"
                    && inv.ArgumentList.Arguments[2].ToString() == "null"
                    && inv.ArgumentList.Arguments[3].ToString() == "\"{0}\""
                    && inv.ArgumentList.Arguments[4].ToString() == "message ?? string.Empty"));

            var ensurePipelines = PcPipeFindMethod(pubRoot, "EnsureEncodePipelines");
            var ctors = ensurePipelines.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                .Where(oc => oc.Type.ToString().StartsWith("PointCloudEncodePipeline<", StringComparison.Ordinal))
                .ToArray();
            Assert.Equal(2, ctors.Length);
            Assert.True(ctors.All(oc => oc.ArgumentList != null
                && oc.ArgumentList.Arguments.Count >= 10
                && oc.ArgumentList.Arguments[8].ToString() == "Debug.LogWarning"
                && oc.ArgumentList.Arguments[9].ToString() == "LogPointCloudDropDiagnostic"));
            Assert.True(ctors.Any(oc => oc.ArgumentList.Arguments[10].ToString()
                .StartsWith("\"[Foxglove] Draco point-cloud encode request replaced", StringComparison.Ordinal)));
            Assert.True(ctors.Any(oc => oc.ArgumentList.Arguments[10].ToString()
                .StartsWith("\"[Foxglove] PackedPointCloud native request replaced", StringComparison.Ordinal)));
        }

        [Fact]
        public void PointCloudRateGatesDiagnosticsAndDracoSidecarContractsHold()
        {
            var pubRoot = PcPipeParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            Assert.True(pubRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Any(v => v.Identifier.ValueText == "_deskewedPackedPointCloudMaxPublishRateHz"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "2f"));

            var editorRoot = PcPipeParse("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs");
            Assert.True(editorRoot.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Any(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText == "Deskewed Max Rate Hz"));

            var nativePubRoot = PcPipeParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.PackedPointCloud.cs");
            var tryQueue = PcPipeFindMethod(nativePubRoot, "TryQueueVirtualLidarPackedPointCloudFrame");
            var qDecl = tryQueue.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == "queueDeskewedOutput");
            Assert.True(qDecl.Initializer.Value.ToString()
                .StartsWith("motionSettings.EmitDeskewedOutput", StringComparison.Ordinal));
            Assert.True(qDecl.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "ShouldQueueDeskewedPackedPointCloudFrame"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "unixNs"));
            var mcDecl = tryQueue.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == "motionCompensation");
            Assert.True(mcDecl.Initializer.Value is ConditionalExpressionSyntax ce
                && ce.Condition.ToString() == "queueDeskewedOutput"
                && ce.WhenTrue.ToString().StartsWith("TryCreateMotionCompensationRequest(", StringComparison.Ordinal));
            Assert.True(mcDecl.SpanStart > qDecl.SpanStart);

            var motionPubRoot = PcPipeParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.MotionCompensation.cs");
            var shouldDeskew = PcPipeFindMethod(motionPubRoot, "ShouldQueueDeskewedPackedPointCloudFrame");
            Assert.True(shouldDeskew.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "FoxgloveTimeUtil.NowUnixTimeNs"));
            Assert.True(shouldDeskew.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Any(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_lastDeskewedPackedPointCloudPublishUnixNs"
                    && a.Right.ToString() == "timestampNs"));
            Assert.True(shouldDeskew.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_diagnostics.RecordDeskewRateSkip"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "_logPerformanceDiagnostics"));

            var dracoPubRoot = PcPipeParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Draco.cs");
            var shouldDraco = PcPipeFindMethod(dracoPubRoot, "ShouldQueueVirtualLidarDracoFrame", paramCount: 1);
            Assert.True(shouldDraco.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_diagnostics.RecordDracoRateSkip"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "_logPerformanceDiagnostics"));

            var diagRoot = PcPipeParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudPublishDiagnostics.cs");
            Assert.True(diagRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Any(f => f.Declaration.Type.ToString() == "int"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_deskewRateSkips")));
            Assert.True(diagRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Any(f => f.Declaration.Type.ToString() == "int"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_dracoRateSkips")));
            Assert.NotNull(PcPipeFindMethod(diagRoot, "RecordDeskewRateSkip"));
            Assert.NotNull(PcPipeFindMethod(diagRoot, "RecordDracoRateSkip"));
            var logIfReady = PcPipeFindMethod(diagRoot, "LogIfReady");
            Assert.True(logIfReady.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Any(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText.Contains("dracoRateSkip={8}", StringComparison.Ordinal)
                    && l.Token.ValueText.Contains("deskewRateSkip={9}", StringComparison.Ordinal)));
            Assert.True(logIfReady.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "Interlocked.Exchange"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].ToString() == "ref _deskewRateSkips"
                    && inv.ArgumentList.Arguments[1].ToString() == "0"));
            Assert.True(logIfReady.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "Interlocked.Exchange"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].ToString() == "ref _dracoRateSkips"
                    && inv.ArgumentList.Arguments[1].ToString() == "0"));

            var sidecarRoot = PcPipeParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/PointCloud/DracoPointCloudEncoderSidecar.cs");
            var sidecarCls = sidecarRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "DracoPointCloudEncoderSidecar");
            Assert.True(sidecarCls.AttributeLists.SelectMany(al => al.Attributes).Any(a =>
                a.Name.ToString() == "Obsolete"
                && a.ArgumentList != null
                && a.ArgumentList.Arguments.Count == 2
                && a.ArgumentList.Arguments[0].ToString() == "\"DracoPointCloudEncoderSidecar is spike-only. Use DracoPointCloudNativeEncoder for production.\""
                && a.ArgumentList.Arguments[1].ToString() == "false"));

            var workerRoot = PcPipeParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudWorkerEncoders.cs");
            Assert.True(workerRoot.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(id => id.Identifier.ValueText == "DracoPointCloudNativeEncoder"));
        }

        private static MethodDeclarationSyntax PcPipeFindMethod(SyntaxNode scope, string name, int? paramCount = null)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name
                    && (paramCount == null || m.ParameterList.Parameters.Count == paramCount.Value));

        private static SyntaxNode PcPipeParse(string relativePath)
            => CSharpSyntaxTree.ParseText(PcPipeReadText(relativePath)).GetRoot();

        private static string PcPipeReadText(string relativePath)
        {
            var full = Path.Combine(PcPipeRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return File.ReadAllText(full);
        }

        private static string PcPipeFindRepoRoot()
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
