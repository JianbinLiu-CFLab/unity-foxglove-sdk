// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Manager
{
    [Trait("Domain", "Manager")]
    public sealed class TopicLifecycleContractsTests
    {
        [Fact]
        public void TopicValidationAndParameterLifecycleContracts()
        {
            // All 6 manager publish/prepare entry points gate on !TryValidatePublishTopic(...) and return early.
            var pubRoot = ParseCSharp(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");
            var expectedOperations = new[]
            {
                "\"prepare schema publish\"",
                "\"prepare MsgPack publish\"",
                "\"publish JSON\"",
                "\"publish Terun JSON\"",
                "\"publish Protobuf\"",
                "\"publish MsgPack\"",
            };
            var guardIfs = pubRoot.DescendantNodes().OfType<IfStatementSyntax>()
                .Where(ifs => ifs.Condition is PrefixUnaryExpressionSyntax notExpr
                              && notExpr.IsKind(SyntaxKind.LogicalNotExpression)
                              && notExpr.Operand is InvocationExpressionSyntax inv
                              && InvokedName(inv) == "TryValidatePublishTopic")
                .ToArray();
            foreach (var opLiteral in expectedOperations)
            {
                var matchingIf = Assert.Single(
                    guardIfs,
                    ifs => ((InvocationExpressionSyntax)((PrefixUnaryExpressionSyntax)ifs.Condition).Operand)
                           .ArgumentList.Arguments[1].ToString() == opLiteral);
                var validateCall = (InvocationExpressionSyntax)((PrefixUnaryExpressionSyntax)matchingIf.Condition).Operand;
                Assert.Equal("topic", validateCall.ArgumentList.Arguments[0].ToString());
                Assert.Contains(matchingIf.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(), _ => true);
            }

            var isValidTopic = Assert.Single(
                pubRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "IsValidPublishTopic");
            Assert.Contains(isValidTopic.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TopicNameNormalizer.IsValidPublishTopic");

            var tryValidate = Assert.Single(
                pubRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryValidatePublishTopic");
            Assert.Contains(tryValidate.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.ToString() == "_warningDebounceState.LastInvalidPublishTopicWarningKey");

            // FoxgloveParameterComponent unregisters owned parameters on both OnDisable and OnDestroy.
            var paramCompRoot = ParseCSharp(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Parameters/FoxgloveParameterComponent.cs");
            foreach (var hook in new[] { "OnDisable", "OnDestroy" })
            {
                var hookMethod = Assert.Single(
                    paramCompRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => m.Identifier.ValueText == hook);
                Assert.Contains(hookMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    i => InvokedName(i) == "UnregisterRegisteredParameters");
            }
            var unregisterMethod = Assert.Single(
                paramCompRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "UnregisterRegisteredParameters");
            Assert.Contains(unregisterMethod.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>(),
                c => c.ToString() == "registration?.Dispose()");

            // Publisher gates both PublishMsgPack and Publish on !TryPreparePublishPayload(out var resolution) and reuses resolution.
            var pubClassRoot = ParseCSharp(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisher.cs");
            var updateMethod = Assert.Single(
                pubClassRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "Update");
            var prepIf = Assert.Single(
                updateMethod.DescendantNodes().OfType<IfStatementSyntax>(),
                ifs => ifs.Condition.ToString() == "!TryPreparePublishPayload(out var resolution)");
            Assert.Contains(prepIf.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(), _ => true);
            var publishMsgPackCall = Assert.Single(
                updateMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => InvokedName(i) == "PublishMsgPack"
                     && i.ArgumentList.Arguments.Count == 3
                     && i.ArgumentList.Arguments[2].ToString() == "resolution");
            var publishCall = Assert.Single(
                updateMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => InvokedName(i) == "Publish"
                     && i.ArgumentList.Arguments.Count == 3
                     && i.ArgumentList.Arguments[2].ToString() == "resolution");
            Assert.True(prepIf.Span.End <= publishMsgPackCall.SpanStart && prepIf.Span.End <= publishCall.SpanStart,
                "FoxglovePublisher.Update must gate both PublishMsgPack and Publish on TryPreparePublishPayload(out var resolution).");
        }

        private static CompilationUnitSyntax ParseCSharp(string relativePath)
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

        private static string InvokedName(InvocationExpressionSyntax call)
            => call.Expression switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText,
                _ => call.Expression.ToString()
            };
    }
}
