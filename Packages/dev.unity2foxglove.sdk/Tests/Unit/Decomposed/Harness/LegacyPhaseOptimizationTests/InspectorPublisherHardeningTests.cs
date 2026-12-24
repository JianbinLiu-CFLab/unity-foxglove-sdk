// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 140-21/22/23/24/27 legacy phase optimization checks.

using System;
using System.Linq;
using System.Text.RegularExpressions;
using Unity.FoxgloveSDK.Editor;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{

    [Trait("Phase", "140-22")]
    [Trait("Domain", "Harness")]
    public sealed class InspectorPublisherHardeningTests
    {
        [Fact]
        public void InspectorAsyncChecksAndSmallFixesRemainPresent()
        {
            var check = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264ExecutableCheck.cs");
            var cameraEditor = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            var preflight = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/Manager/McapReplayPreflightDrawer.cs");
            var mcap = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Mcap.cs");
            var manager = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");
            var cameraInfo = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraInfoPublisherEditor.cs");

            Assert.DoesNotContain("process.WaitForExit();", check, StringComparison.Ordinal);
            Assert.DoesNotContain("WaitForStreamDrain(stdoutTask, stderrTask, -1)", check, StringComparison.Ordinal);
            Assert.DoesNotContain("BrowseOpenH264Path(property, dialogTitle, extension);", cameraEditor, StringComparison.Ordinal);
            Assert.DoesNotContain("BrowseFfmpeg(ffmpegPath);", cameraEditor, StringComparison.Ordinal);
            Assert.NotEmpty(preflight);
            Assert.DoesNotContain("Undo.RecordObject(target, \"Disable Replay Auto Play\")", mcap, StringComparison.Ordinal);
            Assert.DoesNotContain("EditorUtility.SetDirty(target);", mcap, StringComparison.Ordinal);
            Assert.DoesNotContain("currentIndex = 0;", cameraEditor, StringComparison.Ordinal);
            Assert.NotEmpty(cameraInfo);
            Assert.DoesNotContain("private static bool _connectionSecurityExpanded", manager, StringComparison.Ordinal);
        }

        [Fact]
        public void Phase14022MigratedConsolePhaseIsRemoved()
            => TestSources.AssertConsolePhaseRemoved("Phase140_22Validation.cs", "--phase140-22", "Phase140_22Validation.Validate");
    }
}
