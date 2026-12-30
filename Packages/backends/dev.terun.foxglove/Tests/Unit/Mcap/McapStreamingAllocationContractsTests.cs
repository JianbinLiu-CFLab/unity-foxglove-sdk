// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: Roslyn AST contracts for non-materializing MCAP DataLoader and remote HTTP pooled-buffer paths.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    [Trait("Domain", "Mcap")]
    public sealed class McapStreamingAllocationContractsTests
    {
        [Fact]
        public void McapDataLoaderAndRemoteHttpStreamingContractsHold()
        {
            var rangeWriterRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Remote/RemoteMcapRangeWriter.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(rangeWriterRoots, "ToList");

            var serverRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Remote/RemoteMcapHttpServer.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(serverRoots, "FromSeconds",
                call => call.Expression is MemberAccessExpressionSyntax m
                        && string.Equals(m.Expression.ToString(), "TimeSpan", StringComparison.Ordinal)
                        && call.ArgumentList.Arguments.Count == 1
                        && TryGetNumericLiteral(call.ArgumentList.Arguments[0].Expression, out var secs)
                        && Math.Abs(secs - 2.0) < 1e-9);

            var decodeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDecodeRegistry.cs");
            var decodeMethods = decodeRoots
                .SelectMany(r => r.DescendantNodes().OfType<ClassDeclarationSyntax>())
                .Where(c => string.Equals(c.Identifier.ValueText, "McapDecodeRegistry", StringComparison.Ordinal))
                .SelectMany(c => c.Members.OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "Decode", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(decodeMethods);
            AssertNoEagerRawPayloadInDecode(decodeMethods);

            var routerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Remote/RemoteMcapHttpRouter.cs");
            var copyMethods = routerRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "CopyAndCloseAsync", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(copyMethods);
            foreach (var method in copyMethods)
            {
                Assert.Empty(method.DescendantNodes()
                    .OfType<ArrayCreationExpressionSyntax>()
                    .Where(arr => arr.Type.ElementType is PredefinedTypeSyntax pt
                                  && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)));
            }

            RoslynNegativeContractAssert.AssertNoInvocation(routerRoots, "Serialize",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "RemoteMcapOfficialManifestSerializer", StringComparison.Ordinal));

            var loaderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs");
            foreach (var root in loaderRoots)
            {
                Assert.Empty(root.DescendantNodes()
                    .OfType<ReturnStatementSyntax>()
                    .Where(r => r.Expression is ObjectCreationExpressionSyntax obj
                                && (obj.ArgumentList == null || obj.ArgumentList.Arguments.Count == 0)
                                && obj.Type is GenericNameSyntax gn
                                && string.Equals(gn.Identifier.ValueText, "List", StringComparison.Ordinal)
                                && gn.TypeArgumentList.Arguments.Count == 1
                                && string.Equals(gn.TypeArgumentList.Arguments[0].ToString(), "McapDataLoaderMessage", StringComparison.Ordinal)));
            }
        }

        [Fact]
        public void DecodeRawPayloadGuardRejectsMemberAccessAndInitializerRegressions()
        {
            var validTree = CSharpSyntaxTree.ParseText(
                "class C { object Decode(object raw) { var d = new M { Raw = raw }; var dec = ResolveDecoder(raw); d.Payload = dec.Decode(raw) ?? McapDecodedPayload.Raw(raw.Data); return d; } }");
            AssertNoEagerRawPayloadInDecode(validTree.GetCompilationUnitRoot().DescendantNodes().OfType<MethodDeclarationSyntax>());

            var memberAccessRegression = CSharpSyntaxTree.ParseText(
                "class C { object Decode(object raw) { var d = new M { Raw = raw }; d.Payload = McapDecodedPayload.Raw(raw.Data); var dec = ResolveDecoder(raw); return d; } }");
            Assert.ThrowsAny<Exception>(() =>
                AssertNoEagerRawPayloadInDecode(memberAccessRegression.GetCompilationUnitRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()));

            var initializerRegression = CSharpSyntaxTree.ParseText(
                "class C { object Decode(object raw) { var d = new M { Raw = raw, Payload = McapDecodedPayload.Raw(raw.Data) }; var dec = ResolveDecoder(raw); return d; } }");
            Assert.ThrowsAny<Exception>(() =>
                AssertNoEagerRawPayloadInDecode(initializerRegression.GetCompilationUnitRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()));
        }

        private static void AssertNoEagerRawPayloadInDecode(IEnumerable<MethodDeclarationSyntax> decodeMethods)
        {
            foreach (var method in decodeMethods)
            {
                Assert.Empty(method.DescendantNodes()
                    .OfType<AssignmentExpressionSyntax>()
                    .Where(a => IsPayloadTarget(a.Left) && IsMcapRawInvocation(UnwrapParens(a.Right))));

                var resolveCalls = method.DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Where(IsResolveDecoderInvocation)
                    .OrderBy(inv => inv.SpanStart)
                    .ToArray();
                Assert.NotEmpty(resolveCalls);

                var firstResolveStart = resolveCalls[0].SpanStart;
                Assert.Empty(method.DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Where(inv => IsMcapRawInvocation(inv) && inv.SpanStart < firstResolveStart));
            }
        }

        private static bool IsPayloadTarget(ExpressionSyntax left)
        {
            var expr = UnwrapParens(left);
            if (expr is IdentifierNameSyntax id)
                return string.Equals(id.Identifier.ValueText, "Payload", StringComparison.Ordinal);
            if (expr is MemberAccessExpressionSyntax ma)
                return string.Equals(ma.Name.Identifier.ValueText, "Payload", StringComparison.Ordinal);
            return false;
        }

        private static bool IsMcapRawInvocation(ExpressionSyntax expr)
            => expr is InvocationExpressionSyntax inv
               && inv.Expression is MemberAccessExpressionSyntax ma
               && string.Equals(ma.Expression.ToString(), "McapDecodedPayload", StringComparison.Ordinal)
               && string.Equals(ma.Name.Identifier.ValueText, "Raw", StringComparison.Ordinal);

        private static bool IsResolveDecoderInvocation(InvocationExpressionSyntax inv)
            => (inv.Expression is IdentifierNameSyntax id && string.Equals(id.Identifier.ValueText, "ResolveDecoder", StringComparison.Ordinal))
               || (inv.Expression is MemberAccessExpressionSyntax ma && string.Equals(ma.Name.Identifier.ValueText, "ResolveDecoder", StringComparison.Ordinal));

        private static ExpressionSyntax UnwrapParens(ExpressionSyntax expr)
        {
            while (expr is ParenthesizedExpressionSyntax paren)
                expr = paren.Expression;
            return expr;
        }

        private static bool TryGetNumericLiteral(ExpressionSyntax expr, out double value)
        {
            value = 0;
            if (expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.NumericLiteralExpression))
            {
                if (lit.Token.Value is int i) { value = i; return true; }
                if (lit.Token.Value is long l) { value = l; return true; }
                if (lit.Token.Value is double d) { value = d; return true; }
                if (lit.Token.Value is float f) { value = f; return true; }
            }
            return false;
        }
    }
}
