// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "170B")]
    [Trait("Domain", "FoxRun")]
    public sealed class FoxRunCodegenDecompositionTests
    {
        [Fact]
        public void FoxrunCodeGeneratorDelegatesScannerValidatorAndMemberData()
            => new UnitSensorsAndFoxRunNegativeContractsTests()
                .FoxRunLegacyRemovalCompileSurfaceAndCodegenContractsHold();

        [Fact]
        public void AssemblyScannerSharesLoadedComponentTraversalAcrossScanVariants()
            => new UnitSensorsAndFoxRunNegativeContractsTests()
                .FoxRunLegacyRemovalCompileSurfaceAndCodegenContractsHold();
    }
}
