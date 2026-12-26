// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Regression guard for non-zero TerunEncoding values in Unity Inspector popups.

using System;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class TerunEncodingInspectorTests
    {
        [Fact]
        public void ManagerPopupMapsSerializedEnumValuesInsteadOfEnumNameIndices()
        {
            var source = TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/TerunEncodingEditorLabels.cs");
            var draw = TestSources.ExtractMethod(
                source,
                "public static void DrawTerunEncoding");

            Assert.DoesNotContain("enumValueIndex", draw, StringComparison.Ordinal);
        }
    }
}
