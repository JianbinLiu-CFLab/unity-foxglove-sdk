// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 140-68/69/70/71/72/73 generation and editor optimization checks.

using System;
using System.IO;
using System.Text.Json;
using Unity.FoxgloveSDK.Editor;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{

    [Trait("Phase", "140-73")]
    [Trait("Domain", "Harness")]
    public sealed class JazzyRuntimeWrapperOptimizationTests
    {
        [Fact]
        public void TransformCachesUseReusableMatrices()
        {
            var transformations = TestSources.Text("Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/Transformations.cs");
            var method = TestSources.Slice(transformations, "public static Matrix4x4 Unity2RosMatrix4x4()", "}");

            Assert.Contains("static readonly Matrix4x4 Unity2RosMatrix", transformations, StringComparison.Ordinal);
            Assert.Contains("static readonly Matrix4x4 Ros2UnityMatrix", transformations, StringComparison.Ordinal);
            Assert.Contains("Unity2RosMatrix.inverse", transformations, StringComparison.Ordinal);
            Assert.Contains("return Unity2RosMatrix;", method, StringComparison.Ordinal);
            Assert.DoesNotContain("new Matrix4x4", method, StringComparison.Ordinal);
            Assert.DoesNotContain(".transpose", method, StringComparison.Ordinal);
        }

        [Fact]
        public void RosSupportReusesTheDistroLookup()
        {
            var ros2 = TestSources.Text("Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
            var checkSupport = TestSources.Slice(ros2, "private void CheckROSSupport(string ros2Codename)", "    private void RegisterCtrlCHandler()");

            Assert.Contains("private static readonly string[] supportedVersionsOrdered", ros2, StringComparison.Ordinal);
            Assert.Contains("private static readonly HashSet<string> supportedVersions", ros2, StringComparison.Ordinal);
            Assert.Contains("private static readonly string supportedVersionsString", ros2, StringComparison.Ordinal);
            Assert.DoesNotContain("new List<string>()", checkSupport, StringComparison.Ordinal);
            Assert.Contains("supportedVersionsString", checkSupport, StringComparison.Ordinal);
            Assert.Contains("supportedVersions.Contains(ros2Codename)", checkSupport, StringComparison.Ordinal);
        }

        [Fact]
        public void Phase14073MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_73Validation.cs", "--phase140-73", "Phase140_73Validation.Validate");
    }
}
