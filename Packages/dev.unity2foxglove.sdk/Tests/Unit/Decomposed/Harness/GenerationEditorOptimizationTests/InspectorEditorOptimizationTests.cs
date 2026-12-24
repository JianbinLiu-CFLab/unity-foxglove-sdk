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

    [Trait("Phase", "140-70")]
    [Trait("Domain", "Harness")]
    public sealed class InspectorEditorOptimizationTests
    {
        [Fact]
        public void CameraAndBasePublisherEditorsCacheRepaintState()
        {
            var camera = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            var cameraInspector = TestSources.Slice(camera, "public override void OnInspectorGUI()", "        private static string[] BuildCameraOutputModeLabels");
            var publisherBase = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxglovePublisherBaseEditor.cs");
            var baseInspector = TestSources.Slice(publisherBase, "public override void OnInspectorGUI()", "        private void CacheDefaultProperties()");

            Assert.DoesNotContain("serializedObject.FindProperty(\"_manager\")", cameraInspector, StringComparison.Ordinal);
            Assert.DoesNotContain("serializedObject.FindProperty(\"_publishRateSource\")", cameraInspector, StringComparison.Ordinal);
            Assert.DoesNotContain("serializedObject.FindProperty(\"_ros2BridgeOutput\")", cameraInspector, StringComparison.Ordinal);
            Assert.DoesNotContain("new GUIContent(\"", cameraInspector, StringComparison.Ordinal);
            Assert.DoesNotContain("serializedObject.GetIterator()", baseInspector, StringComparison.Ordinal);
            Assert.DoesNotContain("NextVisible", baseInspector, StringComparison.Ordinal);
            Assert.DoesNotContain("new GUIContent(\"", baseInspector, StringComparison.Ordinal);
        }

        [Fact]
        public void ManagerEditorAndCameraInfoCachesStayHoisted()
        {
            var manager = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");
            var transport = TestSources.ExtractMethod(manager, "private void DrawTransportModeProperty");

            Assert.DoesNotContain("new[]", transport, StringComparison.Ordinal);
        }

        [Fact]
        public void Phase14070MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_70Validation.cs", "--phase140-70", "Phase140_70Validation.Validate");
    }
}
