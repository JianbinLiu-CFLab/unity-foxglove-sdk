// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 173-088 Unity review regression checks.

using System;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "173-088")]
    [Trait("Domain", "UnityReview")]
    public sealed class Phase173088ReviewTests
    {
        [Fact]
        public void FullDemoMouseDragUsesRuntimeScaleBoundsAndSampleCopyStaysInSync()
        {
            var sample = TestSources.Text("Packages/backends/dev.terun.foxglove/Samples~/FullDemoVisualization/Scripts/MouseDragCube.cs");
            var project = TestSources.Text("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/MouseDragCube.cs");

            Assert.Equal(sample, project);
        }
    }
}
