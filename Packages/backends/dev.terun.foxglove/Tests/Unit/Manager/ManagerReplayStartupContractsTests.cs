// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Manager
// Purpose: Roslyn AST contracts for FoxgloveManager replay startup order, schema-mismatch abort, and fallback logging.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Manager
{
    [Trait("Domain", "Manager")]
    public sealed class ManagerReplayStartupContractsTests
    {
        [Fact]
        public void ManagerStartupOrdersValidationRuntimeAndAssetsBeforeReplay()
        {
            var managerServer = Parse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var startServer = SingleMethod(managerServer, "StartServer");
            var validateCfg = FirstCall(startServer, "ValidateTransportConfiguration");
            var ensureRt = FirstCall(startServer, "EnsureRuntimeCreated");
            var registerAssets = FirstCall(startServer, "RegisterAssetRoots");
            Assert.True(validateCfg.SpanStart < ensureRt.SpanStart);
            Assert.True(ensureRt.SpanStart < registerAssets.SpanStart);

            var setupReplayIf = startServer.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(ifStmt => ifStmt.Condition is PrefixUnaryExpressionSyntax prefix
                    && prefix.IsKind(SyntaxKind.LogicalNotExpression)
                    && prefix.Operand is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "SetupReplay");
            Assert.Contains(setupReplayIf.Statement.DescendantNodes().OfType<ReturnStatementSyntax>(), _ => true);

            var manager = Parse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.cs");
            var ensureRuntimeCreated = SingleMethod(manager, "EnsureRuntimeCreated");
            Assert.True(HasExactMods(ensureRuntimeCreated, SyntaxKind.PrivateKeyword));
            Assert.Equal("void", ensureRuntimeCreated.ReturnType.ToString());
            Assert.Contains(
                ensureRuntimeCreated.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "Core.FoxgloveRuntime"
                    && o.ArgumentList != null
                    && o.ArgumentList.Arguments.Count >= 1
                    && o.ArgumentList.Arguments[0].Expression.ToString() == "transport");

            var setup = Parse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Setup.cs");
            var setupReplay = SingleMethod(setup, "SetupReplay");
            Assert.True(HasExactMods(setupReplay, SyntaxKind.PrivateKeyword));
            Assert.Equal("bool", setupReplay.ReturnType.ToString());
            var mismatchIf = setupReplay.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(ifStmt => ifStmt.Condition.ToString() == "_runtime.ReplayStartBlockedBySchemaMismatch");
            Assert.DoesNotContain(
                mismatchIf.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "RestoreLivePublishers");
            Assert.Contains(
                mismatchIf.Statement.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression?.ToString() == "false");
            Assert.Contains(
                mismatchIf.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Debug.LogError"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                    && lit.Token.ValueText.StartsWith("[Foxglove] Replay startup aborted", StringComparison.Ordinal));
        }

        [Fact]
        public void ReplayFallbackWarningAndCursorUnavailableFlagResetContractsHold()
        {
            var setup = Parse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Setup.cs");
            var fallbackWarning = SingleMethod(setup, "CreateReplayFallbackWarning");
            Assert.Contains(
                fallbackWarning.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>(),
                c => c.Expression.ToString() == "_runtime"
                    && c.WhenNotNull is MemberBindingExpressionSyntax mb
                    && mb.Name.Identifier.ValueText == "ReplayStartFailureMessage");
            Assert.Contains(
                fallbackWarning.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "StatusTextBuilder.CreateReplayFallbackWarning");
            var setupReplay = SingleMethod(setup, "SetupReplay");
            var replayDisabledIf = setupReplay.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(ifStmt => ifStmt.Condition.ToString() == "!_runtime.ReplayEnabled");
            var schemaMismatchIf = replayDisabledIf.Statement.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(ifStmt => ifStmt.Condition.ToString() == "_runtime.ReplayStartBlockedBySchemaMismatch");
            Assert.Contains(
                schemaMismatchIf.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Debug.LogError"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                    && lit.Token.ValueText.StartsWith("[Foxglove] Replay startup aborted", StringComparison.Ordinal));
            Assert.Contains(
                schemaMismatchIf.Statement.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression?.ToString() == "false");
            var warnFallbackCall = replayDisabledIf.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(i => i.Expression.ToString() == "Debug.LogWarning"
                    && i.ArgumentList.Arguments.ToString().Contains("CreateReplayFallbackWarning", StringComparison.Ordinal));
            var restoreInFallback = Assert.Single(
                replayDisabledIf.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Where(i => i.Expression.ToString() == "RestoreLivePublishers"));
            Assert.True(warnFallbackCall.SpanStart < restoreInFallback.SpanStart);

            var manager = Parse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.cs");
            Assert.Contains(
                manager.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Type.ToString() == "bool"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_replayCursorEndpointLoggedUnavailable"));
            var cursorServer = Parse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.ReplayCursor.cs");
            foreach (var name in new[] { "StartReplayCursorEndpointIfNeeded", "StopReplayCursorEndpoint" })
            {
                var method = SingleMethod(cursorServer, name);
                Assert.Contains(
                    method.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                        && a.Left.ToString() == "_replayCursorEndpointLoggedUnavailable"
                        && a.Right.IsKind(SyntaxKind.FalseLiteralExpression));
            }
        }

        private static bool HasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
        {
            var actual = member.Modifiers.Select(m => m.Kind()).OrderBy(k => k).ToArray();
            return actual.SequenceEqual(expected.OrderBy(k => k));
        }

        private static MethodDeclarationSyntax SingleMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static InvocationExpressionSyntax FirstCall(SyntaxNode root, string target)
            => root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(i => i.Expression.ToString() == target)
                .OrderBy(i => i.SpanStart)
                .First();

        private static SyntaxNode Parse(string relativePath)
        {
            var full = Path.Combine(TestRepoRootLocator.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            return CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetRoot();
        }
    }
}
