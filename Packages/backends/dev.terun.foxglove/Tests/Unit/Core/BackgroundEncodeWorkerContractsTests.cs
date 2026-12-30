// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Core
// Purpose: Roslyn AST contract for warm-worker wait and stop guards in BackgroundEncodePipeline.RunWorker.

using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    [Trait("Domain", "Core")]
    public sealed class BackgroundEncodeWorkerContractsTests
    {
        [Fact]
        public void BackgroundEncodePipelineRunWorkerUsesWarmWaitAndGuardedStop()
        {
            var pipelineRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Utilities/BackgroundEncodePipeline.cs");
            var runWorkers = pipelineRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "RunWorker", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(runWorkers);
            foreach (var worker in runWorkers)
            {
                var whileLoop = worker.DescendantNodes().OfType<WhileStatementSyntax>().FirstOrDefault();
                Assert.NotNull(whileLoop);

                var waitBlock = whileLoop.DescendantNodes()
                    .OfType<IfStatementSyntax>()
                    .FirstOrDefault(i => i.Condition is BinaryExpressionSyntax bin
                                         && bin.IsKind(SyntaxKind.EqualsExpression)
                                         && bin.Left is IdentifierNameSyntax id
                                         && string.Equals(id.Identifier.ValueText, "request", StringComparison.Ordinal)
                                         && bin.Right.IsKind(SyntaxKind.NullLiteralExpression));
                Assert.NotNull(waitBlock);
                Assert.Contains(waitBlock.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    c => c.Expression is MemberAccessExpressionSyntax m
                         && string.Equals(m.Name.Identifier.ValueText, "WaitOne", StringComparison.Ordinal));
                Assert.Contains(waitBlock.Statement.DescendantNodes().OfType<ContinueStatementSyntax>(), _ => true);

                var markStoppedCalls = whileLoop.DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Where(c => c.Expression is MemberAccessExpressionSyntax m
                                && string.Equals(m.Name.Identifier.ValueText, "MarkStoppedIfCurrentLocked", StringComparison.Ordinal))
                    .ToArray();
                Assert.NotEmpty(markStoppedCalls);
                foreach (var call in markStoppedCalls)
                {
                    var enclosingIf = call.Ancestors().OfType<IfStatementSyntax>().FirstOrDefault();
                    Assert.NotNull(enclosingIf);
                    Assert.Contains(enclosingIf.Condition.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>(),
                        condCall => condCall.Expression is MemberAccessExpressionSyntax cm
                                    && string.Equals(cm.Name.Identifier.ValueText, "ShouldStopLocked", StringComparison.Ordinal));
                }
            }
        }
    }
}
