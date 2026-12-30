// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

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
    public sealed class TerunLogHubTriggerContractsTests
    {
        [Fact]
        public void FoxgloveLogHubTriggerAndReplaySuppressionContractsHold()
        {
            var lifecycle = Parse(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/Decomposed/FoxgloveLogHub/LifecycleAndRegistration.cs");
            var trigger = lifecycle.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Trigger");
            var mods = trigger.Modifiers.Select(m => m.Kind()).OrderBy(k => k).ToArray();
            Assert.Equal(new[] { SyntaxKind.PublicKeyword, SyntaxKind.StaticKeyword }.OrderBy(k => k), mods);
            Assert.Equal("bool", trigger.ReturnType.ToString());
            Assert.Equal(2, trigger.ParameterList.Parameters.Count);
            Assert.Equal("IFoxgloveLogSource", trigger.ParameterList.Parameters[0].Type?.ToString());
            Assert.Equal("source", trigger.ParameterList.Parameters[0].Identifier.ValueText);
            Assert.Equal("int", trigger.ParameterList.Parameters[1].Type?.ToString());
            Assert.Equal("topicIndex", trigger.ParameterList.Parameters[1].Identifier.ValueText);
            Assert.Contains(
                trigger.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "instance.TryPublish"
                    && inv.ArgumentList.Arguments.Count == 3
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "source"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "topicIndex"
                    && inv.ArgumentList.Arguments[2].NameColon?.Name.Identifier.ValueText == "explicitTrigger"
                    && inv.ArgumentList.Arguments[2].Expression.IsKind(SyntaxKind.TrueLiteralExpression));

            var publishing = Parse(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/Decomposed/FoxgloveLogHub/PublishingAndEncoding.cs");
            var tryPublish = publishing.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "TryPublish");
            Assert.Contains(
                tryPublish.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.LessThanExpression)
                    && b.Left.ToString() == "topicIndex"
                    && b.Right.ToString() == "0");
            Assert.Contains(
                tryPublish.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.GreaterThanOrEqualExpression)
                    && b.Left.ToString() == "topicIndex"
                    && b.Right.ToString() == "state.Topics.Length");
            Assert.Contains(
                tryPublish.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "capture.FoxgloveLog_BeginCapture");
            Assert.Contains(
                tryPublish.DescendantNodes().OfType<FinallyClauseSyntax>(),
                fin => fin.DescendantNodes().OfType<MemberBindingExpressionSyntax>()
                    .Any(m => m.Name.Identifier.ValueText == "FoxgloveLog_EndCapture"));

            var managerPublishing = Parse(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");
            Assert.Contains(
                managerPublishing.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "SuppressLivePublishersForReplay");
        }

        private static SyntaxNode Parse(string relativePath)
            => CSharpSyntaxTree.ParseText(
                File.ReadAllText(Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)))).GetRoot();
    }
}
