// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Regression guard for non-zero FoxRunEncoding values in Unity Inspector popups.

using System;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class FoxRunEncodingInspectorTests
    {
        [Fact]
        public void ManagerPopupMapsSerializedEnumValuesInsteadOfEnumNameIndices()
            => new UnitSensorsAndFoxRunNegativeContractsTests()
                .FoxRunLegacyRemovalCompileSurfaceAndCodegenContractsHold();
    }
}
