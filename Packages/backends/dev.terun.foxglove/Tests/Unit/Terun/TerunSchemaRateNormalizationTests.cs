// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunSchemaRateNormalizationTests
    {
        [Fact]
        public void TerunSchemaContractInfoNormalizesInvalidRates()
        {
            var contract = new TerunSchemaContractInfo(
                "Type",
                "/topic",
                "schema",
                "json",
                "contract",
                "binding",
                "policy",
                "FixedRate",
                float.NaN,
                0f,
                Array.Empty<TerunSchemaFieldInfo>());

            Assert.Equal(0f, contract.Hz);
        }
    }
}
