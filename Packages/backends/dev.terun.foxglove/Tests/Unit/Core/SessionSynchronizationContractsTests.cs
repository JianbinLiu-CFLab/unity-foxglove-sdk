// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    [Trait("Domain", "Core")]
    public sealed class SessionSynchronizationContractsTests
    {
        [Fact]
        public void SessionSynchronizationAndGraphAtomicityContractsHold()
        {
            var session = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession/FoxgloveSession.cs");
            var warnLock = FindFieldDeclarator(session, "_subscriptionBudgetWarnedClientsLock");
            var warnLockDecl = Assert.IsType<FieldDeclarationSyntax>(warnLock.Parent.Parent);
            Assert.Contains(warnLockDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(warnLockDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.DoesNotContain(warnLockDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("object", warnLockDecl.Declaration.Type.ToString());
            Assert.NotNull(warnLock.Initializer);
            Assert.True(
                (warnLock.Initializer.Value is ImplicitObjectCreationExpressionSyntax implicitNew
                    && implicitNew.ArgumentList.Arguments.Count == 0)
                || (warnLock.Initializer.Value is ObjectCreationExpressionSyntax obj
                    && obj.Type.ToString() == "object"
                    && (obj.ArgumentList == null || obj.ArgumentList.Arguments.Count == 0)));
            var sessionLifecycle = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession/FoxgloveSession.Lifecycle.cs");
            var sessionTransport = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession/FoxgloveSession.TransportEvents.cs");
            Assert.Contains(sessionLifecycle.DescendantNodes().OfType<LockStatementSyntax>(),
                l => l.Expression.ToString() == "_subscriptionBudgetWarnedClientsLock");
            Assert.Contains(sessionTransport.DescendantNodes().OfType<LockStatementSyntax>(),
                l => l.Expression.ToString() == "_subscriptionBudgetWarnedClientsLock");

            var connection = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession.Connection.cs");
            Assert.Contains(connection.DescendantNodes().OfType<LockStatementSyntax>(),
                l => l.Expression.ToString() == "_subscriptionBudgetWarnedClientsLock");
            Assert.Contains(connection.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>(),
                c => c.Expression.ToString() == "Volatile.Read(ref _runtime)"
                    && c.WhenNotNull.ToString() == ".RequestReplaySubscriberBackfill()");

            var sessionPub = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession/FoxgloveSession.Broadcast.cs");
            Assert.True(HasCall(sessionPub, "_timeBroadcaster.TryReserveBroadcast", "DateTime.UtcNow.Ticks", "rateHz")
                || HasCall(session, "_timeBroadcaster.TryReserveBroadcast", "DateTime.UtcNow.Ticks", "rateHz"));

            var broadcaster = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/SessionTimeBroadcaster.cs");
            var reserve = FindMethod(broadcaster, "TryReserveBroadcast");
            Assert.True(HasCall(reserve, "Interlocked.Read", "ref _lastBroadcastTicks"));
            Assert.Contains(reserve.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Interlocked.CompareExchange"
                    && i.ArgumentList.Arguments.Count == 3
                    && i.ArgumentList.Arguments[0].ToString() == "ref _lastBroadcastTicks");

            var clientPublish = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/SessionClientPublishHandler.cs");
            var removeClient = FindMethod(clientPublish, "RemoveClient");
            Assert.Contains(removeClient.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "removedGraphTopics");
            var lockStmt = removeClient.DescendantNodes().OfType<LockStatementSyntax>()
                .First(l => l.Expression.ToString() == "_clientChannelsLock");
            var graphCall = removeClient.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "_graph.RemoveClientPublishedTopic");
            Assert.True(graphCall.SpanStart > lockStmt.Span.End);

            var graphReg = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Registries/ConnectionGraphRegistry.cs");
            var subAndSnap = FindMethod(graphReg, "SubscribeAndGetSnapshot");
            Assert.Contains(subAndSnap.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            Assert.Equal("ConnectionGraphUpdate", subAndSnap.ReturnType.ToString());
            Assert.Single(subAndSnap.ParameterList.Parameters);
            Assert.Equal("uint", subAndSnap.ParameterList.Parameters[0].Type?.ToString());
            Assert.Equal("clientId", subAndSnap.ParameterList.Parameters[0].Identifier.ValueText);
            Assert.Contains(subAndSnap.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression != null && r.Expression.ToString() == "BuildSnapshotLocked()");

            var graphHandler = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/SessionGraphHandler.cs");
            Assert.True(HasCall(graphHandler, "_graph.SubscribeAndGetSnapshot", "clientId"));
        }

        [Fact]
        public void SessionRegistryScratchContractsHold()
        {
            var subReg = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Registries/SubscriptionRegistry.cs");
            Assert.Contains(
                subReg.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryAddSubscriptionLocked");

            var clientPub = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/SessionClientPublishHandler.cs");
            var removeClient = clientPub.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "RemoveClient");
            Assert.Contains(
                removeClient.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "_clientChannelRemovalScratch");

            var graphHandler = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/SessionGraphHandler.cs");
            var broadcastUpdate = graphHandler.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "BroadcastUpdate");
            Assert.Contains(
                broadcastUpdate.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_graph.CopySubscribersTo"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "_subscriberScratch");

            var sessionTrees = ParseWithPartials("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession/FoxgloveSession.cs");
            var publishJson = sessionTrees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Single(m => m.Identifier.ValueText == "PublishJson" && m.ParameterList.Parameters.Count == 3);
            Assert.Contains(
                publishJson.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "JsonSerializerCache.Value.Serialize"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "jsonWriter"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "message");
        }

        private static List<CompilationUnitSyntax> ParseWithPartials(string relativePath)
        {
            var full = Path.Combine(TestRepoRootLocator.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            var list = new List<CompilationUnitSyntax>
            {
                CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetCompilationUnitRoot()
            };
            var dir = Path.GetDirectoryName(full);
            var stem = Path.GetFileNameWithoutExtension(full);
            if (dir != null)
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.Ordinal))
                    list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(sibling)).GetCompilationUnitRoot());
                var parentDir = string.Equals(Path.GetFileName(dir), stem, StringComparison.Ordinal)
                    ? Path.GetDirectoryName(dir)
                    : null;
                if (!string.IsNullOrEmpty(parentDir))
                {
                    foreach (var sibling in Directory.GetFiles(parentDir, stem + ".*.cs", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.Ordinal))
                        list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(sibling)).GetCompilationUnitRoot());
                }
            }
            var decomposed = dir == null ? null : Path.Combine(dir, "Decomposed", stem);
            if (decomposed != null && Directory.Exists(decomposed))
            {
                foreach (var part in Directory.GetFiles(decomposed, "*.cs", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
                    list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(part)).GetCompilationUnitRoot());
            }
            return list;
        }

        private static bool HasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
        {
            var actual = member.Modifiers.Select(m => m.Kind()).OrderBy(k => k).ToArray();
            return actual.SequenceEqual(expected.OrderBy(k => k));
        }

        private static MethodDeclarationSyntax SingleMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);

        private static VariableDeclaratorSyntax FindFieldDeclarator(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);

        private static bool HasCall(SyntaxNode root, string expressionText, params string[] expectedArgs)
            => root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText
                    && (expectedArgs.Length == 0
                        || (i.ArgumentList.Arguments.Count == expectedArgs.Length
                            && expectedArgs.Select((arg, idx) => i.ArgumentList.Arguments[idx].ToString() == arg).All(ok => ok))));

        private static CompilationUnitSyntax ParseCSharp(string relativePath, params string[] preprocessorSymbols)
        {
            var fullPath = Path.Combine(TestRepoRootLocator.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

    }
}
