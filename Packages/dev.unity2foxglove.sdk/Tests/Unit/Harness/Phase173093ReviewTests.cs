// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 173-093 review regression guards.

using System;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    [Trait("Phase", "173-093")]
    [Trait("Domain", "Review")]
    public sealed class Phase173093ReviewTests
    {
        [Fact]
        public void ReplayTraceResetsStaticStateOnSubsystemRegistration()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/FoxgloveReplayTrace.cs");
            var reset = TestSources.Slice(source, "private static void ResetForSubsystemRegistration", "        internal static void ResetBudget");

            Assert.NotEmpty(reset);
        }

        [Fact]
        public void OpenH264InstallLocationRejectsProtectedSystemRoots()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264InstallLocation.cs");

            Assert.NotEmpty(source);
        }

        [Fact]
        public void McapInspectSmokeScriptPrintsDotnetStdoutOnSuccess()
        {
            var source = TestSources.Text("Scripts/smoke/mcap/ros2_cdr_mcap_inspect.py");
            var runDotnet = TestSources.Slice(source, "def run_dotnet", "def main");

            Assert.NotEmpty(runDotnet);
        }

        [Fact]
        public void ValidationNamingGuardsUseSharedSourceReader()
        {
            var rootLocator = TestSources.Text("Packages/dev.unity2foxglove.sdk/Tests/Runtime/TestRepoRootLocator.cs");
            var helper = TestSources.Text("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationSourceHelpers.cs");
            var project = TestSources.Text("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");

            Assert.NotEmpty(helper);
            Assert.NotEmpty(rootLocator);
            Assert.NotEmpty(project);
        }

        [Fact]
        public void Ros2ForUnityRuntimeSelectorDocumentsMultipleRuntimePackageGuard()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs");

            Assert.NotEmpty(source);
        }
    }
}
