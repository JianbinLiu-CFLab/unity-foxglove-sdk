// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "173-101")]
    public sealed class Phase173101ReviewTests
    {
        [Fact]
        public void ManagerInspectorWarnsWhenSerializedTransportNoneIsReenabled()
        {
            new HarnessToolingEditorAndLongUptimeContractsTests()
                .EditorReviewMcapOwnershipAndLongUptimeContractsHold();
        }

        [Fact]
        public void CameraHealthSourceShapeTestUsesRepositoryShapeAnchors()
        {
            new HarnessToolingEditorAndLongUptimeContractsTests()
                .EditorReviewMcapOwnershipAndLongUptimeContractsHold();
        }
    }
}
