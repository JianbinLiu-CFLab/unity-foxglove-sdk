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
    public sealed class TerunInputHubContractsTests
    {
        [Fact]
        public void InputHubSessionRebindContractHolds()
        {
            var hubRoot = Parse("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveInputHub.cs");
            var setManager = SingleMethod(hubRoot, "SetManager");
            var unsub = setManager.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Single(a => a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                    && a.Left.ToString() == "_manager.TerunSubscriptionSessionChanged"
                    && a.Right.ToString() == "OnTerunSubscriptionSessionChanged");
            var assign = setManager.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Single(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_manager"
                    && a.Right.ToString() == "manager");
            var sub = setManager.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Single(a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                    && a.Left.ToString() == "_manager.TerunSubscriptionSessionChanged"
                    && a.Right.ToString() == "OnTerunSubscriptionSessionChanged");
            var apply = setManager.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "ApplyManagerPolicy"
                    && inv.ArgumentList.Arguments.Count == 0);
            Assert.True(unsub.SpanStart < assign.SpanStart);
            Assert.True(assign.SpanStart < sub.SpanStart);
            Assert.True(sub.SpanStart < apply.SpanStart);

            foreach (var lifecycleName in new[] { "OnDisable", "OnDestroy" })
            {
                var method = SingleMethod(hubRoot, lifecycleName);
                Assert.True(method.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                    inv.Expression.ToString() == "SetManager"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "null"), lifecycleName);
            }
        }

        [Fact]
        public void InputHubDispatchAuthorizationContractHolds()
        {
            var hubRoot = Parse("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveInputHub.cs");
            var dispatch = SingleMethod(hubRoot, "OnClientMessage");
            var refreshCall = dispatch.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "ApplyManagerPolicy"
                    && inv.ArgumentList.Arguments.Count == 0);
            var enabledGate = dispatch.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(ifs => ifs.Condition.ToString() == "!_subscriptionsEnabled");
            Assert.True(refreshCall.SpanStart < enabledGate.SpanStart);
            Assert.True(dispatch.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(ma => ma.ToString() == "_manager.IsTerunInboundAuthorized"));
        }

        [Fact]
        public void InputHubRouterAndTransportContractsHold()
        {
            var hubRoot = Parse("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveInputHub.cs");
            var dispatch = SingleMethod(hubRoot, "OnClientMessage");
            var diagIf = dispatch.DescendantNodes().OfType<IfStatementSyntax>().Single(ifs =>
                ifs.Condition.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(b =>
                    b.IsKind(SyntaxKind.NotEqualsExpression)
                    && b.Left.ToString() == "result.Status"
                    && b.Right.ToString() == "TerunInputDispatchStatus.UnknownTopic"));
            var stagedExpr = diagIf.Condition.DescendantNodes().OfType<BinaryExpressionSyntax>().Single(b =>
                b.IsKind(SyntaxKind.NotEqualsExpression)
                && b.Left.ToString() == "result.Status"
                && b.Right.ToString() == "TerunInputDispatchStatus.Staged");
            var diagCheck = diagIf.Condition.DescendantNodes().OfType<PrefixUnaryExpressionSyntax>().Single(u =>
                u.IsKind(SyntaxKind.LogicalNotExpression)
                && u.Operand is InvocationExpressionSyntax inv
                && inv.Expression.ToString() == "string.IsNullOrEmpty"
                && inv.ArgumentList.Arguments.Count == 1
                && inv.ArgumentList.Arguments[0].ToString() == "result.Diagnostic");
            Assert.True(stagedExpr.SpanStart < diagCheck.SpanStart);

            var routerRoot = Parse("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/TerunInputRouter.cs");
            var snapField = routerRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_registrationSnapshots"));
            Assert.Equal("Dictionary<string, Registration[]>", snapField.Declaration.Type.ToString());

            var providerRoot = Parse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunTransportProviders.cs");
            var resolveSchema = SingleMethod(providerRoot, "TryResolveTransportSchema");
            Assert.True(resolveSchema.DescendantNodes().OfType<TryStatementSyntax>().Any(ts =>
                ts.Block.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                    inv.Expression.ToString() == "string.IsNullOrWhiteSpace"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "contribution.StableSchemaId")
                && ts.Catches.Any(cc => cc.Declaration?.Type.ToString() == "Exception")));
        }

        private static MethodDeclarationSyntax SingleMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static SyntaxNode Parse(string relativePath)
            => CSharpSyntaxTree.ParseText(
                File.ReadAllText(Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)))).GetRoot();
    }
}
