// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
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
    public sealed class SessionServicesContractsTests
    {
        [Fact]
        public void ServiceRegistrySessionAndTickContractsHold()
        {

            var svcRegistry = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Services/FoxgloveServiceRegistry.cs");
            Assert.Contains(
                svcRegistry.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_pendingCountByClient"));
            var drainMethods = svcRegistry.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Where(m => m.Identifier.ValueText == "DrainCompleted" || m.Identifier.ValueText == "DrainCompletedTo")
                .ToList();
            Assert.Contains(
                drainMethods.SelectMany(m => m.DescendantNodes().OfType<InvocationExpressionSyntax>()),
                i => i.Expression.ToString() == "RemovePendingCall");
            Assert.Contains(
                svcRegistry.DescendantNodes().OfType<ParameterSyntax>(),
                p => p.Type?.ToString() == "JToken" && p.Identifier.ValueText == "jsonPayload");
            Assert.Contains(
                svcRegistry.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "JsonPayload" && a.Right.ToString() == "jsonPayload?.DeepClone()");

            var svcCall = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Services/FoxgloveServiceCall.cs");
            Assert.Contains(
                svcCall.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "JsonPayload");

            var sessSvc = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession.Services.cs");
            var handleSvc = SingleMethod(sessSvc, "HandleServiceCallRequest");
            Assert.Contains(
                handleSvc.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "parsedPayload"
                    && a.Right is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "JToken.Parse");
            var drainSvc = SingleMethod(sessSvc, "DrainServiceCalls");
            Assert.Contains(
                drainSvc.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "call.JsonPayload");

            var scheduler = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Utilities/FixedRatePublishScheduler.cs");
            Assert.Contains(
                scheduler.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression) && b.ToString() == "state.LastRateHz != rateHz");

            var timeUtil = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/MessageDefinitions/FoxgloveTimeUtil.cs");
            Assert.Contains(
                timeUtil.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => HasExactMods(f, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword)
                    && f.Declaration.Type.ToString() == "long"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "LastUnixNs"));
            Assert.Contains(
                timeUtil.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Interlocked.CompareExchange"
                    && i.ArgumentList.Arguments.Count >= 1
                    && i.ArgumentList.Arguments[0].ToString() == "ref LastUnixNs");

            var tickCoord = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/TickCoordinator.cs");
            var consumeSnap = SingleMethod(tickCoord, "TryConsumeReplaySceneSnapshot");
            Assert.True(HasExactMods(consumeSnap, SyntaxKind.PrivateKeyword));
            Assert.Equal("bool", consumeSnap.ReturnType.ToString());
            Assert.Single(consumeSnap.ParameterList.Parameters);
            Assert.Equal("ulong", consumeSnap.ParameterList.Parameters[0].Type?.ToString());
            Assert.Contains(
                tickCoord.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TryConsumeReplaySceneSnapshot"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].ToString() == "out var sceneSnapshotTimeNs");

            var crc = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Utilities/Crc32Helper.cs");
            var streamCompute = crc.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Compute" && m.ParameterList.Parameters.Count == 2);
            Assert.Contains(
                streamCompute.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ArrayPool<byte>.Shared.Rent");
            Assert.Contains(
                streamCompute.DescendantNodes().OfType<FinallyClauseSyntax>(),
                fin => fin.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(i => i.Expression.ToString() == "ArrayPool<byte>.Shared.Return"));
            Assert.Contains(
                streamCompute.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Math.Min"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "StreamBufferSize"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "remaining");

            var pubBase = ParseCSharp(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            var onEnable = SingleMethod(pubBase, "OnEnable");
            Assert.Contains(
                onEnable.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_publishRateState" && a.Right.ToString() == "default");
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
