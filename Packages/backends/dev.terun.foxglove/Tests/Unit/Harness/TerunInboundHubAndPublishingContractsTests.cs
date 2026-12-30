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
    public sealed class TerunInboundHubAndPublishingContractsTests
    {
        private static readonly string P42FrRepoRoot = P42FrFindRepoRoot();

        [Fact]
        public void FoxgloveLogHubTriggerAndReplaySuppressionContractsHold()
        {
            var lifecycle = P42FrParse(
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

            var publishing = P42FrParse(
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

            var managerPublishing = P42FrParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");
            Assert.Contains(
                managerPublishing.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "SuppressLivePublishersForReplay");
        }

        [Fact]
        public void TerunInboundQueueLimitsAndLocalServiceContractsHold()
        {
            var inputSource = P42FrParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/TerunInputSource.cs");
            Assert.Contains(
                inputSource.DescendantNodes().OfType<InterfaceDeclarationSyntax>(),
                i => i.Identifier.ValueText == "IFoxgloveInputSource");

            var inboundJson = P42FrParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/TerunInboundJson.cs");
            Assert.Contains(
                inboundJson.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "ContainsForbiddenTypeHint");
            var tryToken = inboundJson.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "TryToken");
            Assert.Contains(
                tryToken.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ContainsForbiddenTypeHint");

            var clientEvents = P42FrParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.ClientEvents.cs");
            Assert.Contains(
                clientEvents.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Type.ToString() == "BoundedEventQueue<ClientEvent>");
            var drainQueue = clientEvents.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "DrainClientEventQueue");
            Assert.Contains(
                drainQueue.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "queue.DrainTo"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "_clientEventDrainScratch");
            Assert.Contains(
                clientEvents.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_clientEventDispatchState.Invoke");

            var hub = P42FrParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveInputHub.cs");
            Assert.Contains(
                hub.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                    && a.Left.ToString() == "_manager.OnClientMessageWithEncoding"
                    && a.Right.ToString() == "OnClientMessage");
            Assert.Contains(
                hub.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_router.MaxPayloadBytes"
                    && a.Right.ToString() == "policy.MaxPayloadBytes");
            Assert.Contains(
                hub.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_router.MaxMessagesPerSecondPerTopic"
                    && a.Right.ToString() == "policy.TransportAdmissionRateLimitHz");

            var subSession = P42FrParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunSubscriptionSession.cs");
            var subIdentifiers = subSession.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Select(id => id.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("ConfiguredTerunSubscriptionMaxMessagesPerSecondPerTopic", subIdentifiers);
            Assert.Contains("TerunSubscriptionMaxPayloadBytes", subIdentifiers);

            var localService = P42FrParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/TerunService/FoxgloveLocalServiceCall.cs");
            var statusEnum = localService.DescendantNodes().OfType<EnumDeclarationSyntax>()
                .Single(e => e.Identifier.ValueText == "FoxgloveLocalServiceCallStatus");
            Assert.Contains(statusEnum.Members, m => m.Identifier.ValueText == "TimedOut");
        }

        private static SyntaxNode P42FrParse(string relativePath)
            => CSharpSyntaxTree.ParseText(
                File.ReadAllText(Path.Combine(P42FrRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)))).GetRoot();

        private static string P42FrFindRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }

            throw new DirectoryNotFoundException("Repository root not found.");
        }
    }
}
