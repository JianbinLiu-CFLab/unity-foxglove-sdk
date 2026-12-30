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
            var reader = TestSources.Text("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Reader/McapReader.cs");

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
            => TestSources.Text("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Replay/McapReplayEngine.cs");
    }
}
