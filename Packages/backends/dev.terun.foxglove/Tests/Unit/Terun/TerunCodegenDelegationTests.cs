// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "170B")]
    [Trait("Domain", "Terun")]
    public sealed class TerunCodegenDecompositionTests
    {
        [Fact]
        public void TerunCodeGeneratorDelegatesScannerValidatorAndMemberData()
            => Unity.FoxgloveSDK.UnitTests.Terun.TerunValidatorContractTests
                .EnforceTerunCodeGeneratorDecompositionContract();

        [Fact]
        public void AssemblyScannerSharesLoadedComponentTraversalAcrossScanVariants()
            => Unity.FoxgloveSDK.UnitTests.Terun.TerunValidatorContractTests
                .EnforceTerunAssemblyScannerTraversalContract();
    }
}
