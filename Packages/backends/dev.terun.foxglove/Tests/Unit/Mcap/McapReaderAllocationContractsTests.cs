// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: Roslyn AST contracts for McapDataLoader backfill bounds and McapReader schema/channel buffer reuse.

using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    [Trait("Domain", "Mcap")]
    public sealed class McapReaderAllocationContractsTests
    {
        [Fact]
        public void DataLoaderBackfillAndReaderZeroTempBufferContractsHold()
        {
            var dataLoaderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs");
            var getBackfillMethods = dataLoaderRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "GetBackfill"))
                .ToArray();
            Assert.NotEmpty(getBackfillMethods);
            foreach (var m in getBackfillMethods)
            {
                Assert.DoesNotContain(
                    m.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => string.Equals(a.Left.ToString(), "StartTimeNs", StringComparison.Ordinal)
                         && string.Equals(a.Right.ToString(), "0", StringComparison.Ordinal));
            }

            var readerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Reader/McapReader.cs");
            foreach (var root in readerRoots)
            {
                foreach (var forbiddenVar in new[] { "schemaContent", "channelContent" })
                {
                    Assert.DoesNotContain(
                        root.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                        v => string.Equals(v.Identifier.ValueText, forbiddenVar, StringComparison.Ordinal)
                             && v.Initializer?.Value is ArrayCreationExpressionSyntax arr
                             && arr.Type.ElementType is PredefinedTypeSyntax pt
                             && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)
                             && arr.Type.RankSpecifiers.Any(r => r.Sizes.Any(s =>
                                 string.Equals(s.ToString(), "recordLength", StringComparison.Ordinal))));
                    Assert.DoesNotContain(
                        root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                        a => string.Equals(a.Left.ToString(), forbiddenVar, StringComparison.Ordinal)
                             && a.Right is ArrayCreationExpressionSyntax arr
                             && arr.Type.ElementType is PredefinedTypeSyntax pt
                             && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)
                             && arr.Type.RankSpecifiers.Any(r => r.Sizes.Any(s =>
                                 string.Equals(s.ToString(), "recordLength", StringComparison.Ordinal))));
                }
            }
        }
    }
}
