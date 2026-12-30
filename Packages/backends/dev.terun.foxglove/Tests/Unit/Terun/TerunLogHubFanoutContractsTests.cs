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

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunLogHubFanoutContractsTests
    {
        [Fact]
        public void FoxgloveLogHubOrderedBusFanoutAndDemandGatingContracts()
        {
            // FoxgloveLogHub publishes to external transports before gating FoxgloveLog_PublishToBus on FoxgloveLog_HasBusSubscribers.
            var hubPubRoot = ParseTerunContractCSharp(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/Decomposed/FoxgloveLogHub/PublishingAndEncoding.cs");
            var transportPublish = Assert.Single(
                hubPubRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_manager.PublishGeneratedTransports");
            var demandCheck = Assert.Single(
                hubPubRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => TerunContractInvokedName(i) == "FoxgloveLog_HasBusSubscribers");
            var busPublish = Assert.Single(
                hubPubRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => TerunContractInvokedName(i) == "FoxgloveLog_PublishToBus");
            var demandDecl = Assert.Single(
                hubPubRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "demanded");
            var demandOr = Assert.IsType<BinaryExpressionSyntax>(demandDecl.Initializer?.Value);
            Assert.True(demandOr.IsKind(SyntaxKind.LogicalOrExpression));
            Assert.Equal(
                "!(source is IFoxgloveTopicBusDemandSource demand)",
                System.Text.RegularExpressions.Regex.Replace(demandOr.Left.ToString(), @"\s+", " ").Trim());
            var demandCall = Assert.IsType<InvocationExpressionSyntax>(demandOr.Right);
            Assert.Equal(
                "demand.FoxgloveLog_HasBusSubscribers",
                System.Text.RegularExpressions.Regex.Replace(demandCall.Expression.ToString(), @"\s+", "").Trim());
            Assert.Equal(2, demandCall.ArgumentList.Arguments.Count);
            Assert.Equal("topicIndex", demandCall.ArgumentList.Arguments[0].ToString());
            Assert.Equal("_topicBus", demandCall.ArgumentList.Arguments[1].ToString());
            Assert.True(transportPublish.Span.End <= demandCheck.SpanStart,
                "FoxgloveLogHub must publish generated transports before checking bus subscriber demand.");
            Assert.True(demandCheck.Span.End <= busPublish.SpanStart,
                "FoxgloveLogHub must check FoxgloveLog_HasBusSubscribers before calling FoxgloveLog_PublishToBus.");
            var demandedIf = Assert.Single(
                busPublish.Ancestors().OfType<IfStatementSyntax>(),
                ifs => ifs.Condition.ToString() == "demanded");
            Assert.Contains(busPublish, demandedIf.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>());

            // PublishDispatchEmitter gates generated bus payload construction behind !bus.HasSubscribers(...).
            var dispatchRoot = ParseTerunContractCSharp(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/Decomposed/PublishDispatchEmitter/PublishDispatchEmitter.Dispatch.cs");
            var emitMethod = Assert.Single(
                dispatchRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "EmitPublishToBus");
            var dispatchTextNodes = emitMethod.DescendantNodes().OfType<InterpolatedStringExpressionSyntax>()
                .Select(s => s.ToString())
                .ToArray();
            Assert.Contains(dispatchTextNodes, s => s.Contains("if (!bus.HasSubscribers(", StringComparison.Ordinal) && s.Contains("break;", StringComparison.Ordinal));
            Assert.Contains(dispatchTextNodes, s => s.Contains("return bus.HasSubscribers(", StringComparison.Ordinal));
        }

        private static CompilationUnitSyntax ParseTerunContractCSharp(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected file: " + relativePath);
            var options = new CSharpParseOptions(preprocessorSymbols: new[]
            {
                "UNITY_5_3_OR_NEWER",
                "UNITY_EDITOR",
                "UNITY_EDITOR_WIN",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY"
            });
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static string TerunContractInvokedName(InvocationExpressionSyntax call)
        {
            return call.Expression switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText,
                _ => call.Expression.ToString()
            };
        }
    }
}
