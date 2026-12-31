// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class SensorPublisherStateTests
    {
        [Fact]
        public void PointCloudPublishStateCachesPreparedDemandAndResetsCleanly()
        {
            var state = new PointCloudPublishState();

            Assert.False(state.TryGetPreparedDemand(out var initialWs, out var initialProvider));
            Assert.False(initialWs);
            Assert.False(initialProvider);

            state.SetPreparedDemand(publishWebSocket: true, publishProvider: false);
            Assert.True(state.TryGetPreparedDemand(out var ws1, out var provider1));
            Assert.True(ws1);
            Assert.False(provider1);

            state.SetPreparedDemand(publishWebSocket: false, publishProvider: true);
            Assert.True(state.TryGetPreparedDemand(out var ws2, out var provider2));
            Assert.False(ws2);
            Assert.True(provider2);

            state.ClearPreparedDemand();
            Assert.False(state.TryGetPreparedDemand(out var clearedWs, out var clearedProvider));
            Assert.False(clearedWs);
            Assert.False(clearedProvider);

            // Source-driven ownership suppression and one-shot warning gate.
            Assert.False(state.ShouldSuppressTransformFallback(suppressAfterSourceFrames: true));
            state.MarkSourceDriven();
            Assert.True(state.ShouldSuppressTransformFallback(suppressAfterSourceFrames: true));
            Assert.False(state.ShouldSuppressTransformFallback(suppressAfterSourceFrames: false));
            Assert.True(state.ShouldLogTransformFallbackSuppressedWarning());
            Assert.False(state.ShouldLogTransformFallbackSuppressedWarning());

            state.ResetSourceDriven();
            Assert.False(state.ShouldSuppressTransformFallback(suppressAfterSourceFrames: true));
            Assert.True(state.ShouldLogTransformFallbackSuppressedWarning());
        }

        [Fact]
        public void CameraCaptureGenerationPolicyRejectsDestroyedInactiveAndStaleGenerationCallbacks()
        {
            Assert.True(CameraCaptureGenerationPolicy.Accepts(destroyed: false, active: true, callbackGeneration: 5, currentGeneration: 5));
            Assert.False(CameraCaptureGenerationPolicy.Accepts(destroyed: true, active: true, callbackGeneration: 5, currentGeneration: 5));
            Assert.False(CameraCaptureGenerationPolicy.Accepts(destroyed: false, active: false, callbackGeneration: 5, currentGeneration: 5));
            Assert.False(CameraCaptureGenerationPolicy.Accepts(destroyed: false, active: true, callbackGeneration: 4, currentGeneration: 5));
            Assert.False(CameraCaptureGenerationPolicy.Accepts(destroyed: false, active: true, callbackGeneration: 6, currentGeneration: 5));
        }

        [Fact]
        public void CameraAndPointCloudPublisherSourcesExposeProtectedSignatureReadbackBoundsAndGenerationTracking()
        {
            var repoRoot = LocateSensorsRepoRoot();
            var publishersDir = Path.Combine(
                repoRoot, "Packages", "backends", "dev.terun.foxglove", "Runtime", "Schemas", "Proto", "Publishers");

            // 100B-1/2/3: PointCloud publisher keeps PointCloudPublishState demand caching and protected virtual PublishPreparedFrame.
            var pcFiles = Directory.GetFiles(publishersDir, "FoxglovePointCloudPublisher*.cs", SearchOption.TopDirectoryOnly);
            Assert.NotEmpty(pcFiles);
            var pcRoots = pcFiles.Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f)).GetRoot()).ToList();

            Assert.Contains(
                pcRoots.SelectMany(r => r.DescendantNodes().OfType<FieldDeclarationSyntax>()),
                f => string.Equals(f.Declaration.Type.ToString(), "PointCloudPublishState", StringComparison.Ordinal)
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_publishState"));

            var publishPrepared = pcRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Single(m => m.Identifier.ValueText == "PublishPreparedFrame"
                             && m.ParameterList.Parameters.Count == 2);
            var modTexts = publishPrepared.Modifiers.Select(t => t.ValueText).ToHashSet(StringComparer.Ordinal);
            Assert.True(modTexts.Contains("protected") && modTexts.Contains("virtual"));
            Assert.Equal("void", publishPrepared.ReturnType.ToString());
            Assert.Equal(2, publishPrepared.ParameterList.Parameters.Count);
            Assert.Equal("PointCloudFrame", publishPrepared.ParameterList.Parameters[0].Type?.ToString());
            Assert.Equal("ulong", publishPrepared.ParameterList.Parameters[1].Type?.ToString());

            var pcInvocations = pcRoots
                .SelectMany(r => r.DescendantNodes().OfType<InvocationExpressionSyntax>())
                .Select(inv => ExtractSensorInvocationName(inv))
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("SetPreparedPublishDemand", pcInvocations);
            Assert.Contains("ClearPreparedPublishDemand", pcInvocations);
            Assert.Contains("TryGetPreparedPublishDemand", pcInvocations);

            // 57D-1/2/3 + 100C-1..3: Main camera publisher has [SerializeField, Min(1)] _maxPendingReadbacks, clamp >= 1, and generation drain tracking.
            var camFiles = Directory.GetFiles(publishersDir, "FoxgloveCameraPublisher*.cs", SearchOption.TopDirectoryOnly);
            Assert.NotEmpty(camFiles);
            var camRoots = camFiles.Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f)).GetRoot()).ToList();

            var maxReadbacksField = camRoots
                .SelectMany(r => r.DescendantNodes().OfType<FieldDeclarationSyntax>())
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_maxPendingReadbacks"));
            var attrNames = maxReadbacksField.AttributeLists
                .SelectMany(a => a.Attributes)
                .Select(a => a.Name.ToString())
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("SerializeField", attrNames);
            Assert.Contains("Min", attrNames);

            var clampCalls = camRoots
                .SelectMany(r => r.DescendantNodes().OfType<InvocationExpressionSyntax>())
                .Where(inv => ExtractSensorInvocationName(inv) == "Max"
                              && inv.ArgumentList.Arguments.Count == 2
                              && inv.ArgumentList.Arguments[0].ToString() == "1"
                              && inv.ArgumentList.Arguments[1].ToString() == "_maxPendingReadbacks")
                .ToList();
            Assert.NotEmpty(clampCalls);

            AssertCameraGenerationWiring(camRoots, legacy: false);

            var legacyRoot = CSharpSyntaxTree.ParseText(
                File.ReadAllText(Path.Combine(publishersDir, "FoxgloveCompressedVideoCameraPublisher.cs"))).GetRoot();
            AssertCameraGenerationWiring(new[] { legacyRoot }, legacy: true);
        }

        private static void AssertCameraGenerationWiring(
            IReadOnlyList<Microsoft.CodeAnalysis.SyntaxNode> roots,
            bool legacy)
        {
            var fieldNames = roots
                .SelectMany(r => r.DescendantNodes().OfType<FieldDeclarationSyntax>())
                .SelectMany(f => f.Declaration.Variables)
                .Select(v => v.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("_captureGeneration", fieldNames);
            Assert.Contains("_cleanupWhenReadbacksDrain", fieldNames);

            var methods = roots.SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>()).ToList();
            var schedule = methods.Single(m => m.Identifier.ValueText == "LateUpdate");
            var snapshot = schedule.Body.Statements.OfType<LocalDeclarationStatementSyntax>()
                .SelectMany(statement => statement.Declaration.Variables)
                .Single(v => v.Identifier.ValueText == (legacy ? "generation" : "captureIdentity"));
            var generation = legacy
                ? snapshot.Initializer.Value
                : Assert.IsType<ObjectCreationExpressionSyntax>(snapshot.Initializer.Value)
                    .ArgumentList.Arguments[0].Expression;
            Assert.True(SyntaxFactory.AreEquivalent(
                SyntaxFactory.ParseExpression(legacy ? "_captureGeneration" : "Volatile.Read(ref _captureGeneration)"),
                generation));

            var request = schedule.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => SyntaxFactory.AreEquivalent(
                    inv.Expression, SyntaxFactory.ParseExpression("AsyncGPUReadback.Request")));
            Assert.True(snapshot.Span.End < request.SpanStart);
            var callback = Assert.IsType<SimpleLambdaExpressionSyntax>(request.ArgumentList.Arguments.Last().Expression);
            var parameter = callback.Parameter.Identifier.Text;
            var expectedCall = legacy
                ? $"OnReadbackComplete({parameter}, generation, renderUnixNs)"
                : $"OnReadbackComplete({parameter}, captureIdentity)";
            Assert.True(SyntaxFactory.AreEquivalent(SyntaxFactory.ParseExpression(expectedCall), callback.Body));

            var handler = methods.Single(m => m.Identifier.ValueText == "OnReadbackComplete");
            var completion = handler.Body.Statements.OfType<TryStatementSyntax>().Single(t => t.Finally != null);
            AssertReadbackCompletion(completion.Finally.Block, legacy
                ? "CompletePendingReadback()"
                : "CompletePendingReadback(identity.Generation)");
            if (!legacy)
            {
                var scheduling = request.Ancestors().OfType<TryStatementSyntax>().First();
                AssertReadbackCompletion(Assert.Single(scheduling.Catches).Block,
                    "CompletePendingReadback(captureIdentity.Generation)");
            }
        }

        private static void AssertReadbackCompletion(BlockSyntax block, string expectedCall)
        {
            var call = block.Statements.OfType<ExpressionStatementSyntax>()
                .Select(statement => statement.Expression).OfType<InvocationExpressionSyntax>()
                .Single(inv => ExtractSensorInvocationName(inv) == "CompletePendingReadback");
            Assert.True(SyntaxFactory.AreEquivalent(SyntaxFactory.ParseExpression(expectedCall), call));
        }

        private static string ExtractSensorInvocationName(InvocationExpressionSyntax inv)
        {
            if (inv.Expression is IdentifierNameSyntax id)
                return id.Identifier.ValueText;
            if (inv.Expression is MemberAccessExpressionSyntax member)
                return member.Name.Identifier.ValueText;
            return inv.Expression.ToString();
        }

        private static string LocateSensorsRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
