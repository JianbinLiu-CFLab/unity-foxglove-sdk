// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    public sealed class CameraReadbackRetirementTests
    {
        [Theory]
        [InlineData("FoxgloveCameraPublisher", false)]
        [InlineData("FoxgloveCompressedVideoCameraPublisher", true)]
        public void CameraTeardownDefersOnlyItsOwnPendingReadbacks(string name, bool legacy)
        {
            var root = SyntaxFactory.ParseCompilationUnit(File.ReadAllText(Path.Combine(TestSources.RepoRoot,
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers", name + ".cs")));
            Assert.DoesNotContain(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                access => access.Name.Identifier.ValueText == "WaitAllRequests");
            var methods = root.DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
            var destroy = methods.Single(m => m.Identifier.ValueText == "OnDestroy");
            var complete = methods.Single(m => m.Identifier.ValueText == "CompletePendingReadback");
            var callback = methods.Single(m => m.Identifier.ValueText == "OnReadbackComplete");
            var pending = destroy.DescendantNodes().OfType<AssignmentExpressionSyntax>().Single(a =>
                SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("_cleanupWhenReadbacksDrain = _pendingRequests > 0")));
            var immediate = AssertReadbackCleanupBranch(destroy, "_pendingRequests == 0");
            Assert.True(pending.Span.End < immediate.SpanStart);
            var drain = AssertReadbackCleanupBranch(complete, "_pendingRequests == 0 && _cleanupWhenReadbacksDrain");
            Assert.Contains(complete.DescendantNodes().OfType<AssignmentExpressionSyntax>(), a =>
                a.Span.End < drain.SpanStart && SyntaxFactory.AreEquivalent(a,
                    SyntaxFactory.ParseExpression("_pendingRequests = Mathf.Max(0, _pendingRequests - 1)")));
            var expected = legacy
                ? "_destroyed || !isActiveAndEnabled || generation != Volatile.Read(ref _captureGeneration)"
                : "_destroyed || !CameraCaptureGenerationPolicy.Accepts(_destroyed, isActiveAndEnabled, identity.Generation, Volatile.Read(ref _captureGeneration))";
            var reject = callback.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(statement => SyntaxFactory.AreEquivalent(statement.Condition, SyntaxFactory.ParseExpression(expected)));
            Assert.IsType<ReturnStatementSyntax>(reject.Statement);
            var guarded = reject.Ancestors().OfType<TryStatementSyntax>().First();
            Assert.Contains(guarded.Finally.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression(
                    legacy ? "CompletePendingReadback()" : "CompletePendingReadback(identity.Generation)")));
        }

        private static IfStatementSyntax AssertReadbackCleanupBranch(MethodDeclarationSyntax method, string condition)
        {
            var cleanup = method.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("CleanupResources()")));
            var branch = cleanup.Ancestors().OfType<IfStatementSyntax>().First();
            Assert.True(branch.Statement.Span.Contains(cleanup.Span));
            Assert.True(SyntaxFactory.AreEquivalent(branch.Condition, SyntaxFactory.ParseExpression(condition)));
            return branch;
        }
    }
}
