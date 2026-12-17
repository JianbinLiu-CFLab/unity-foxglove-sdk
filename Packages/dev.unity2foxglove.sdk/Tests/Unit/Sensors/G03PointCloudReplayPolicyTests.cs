// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Phase", "187-R4-G03")]
    [Trait("Domain", "Sensors")]
    public sealed class G03PointCloudReplayPolicyTests
    {
        [Fact]
        public void UpdateUsesManagerSuppressionPolicyBeforeDrainingOrPublishing()
        {
            var source = TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            var method = TestSources.ExtractMethod(source, "protected virtual void Update()");

            Assert.Contains("if (_manager == null) return;", method, StringComparison.Ordinal);
            Assert.Contains("if (_manager.SuppressLivePublishersForReplay) return;", method, StringComparison.Ordinal);
            Assert.DoesNotContain("Runtime?.ReplayEnabled", method, StringComparison.Ordinal);
            Assert.True(
                method.IndexOf("SuppressLivePublishersForReplay", StringComparison.Ordinal)
                    < method.IndexOf("EnsureEncodePipelines", StringComparison.Ordinal));
        }

        [Fact]
        public void DracoVirtualLidarAdmissionUsesManagerSuppressionPolicy()
        {
            var source = TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Draco.cs");
            AssertSuppressionGate(
                TestSources.ExtractMethod(source, "internal bool TryQueueVirtualLidarDracoFrame("));
        }

        [Fact]
        public void PackedVirtualLidarAdmissionUsesManagerSuppressionPolicy()
        {
            var source = TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.PackedPointCloud.cs");
            AssertSuppressionGate(
                TestSources.ExtractMethod(source, "internal bool TryQueueVirtualLidarPackedPointCloudFrame("));
        }

        private static void AssertSuppressionGate(string method)
        {
            var parsed = SyntaxFactory.ParseMemberDeclaration(method) as MethodDeclarationSyntax;
            Assert.NotNull(parsed);
            var gateExpr = SyntaxFactory.ParseExpression("_manager == null || _manager.SuppressLivePublishersForReplay");
            var gateNode = parsed.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .FirstOrDefault(b => SyntaxFactory.AreEquivalent(b, gateExpr));
            Assert.NotNull(gateNode);
            Assert.False(parsed.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>()
                .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("Runtime?.ReplayEnabled"))));
            var resolveCall = parsed.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("ResolveManager()")));
            var returnCall = parsed.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .FirstOrDefault(m => SyntaxFactory.AreEquivalent(m, SyntaxFactory.ParseExpression("VirtualLidarPointSnapshotPool.Return")));
            Assert.NotNull(resolveCall);
            Assert.NotNull(returnCall);
            Assert.True(resolveCall.SpanStart < gateNode.SpanStart);
            Assert.True(gateNode.SpanStart < returnCall.SpanStart);
        }
    }
}
