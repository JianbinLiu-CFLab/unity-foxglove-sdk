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
    public sealed class MessagePackWriterContractsTests
    {
        [Fact]
        public void MessagePackWriterPooledStringContractHolds()
        {
            var writerRoot = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(
                TestSources.RepoRoot,
                "Packages", "backends", "dev.terun.foxglove", "Runtime", "Schemas", "MsgPack", "FoxgloveMsgPackWriter.cs")))
                .GetRoot();
            var writeString = writerRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "WriteString");
            var getCount = writeString.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "StrictUtf8.GetByteCount"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "value");
            var rent = writeString.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "ArrayPool<byte>.Shared.Rent");
            var getBytes = writeString.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "StrictUtf8.GetBytes"
                    && inv.ArgumentList.Arguments.Count >= 1
                    && inv.ArgumentList.Arguments[0].ToString() == "value");
            Assert.True(getCount.SpanStart < rent.SpanStart);
            Assert.True(rent.SpanStart < getBytes.SpanStart);
        }
    }
}
