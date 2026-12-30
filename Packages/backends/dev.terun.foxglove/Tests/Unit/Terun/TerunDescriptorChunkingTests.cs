// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;
using static Unity.FoxgloveSDK.UnitTests.TestHelpers.TerunGeneratorTestHarness;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunDescriptorChunkingTests
    {
        [Fact]
        public void DescriptorCarrierChunksLargeJsonBelowLimitAndPreservesSmallReadonlyShape()
        {
            const int chunkSwitchThreshold = 60000;
            const int maxChunkEscapedLength = 16000;

            const string smallJson = "{\"descriptorVersion\":5,\"topics\":[\"/plan228/small\"]}";
            var smallSource = TerunDescriptorCarrierEmitter.DescriptorCarrierSource(smallJson);
            Assert.Empty(ExtractDescriptorChunkLiteralTokens(smallSource));
            Assert.Equal(smallJson, CompileAndReadDescriptorCarrierJson(smallSource, "SmallDescriptorCarrierProbe"));

            var exactThresholdJson = new string('a', chunkSwitchThreshold);
            Assert.Equal(chunkSwitchThreshold, TerunDescriptorCarrierEmitter.EscapeStringLiteral(exactThresholdJson).Length);
            var exactThresholdSource = TerunDescriptorCarrierEmitter.DescriptorCarrierSource(exactThresholdJson);
            Assert.Empty(ExtractDescriptorChunkLiteralTokens(exactThresholdSource));
            Assert.Equal(exactThresholdJson, CompileAndReadDescriptorCarrierJson(exactThresholdSource, "ExactThresholdDescriptorCarrierProbe"));

            var overThresholdJson = new string('a', chunkSwitchThreshold + 1);
            var overThresholdSource = TerunDescriptorCarrierEmitter.DescriptorCarrierSource(overThresholdJson);
            var overThresholdChunks = ExtractDescriptorChunkLiteralTokens(overThresholdSource);
            Assert.Equal(4, overThresholdChunks.Count);
            Assert.All(overThresholdChunks, literal =>
            {
                var escapedLength = literal.Token.Text.Length - 2;
                Assert.InRange(escapedLength, 1, maxChunkEscapedLength);
                Assert.InRange(literal.Token.ValueText.Length, 1, maxChunkEscapedLength);
            });
            Assert.Equal(overThresholdJson, CompileAndReadDescriptorCarrierJson(overThresholdSource, "OverThresholdDescriptorCarrierProbe"));

            // Place escapes, CJK characters, and UTF-16 surrogate-pair emoji right across 16,000-char chunk boundaries.
            var escapedBoundaryJson =
                "{\"note\":\""
                + new string('b', 15986) + "\\\"line1\nline2\\path"
                + new string('c', 15975) + "\u65e5\u672c\u8a9e\U0001F680\u0001"
                + new string('d', 30000)
                + "\"}";
            Assert.True(TerunDescriptorCarrierEmitter.EscapeStringLiteral(escapedBoundaryJson).Length > chunkSwitchThreshold);
            var complexSource = TerunDescriptorCarrierEmitter.DescriptorCarrierSource(escapedBoundaryJson);
            var complexChunks = ExtractDescriptorChunkLiteralTokens(complexSource);
            Assert.True(complexChunks.Count >= 4);
            Assert.All(complexChunks, literal =>
            {
                var escapedLength = literal.Token.Text.Length - 2;
                Assert.InRange(escapedLength, 1, maxChunkEscapedLength);
                Assert.InRange(literal.Token.ValueText.Length, 1, maxChunkEscapedLength);
            });
            Assert.Equal(escapedBoundaryJson, CompileAndReadDescriptorCarrierJson(complexSource, "ComplexUnicodeDescriptorCarrierProbe"));
        }
    }
}
