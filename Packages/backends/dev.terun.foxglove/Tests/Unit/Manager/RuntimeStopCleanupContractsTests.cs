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
    public sealed class RuntimeStopCleanupContractsTests
    {
        [Fact]
        public void RuntimeStopCleanupContractHolds()
        {
            var runtimeLifecycle = Parse("Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/FoxgloveRuntime.Lifecycle.cs");
            var runStop = SingleMethod(runtimeLifecycle, "RunStopCleanup");
            var detachAccess = Assert.Single(runStop.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Where(ma => ma.ToString() == "_recording.DetachFromSession"));
            var detachCall = runStop.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "_stopCleanup.TryCleanup"
                    && inv.ArgumentList.Arguments.Count == 3
                    && inv.ArgumentList.Arguments[1].ToString() == "_recording.DetachFromSession");
            var disposeCall = runStop.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "_stopCleanup.TryCleanup"
                    && inv.ArgumentList.Arguments.Count == 3
                    && inv.ArgumentList.Arguments[1].ToString() == "() => session?.Dispose()");
            var sessionDisposes = runStop.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>()
                .Where(ca => ca.Expression.ToString() == "session"
                    && ca.WhenNotNull is InvocationExpressionSyntax inv
                    && inv.Expression is MemberBindingExpressionSyntax mb
                    && mb.Name.Identifier.ValueText == "Dispose")
                .ToArray();
            Assert.NotEmpty(sessionDisposes);
            Assert.True(detachAccess.SpanStart < sessionDisposes.Min(ca => ca.SpanStart));
            Assert.True(detachCall.SpanStart < disposeCall.SpanStart);
        }

        [Fact]
        public void ClientEventsTeardownAndServerEncodingContractsHold()
        {
            var ceRoot = Parse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.ClientEvents.cs");
            var evtStruct = ceRoot.DescendantNodes().OfType<StructDeclarationSyntax>()
                .Single(s => s.Identifier.ValueText == "ClientEvent");
            Assert.True(evtStruct.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f =>
                HasExactMods(f, SyntaxKind.PublicKeyword, SyntaxKind.ReadOnlyKeyword)
                && f.Declaration.Type.ToString() == "ulong"
                && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "Generation")));
            Assert.True(evtStruct.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m =>
                HasExactMods(m, SyntaxKind.PublicKeyword, SyntaxKind.StaticKeyword)
                && m.ReturnType.ToString() == "ClientEvent"
                && m.Identifier.ValueText == "Connect"
                && m.ParameterList.Parameters.Count == 2
                && m.ParameterList.Parameters[0].Type.ToString() == "ulong"
                && m.ParameterList.Parameters[0].Identifier.ValueText == "generation"));
            var drain = SingleMethod(ceRoot, "DrainClientEventQueue");
            Assert.True(drain.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "ClientEventGenerationGate.IsCurrent"
                && inv.ArgumentList.Arguments.Count == 2
                && inv.ArgumentList.Arguments[0].ToString() == "evt.Generation"
                && inv.ArgumentList.Arguments[1].ToString() == "generation"));

            var mgrRoot = Parse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.cs");
            var onDestroy = SingleMethod(mgrRoot, "OnDestroy");
            var retryCall = onDestroy.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "FoxgloveManagerTeardownState.RunRuntimeDisposeWithRetry");
            Assert.True(retryCall.ArgumentList.Arguments.Count >= 2);
            Assert.True(retryCall.ArgumentList.Arguments[0].Expression is ParenthesizedLambdaExpressionSyntax l0
                && l0.ParameterList.Parameters.Count == 0
                && l0.Body.ToString() == "_runtime?.Dispose()");
            Assert.True(retryCall.ArgumentList.Arguments[1].Expression is ParenthesizedLambdaExpressionSyntax l1
                && l1.ParameterList.Parameters.Count == 0
                && l1.Body.ToString() == "_runtime = null");

            var pubBaseRoot = Parse("Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            var validateTopic = SingleMethod(pubBaseRoot, "ValidateConfiguredTopic");
            Assert.True(validateTopic.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v =>
                v.Identifier.ValueText == "key" && v.Initializer?.Value.ToString() == "\"invalid-topic\""));

            var serverRoot = Parse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var enableEnc = serverRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "_runtime.EnableMessageEncoding"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "MsgPackEncoding");
            var startSession = serverRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "_runtime.StartWithSessionSetup");
            Assert.Equal(enableEnc.Ancestors().OfType<MethodDeclarationSyntax>().First(),
                startSession.Ancestors().OfType<MethodDeclarationSyntax>().First());
            Assert.True(enableEnc.SpanStart < startSession.SpanStart);
        }

        private static MethodDeclarationSyntax SingleMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static bool HasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
            => member.Modifiers.Select(m => m.Kind()).OrderBy(k => k)
                .SequenceEqual(expected.OrderBy(k => k));

        private static SyntaxNode Parse(string relativePath)
            => CSharpSyntaxTree.ParseText(
                File.ReadAllText(Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)))).GetRoot();
    }
}
