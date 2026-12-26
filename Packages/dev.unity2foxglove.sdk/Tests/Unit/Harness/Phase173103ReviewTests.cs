// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "173-103")]
    public sealed class Phase173103ReviewTests
    {
        [Fact]
        public void RemoteGatewayMirrorSinkUsesAtomicDisposeGuard()
            => new UnitPhase173102To109AndWorkflowContractsTests().Phase173103To107ReviewContractsHold();

        [Fact]
        public void FoxRunSchemaContractInfoNormalizesInvalidRates()
        {
            var contract = new FoxRunSchemaContractInfo(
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
                Array.Empty<FoxRunSchemaFieldInfo>());

            Assert.Equal(0f, contract.Hz);
        }
    }
}
