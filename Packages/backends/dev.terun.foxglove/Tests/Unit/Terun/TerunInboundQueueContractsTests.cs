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
    public sealed class TerunInboundQueueContractsTests
    {
        [Fact]
        public void TerunInboundQueueLimitsAndLocalServiceContractsHold()
        {
            var inputSource = Parse(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/TerunInputSource.cs");
            Assert.Contains(
                inputSource.DescendantNodes().OfType<InterfaceDeclarationSyntax>(),
                i => i.Identifier.ValueText == "IFoxgloveInputSource");

            var inboundJson = Parse(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/TerunInboundJson.cs");
            Assert.Contains(
                inboundJson.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "ContainsForbiddenTypeHint");
            var tryToken = inboundJson.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "TryToken");
            Assert.Contains(
                tryToken.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ContainsForbiddenTypeHint");

            var clientEvents = Parse(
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

            var hub = Parse(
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

            var subSession = Parse(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunSubscriptionSession.cs");
            var subIdentifiers = subSession.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Select(id => id.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("ConfiguredTerunSubscriptionMaxMessagesPerSecondPerTopic", subIdentifiers);
            Assert.Contains("TerunSubscriptionMaxPayloadBytes", subIdentifiers);

            var localService = Parse(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/TerunService/FoxgloveLocalServiceCall.cs");
            var statusEnum = localService.DescendantNodes().OfType<EnumDeclarationSyntax>()
                .Single(e => e.Identifier.ValueText == "FoxgloveLocalServiceCallStatus");
            Assert.Contains(statusEnum.Members, m => m.Identifier.ValueText == "TimedOut");
        }

        private static SyntaxNode Parse(string relativePath)
            => CSharpSyntaxTree.ParseText(
                File.ReadAllText(Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)))).GetRoot();
    }
}
