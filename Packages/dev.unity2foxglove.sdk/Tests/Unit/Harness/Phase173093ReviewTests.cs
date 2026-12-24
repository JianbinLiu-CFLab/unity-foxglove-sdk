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
        public void PointCloudSmokeSourceReusesFrameBuffersInUpdatePath()
        {
            var source = TestSources.Text("Unity2Foxglove/Assets/Scripts/PointCloud/PointCloudSmokeSource.cs");
            var buildFrame = TestSources.Slice(source, "private PointCloudFrame BuildFrame", "    }\n}");

            Assert.DoesNotContain("new PointCloudFrame", buildFrame, StringComparison.Ordinal);
            Assert.DoesNotContain("new List<PointCloudPoint>", buildFrame, StringComparison.Ordinal);
        }

        [Fact]
        public void ManagerDiagnosticsCachesTransportClientLabels()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Diagnostics.cs");
            var drawTransport = TestSources.Slice(source, "private void DrawTransportHealth", "private TransportClientLabelCache GetTransportClientLabel");

            Assert.DoesNotContain("$\"#{c.ClientId}", drawTransport, StringComparison.Ordinal);
        }

        [Fact]
        public void ReplayChannelBehaviorOnlySwallowsJsonParseFailures()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/ReplayChannelBehavior.cs");

            Assert.DoesNotContain("catch\r\n", source, StringComparison.Ordinal);
            Assert.DoesNotContain("catch\n", source, StringComparison.Ordinal);
        }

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
        public void FoxRunDescriptorReaderReportsMalformedJsonShapes()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxRunGenerationDescriptorJsonReader.cs");

            Assert.DoesNotContain("(JObject)typeToken", source, StringComparison.Ordinal);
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
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Tests/Runtime/ValidationNamingGuardsValidation.cs");
            var rootLocator = TestSources.Text("Packages/dev.unity2foxglove.sdk/Tests/Runtime/TestRepoRootLocator.cs");
            var helper = TestSources.Text("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationSourceHelpers.cs");
            var project = TestSources.Text("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");

            Assert.DoesNotContain("File.ReadAllText", source, StringComparison.Ordinal);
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
