// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "173-029")]
    [Trait("Domain", "MCAP")]
    public sealed class McapReplayEngineReviewTests
    {
        [Fact]
        public void ReplayEngineDocumentsOwnedTickBufferAndReaderOwnership()
        {
            var source = McapReplaySources();
            var root = CSharpSyntaxTree.ParseText(source).GetRoot();
            var reader = TestSources.Text("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Reader/McapReader.cs");

            var comments = root.DescendantTrivia()
                .Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                    || t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineCommentTrivia))
                .Select(t => t.ToFullString())
                .ToArray();
            Assert.True(comments.Any(c => HasOrdinalSubstring(c, "The returned list is owned and reused by this engine")));
            Assert.True(comments.Any(c => HasOrdinalSubstring(c, "Consume it")));
            Assert.True(comments.Any(c => HasOrdinalSubstring(c, "McapReader borrows the stream")));
            var readerRoot = CSharpSyntaxTree.ParseText(reader).GetRoot();
            var readerComments = readerRoot.DescendantTrivia()
                .Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                    || t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineCommentTrivia))
                .Select(t => t.ToFullString())
                .ToArray();
            Assert.True(readerComments.Any(c => HasOrdinalSubstring(c, "reader borrows the supplied stream")));
            var readerClass = readerRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "McapReader");
            Assert.True(readerClass.Modifiers.Any(SyntaxKind.PublicKeyword));
            Assert.NotNull(readerClass.BaseList);
            Assert.True(readerClass.BaseList.Types.Any(t => t.Type.ToString() == "IDisposable"));

            var conditionalCalls = root.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>().ToArray();
            var readerDispose = conditionalCalls.FirstOrDefault(c =>
                SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("_reader?.Dispose()")));
            var streamDispose = conditionalCalls.FirstOrDefault(c =>
                SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("_stream?.Dispose()")));
            Assert.NotNull(readerDispose);
            Assert.NotNull(streamDispose);
            Assert.True(
                readerDispose.SpanStart < streamDispose.SpanStart,
                "McapReplayEngine should release reader-owned buffers before closing the borrowed stream.");
        }

        [Fact]
        public void ReplayHistoryUsesSortThenTrimInsteadOfPerMessageInsert()
        {
            var root = CSharpSyntaxTree.ParseText(McapReplaySources()).GetRoot();
            var history = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "History" && m.ParameterList.Parameters.Count == 5);

            Assert.True(history.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(c => SyntaxFactory.AreEquivalent(c.Expression, SyntaxFactory.ParseExpression("result.Add"))
                    && c.ArgumentList.Arguments.Any(a => a.Expression is ObjectCreationExpressionSyntax creation
                        && creation.Type.ToString() == "McapMessage")));
            Assert.True(history.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("result.Sort(CompareMessages)"))));
            Assert.True(history.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("TrimHistoryToLatestMessages(result, maxMessages)"))));
            Assert.False(history.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(c => SyntaxFactory.AreEquivalent(c.Expression, SyntaxFactory.ParseExpression("result.Insert"))));
            Assert.False(root.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Any(id => id.Identifier.ValueText == "FindHistoryInsertIndex"));
            Assert.False(root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "FindHistoryInsertIndex"));
        }

        [Fact]
        public void ReplaySourceCompositionPreservesOriginalMemberOrder()
        {
            var root = CSharpSyntaxTree.ParseText(McapReplaySources()).GetRoot();
            var members = root.DescendantNodes().OfType<MemberDeclarationSyntax>().ToArray();
            var spans = new[]
            {
                members.OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == "Load" && m.ParameterList.Parameters.Count == 1).SpanStart,
                members.OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == "History" && m.ParameterList.Parameters.Count == 3).SpanStart,
                members.OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == "TryReadIndexedBoundedHistory").SpanStart,
                members.OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.ValueText == "HistoryCandidate").SpanStart,
                members.OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == "SortPending").SpanStart,
                members.OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == "FinishTickResult").SpanStart,
            };

            for (var i = 1; i < spans.Length; i++)
                Assert.True(spans[i] > spans[i - 1], $"Replay member order changed at index {i}.");
        }

        private static bool HasOrdinalSubstring(string haystack, string needle)
        {
            if (string.IsNullOrEmpty(needle) || haystack.Length < needle.Length)
                return false;
            for (var i = 0; i <= haystack.Length - needle.Length; i++)
            {
                if (string.Compare(haystack, i, needle, 0, needle.Length, StringComparison.Ordinal) == 0)
                    return true;
            }
            return false;
        }

        private static string McapReplaySources()
            => TestSources.Text("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/McapReplayEngine.cs");
    }
}
