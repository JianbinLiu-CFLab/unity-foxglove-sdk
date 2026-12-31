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
    [Trait("Domain", "Harness")]
    public sealed class RepoLocatorTests
    {
        [Fact]
        public void InterfacePackageTestsLocateTheRepositoryWithoutLocalBootstrapFiles()
        {
            foreach (var path in new[]
            {
                "Packages/backends/dev.terun.foxglove/Tests/Unit/Ros2ForUnity/TerunRos2InterfacePackagePreflightTests.cs",
                "Packages/backends/dev.terun.foxglove/Tests/Unit/Ros2ForUnity/TerunRos2InterfacePackageWriterTests.cs",
            })
            {
                var syntax = CSharpSyntaxTree.ParseText(TestSources.Text(path)).GetRoot();
                Assert.True(syntax.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(c => SyntaxFactory.AreEquivalent(
                        c,
                        SyntaxFactory.ParseExpression("File.Exists(Path.Combine(directory.FullName, \".gitattributes\"))"))));
                Assert.False(syntax.DescendantNodes().OfType<LiteralExpressionSyntax>()
                    .Any(lit => lit.IsKind(SyntaxKind.StringLiteralExpression)
                        && HasPhraseOrdinal(lit.Token.ValueText, "AGENTS.md")));
            }
        }

        [Fact]
        public void McapDataLoaderPartitionKeepsFacadeAndMovedHelpersVisible()
        {
            var sourceHelpers = TestSources.TestHelper("SplitSourceReaders.cs");
            var helpersRoot = CSharpSyntaxTree.ParseText(sourceHelpers).GetRoot();
            var helperLiterals = helpersRoot.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(lit => lit.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(lit => lit.Token.ValueText)
                .ToArray();
            Assert.True(helpersRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "ReadMcapDataLoaderSources"));
            Assert.True(helperLiterals.Any(s => s == "McapDataLoader.cs"));
            Assert.True(helperLiterals.Any(s => s == "McapDataLoader.*.cs"));
            Assert.False(helperLiterals.Any(s => s == "McapDataLoader*.cs"));
        }

        private static bool HasPhraseOrdinal(string haystack, string needle)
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
    }
}
