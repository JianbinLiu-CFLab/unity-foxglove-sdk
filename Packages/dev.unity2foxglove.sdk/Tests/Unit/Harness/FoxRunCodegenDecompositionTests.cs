// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "170B")]
    [Trait("Domain", "FoxRun")]
    public sealed class FoxRunCodegenDecompositionTests
    {
        [Fact]
        public void FoxrunCodeGeneratorDelegatesScannerValidatorAndMemberData()
            => UnitSensorsAndFoxRunNegativeContractsTests
                .EnforceFoxrunCodeGeneratorDecompositionContract();

        [Fact]
        public void AssemblyScannerSharesLoadedComponentTraversalAcrossScanVariants()
            => UnitSensorsAndFoxRunNegativeContractsTests
                .EnforceFoxrunAssemblyScannerTraversalContract();
    }
}
