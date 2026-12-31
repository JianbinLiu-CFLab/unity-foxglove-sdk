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
    [Trait("Domain", "Sensors")]
    public sealed class PointCloudQosContractTests
    {
        private static readonly string PublishersDir =
            Path.Combine("Packages", "backends", "dev.terun.foxglove", "Runtime", "Schemas", "Proto", "Publishers");

        [Fact]
        public void PointCloudPublisherQosOrderAndDemandPreflightContracts()
        {
            var reducerRoot = ParsePointCloudSourceFile(Path.Combine(PublishersDir, "PointCloudQoSReducer.cs"));
            var prepare = Assert.Single(reducerRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "PrepareFrameForQoS" && m.ParameterList.Parameters.Count == 9);
            var voxelEnum = prepare.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .First(ma => SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("PointCloudSamplingMode.VoxelGrid")));
            var voxelCall = FindFirstPointCloudInvocation(prepare, "BuildVoxelSampleIndices");
            var uniformCall = FindFirstPointCloudInvocation(prepare, "BuildUniformSampleIndices");
            Assert.True(voxelEnum.SpanStart < voxelCall.SpanStart,
                "PrepareFrameForQoS must check PointCloudSamplingMode.VoxelGrid before voxel sampling.");
            Assert.True(voxelCall.SpanStart < uniformCall.SpanStart,
                "PrepareFrameForQoS must allow uniform fallback after voxel sampling.");

            var publisherRoot = ParsePointCloudSourceFile(Path.Combine(PublishersDir, "FoxglovePointCloudPublisher.cs"));
            foreach (var methodName in new[] { "Update", "PublishFrame" })
            {
                var method = Assert.Single(publisherRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => m.Identifier.ValueText == methodName);
                var preflight = FindFirstPointCloudInvocation(method, "ShouldPreparePublishPayload");
                var qos = FindFirstPointCloudInvocation(method, "PrepareFrameForQoS");
                Assert.True(preflight.SpanStart < qos.SpanStart,
                    $"{methodName} must preflight demand before PrepareFrameForQoS.");
            }
        }

        [Fact]
        public void PointCloudPublisherDracoSnapshotDiagnosticsAndFallbackContracts()
        {
            var partials = ParsePointCloudPublisherPartials();
            var fields = partials.SelectMany(r => r.DescendantNodes().OfType<FieldDeclarationSyntax>()).ToArray();
            var declarators = fields.SelectMany(f => f.Declaration.Variables).ToArray();
            var fieldNames = declarators.Select(v => v.Identifier.ValueText).ToHashSet(StringComparer.Ordinal);
            var methods = partials.SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>()).ToArray();
            var methodNames = methods.Select(m => m.Identifier.ValueText).ToHashSet(StringComparer.Ordinal);

            // Opt-in diagnostics & Stopwatch alias isolation (no ambiguous using System.Diagnostics).
            Assert.Contains("_logPerformanceDiagnostics", fieldNames);
            Assert.Contains(fields, f =>
                f.Declaration.Type.ToString() == "PointCloudPublishDiagnostics"
                && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_diagnostics"));
            Assert.Contains(fields, f =>
                f.Declaration.Type.ToString() == "PointCloudEncodePipeline<DracoEncodeRequest, DracoEncodeResult>"
                && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_dracoEncodePipeline"));

            foreach (var root in partials)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<UsingDirectiveSyntax>(),
                    u => u.Alias == null && u.Name.ToString() == "System.Diagnostics");
                Assert.DoesNotContain(root.DescendantNodes().OfType<UsingDirectiveSyntax>(),
                    u => u.Alias == null && u.Name.ToString() == "Unity.FoxgloveSDK.Sensors.Lidar");
            }
            Assert.Contains(partials.SelectMany(r => r.DescendantNodes().OfType<UsingDirectiveSyntax>()),
                u => u.Alias?.Name.Identifier.ValueText == "Stopwatch" && u.Name.ToString() == "System.Diagnostics.Stopwatch");

            // Native Draco off-thread snapshot bypass.
            Assert.Contains("TryQueueVirtualLidarDracoFrame", methodNames);
            Assert.Contains("QueueVirtualLidarDracoEncode", methodNames);
            Assert.Contains(partials.SelectMany(r => r.DescendantNodes().OfType<ArrayTypeSyntax>()),
                a => a.ElementType.ToString() == "VirtualLidarPointData");
            Assert.Contains(partials.SelectMany(r => r.DescendantNodes().OfType<InvocationExpressionSyntax>()),
                call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("_diagnostics.RecordPrepared(_logPerformanceDiagnostics, pointCount)")));

            var allMethods = partials.SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>()).ToArray();

            // Native Draco visualization publish rate cap and caller wiring.
            var defaultCap = Assert.Single(declarators, v => v.Identifier.ValueText == "DefaultNativeDracoMaxPublishRateHz");
            Assert.True(SyntaxFactory.AreEquivalent(defaultCap.Initializer.Value, SyntaxFactory.ParseExpression("6f")));
            var rateCapField = Assert.Single(declarators, v => v.Identifier.ValueText == "_nativeDracoMaxPublishRateHz");
            Assert.True(SyntaxFactory.AreEquivalent(rateCapField.Initializer.Value, SyntaxFactory.ParseExpression("DefaultNativeDracoMaxPublishRateHz")));
            Assert.Contains("_lastNativeDracoPublishUnixNs", fieldNames);

            var tryQueueDraco = Assert.Single(allMethods, m => m.Identifier.ValueText == "TryQueueVirtualLidarDracoFrame");
            var rateGateGuard = Assert.Single(tryQueueDraco.DescendantNodes().OfType<IfStatementSyntax>(),
                branch => SyntaxFactory.AreEquivalent(branch.Condition, SyntaxFactory.ParseExpression("!ShouldQueueVirtualLidarDracoFrame(unixNs)")));
            Assert.Null(rateGateGuard.Else);
            var rateGuardReturnPool = Assert.Single(rateGateGuard.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("VirtualLidarPointSnapshotPool.Return(points)")));
            var rateGuardEarlyReturn = Assert.Single(rateGateGuard.Statement.DescendantNodes().OfType<ReturnStatementSyntax>(),
                ret => ret.Expression != null && ret.Expression.IsKind(SyntaxKind.TrueLiteralExpression));
            Assert.True(rateGuardReturnPool.Span.End < rateGuardEarlyReturn.SpanStart);
            Assert.DoesNotContain(rateGateGuard.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => call.Expression is SimpleNameSyntax name && name.Identifier.ValueText == "QueueVirtualLidarDracoEncode");
            var queueDracoCall = Assert.Single(tryQueueDraco.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => call.Expression is SimpleNameSyntax name && name.Identifier.ValueText == "QueueVirtualLidarDracoEncode");
            Assert.True(rateGateGuard.Span.End < queueDracoCall.SpanStart);

            var shouldQueueDraco = Assert.Single(allMethods, m => m.Identifier.ValueText == "ShouldQueueVirtualLidarDracoFrame");
            var nonPositiveRateGuard = Assert.Single(shouldQueueDraco.DescendantNodes().OfType<IfStatementSyntax>(),
                branch => SyntaxFactory.AreEquivalent(branch.Condition, SyntaxFactory.ParseExpression("rateHz <= 0f")));
            Assert.Contains(nonPositiveRateGuard.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(),
                ret => ret.Expression != null && ret.Expression.IsKind(SyntaxKind.TrueLiteralExpression));
            var rateGateDecision = Assert.Single(shouldQueueDraco.DescendantNodes().OfType<IfStatementSyntax>(),
                branch => SyntaxFactory.AreEquivalent(
                    branch.Condition,
                    SyntaxFactory.ParseExpression("!PointCloudPublishRateGate.ShouldPublish(ref _lastNativeDracoPublishUnixNs, timestampNs, intervalNs)")));
            Assert.Contains(rateGateDecision.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>(),
                call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("_diagnostics.RecordDracoRateSkip(_logPerformanceDiagnostics)")));
            Assert.Contains(rateGateDecision.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(),
                ret => ret.Expression != null && ret.Expression.IsKind(SyntaxKind.FalseLiteralExpression));

            // Transform fallback suppression after source-driven frames and caller wiring.
            Assert.Contains("_suppressTransformFallbackAfterSourceFrames", fieldNames);
            var markSourceDriven = Assert.Single(allMethods, m => m.Identifier.ValueText == "MarkSourceDrivenPointCloud");
            Assert.Contains(markSourceDriven.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("_publishState.MarkSourceDriven()")));
            var shouldSuppressFallback = Assert.Single(allMethods, m => m.Identifier.ValueText == "ShouldSuppressTransformFallback");
            Assert.NotNull(shouldSuppressFallback.ExpressionBody);
            Assert.True(SyntaxFactory.AreEquivalent(
                shouldSuppressFallback.ExpressionBody.Expression,
                SyntaxFactory.ParseExpression("_publishState.ShouldSuppressTransformFallback(_suppressTransformFallbackAfterSourceFrames)")));

            foreach (var sourceEntryName in new[] { "SetFrame", "PublishFrame" })
            {
                var entryMethod = Assert.Single(allMethods, m => m.Identifier.ValueText == sourceEntryName);
                var markBranch = Assert.Single(entryMethod.DescendantNodes().OfType<IfStatementSyntax>(),
                    branch => SyntaxFactory.AreEquivalent(branch.Condition, SyntaxFactory.ParseExpression("frame != null")));
                Assert.Contains(markBranch.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>(),
                    call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("MarkSourceDrivenPointCloud()")));
            }
            foreach (var lidarEntryName in new[] { "TryQueueVirtualLidarDracoFrame", "TryQueueVirtualLidarPackedPointCloudFrame" })
            {
                var entryMethod = Assert.Single(allMethods, m => m.Identifier.ValueText == lidarEntryName);
                var markBranch = Assert.Single(entryMethod.DescendantNodes().OfType<IfStatementSyntax>(),
                    branch => SyntaxFactory.AreEquivalent(branch.Condition, SyntaxFactory.ParseExpression("points != null && pointCount > 0")));
                Assert.Contains(markBranch.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>(),
                    call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("MarkSourceDrivenPointCloud()")));
            }

            Assert.Contains(fields, f =>
                f.Declaration.Type.ToString() == "TransformPointCloudSource"
                && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_transformPointCloudSource"));
            var updateMethod = Assert.Single(allMethods, m => m.Identifier.ValueText == "Update");
            var suppressFallbackGuard = Assert.Single(updateMethod.DescendantNodes().OfType<IfStatementSyntax>(),
                branch => SyntaxFactory.AreEquivalent(branch.Condition, SyntaxFactory.ParseExpression("pendingFrame == null && ShouldSuppressTransformFallback()")));
            Assert.Null(suppressFallbackGuard.Else);
            Assert.Contains(suppressFallbackGuard.Statement.DescendantNodes().OfType<LiteralExpressionSyntax>()
                    .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression)),
                lit => lit.Token.ValueText.IndexOf("PointCloud transform fallback suppressed", StringComparison.Ordinal) >= 0);
            Assert.Contains(suppressFallbackGuard.Statement.DescendantNodes().OfType<ReturnStatementSyntax>(),
                ret => ret.Expression == null);
            var createTransformFallbackCall = Assert.Single(updateMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => SyntaxFactory.AreEquivalent(call.Expression, SyntaxFactory.ParseExpression("_transformPointCloudSource.CreateFrameFromTransforms")));
            Assert.True(suppressFallbackGuard.Span.End < createTransformFallbackCall.SpanStart);

            // Opt-in diagnostics are never auto-enabled in publisher code.
            Assert.DoesNotContain(partials.SelectMany(r => r.DescendantNodes().OfType<InvocationExpressionSyntax>()),
                call => call.Expression is SimpleNameSyntax name && name.Identifier.ValueText == "SetPrivateField"
                     && call.ArgumentList.Arguments.Count >= 3
                     && call.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax argLit
                     && argLit.Token.ValueText == "_logPerformanceDiagnostics"
                     && call.ArgumentList.Arguments[2].Expression.IsKind(SyntaxKind.TrueLiteralExpression));
        }

        private static SyntaxNode[] ParsePointCloudPublisherPartials()
        {
            var dir = Path.Combine(TestSources.RepoRoot, PublishersDir);
            var files = Directory.GetFiles(dir, "FoxglovePointCloudPublisher*.cs", SearchOption.TopDirectoryOnly)
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToArray();
            Assert.NotEmpty(files);
            return files.Select(path => ParseAbsolutePointCloudFile(path)).ToArray();
        }

        private static SyntaxNode ParsePointCloudSourceFile(string relativePath)
            => ParseAbsolutePointCloudFile(Path.Combine(TestSources.RepoRoot, relativePath));

        private static SyntaxNode ParseAbsolutePointCloudFile(string absolutePath)
        {
            Assert.True(File.Exists(absolutePath), "Missing source file: " + absolutePath);
            var options = CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN");
            return CSharpSyntaxTree.ParseText(File.ReadAllText(absolutePath), options, absolutePath).GetRoot();
        }

        private static InvocationExpressionSyntax FindFirstPointCloudInvocation(MethodDeclarationSyntax method, string invocationName)
        {
            var matches = method.DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .Where(call =>
                    call.Expression is SimpleNameSyntax simple && simple.Identifier.ValueText == invocationName
                    || call.Expression is MemberAccessExpressionSyntax ma && ma.Name.Identifier.ValueText == invocationName)
                .OrderBy(call => call.SpanStart)
                .ToArray();
            Assert.NotEmpty(matches);
            return matches[0];
        }
    }
}
