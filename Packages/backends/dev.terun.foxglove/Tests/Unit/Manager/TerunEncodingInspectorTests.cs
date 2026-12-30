// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Regression guard for non-zero TerunEncoding values in Unity Inspector popups.

using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class TerunEncodingInspectorTests
    {
        [Fact]
        public void ManagerPopupMapsSerializedEnumValuesInsteadOfEnumNameIndices()
            => Unity.FoxgloveSDK.UnitTests.Editor.EditorInspectorContractTests
                .EnforceTerunEncodingEditorLabelsContract();
    }
}
