// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "170C")]
    [Trait("Domain", "MCAP")]
    public sealed class McapReaderDecompositionTests
    {
        [Fact]
        public void McapReaderDelegatesSummaryAndChunkHelpers()
            => new UnitManagerDecompositionAndEmitterNegativeContractsTests()
                .SharedEmitterLegacyParityAndMcapReaderNegativeContractsHold();
    }
}
