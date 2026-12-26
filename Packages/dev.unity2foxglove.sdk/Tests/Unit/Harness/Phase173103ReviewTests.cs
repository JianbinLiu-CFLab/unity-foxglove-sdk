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
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.remotegateway.win64/Runtime/RemoteGatewayMirrorSink.cs");

            Assert.DoesNotContain("private bool _disposed", source, StringComparison.Ordinal);
        }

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
