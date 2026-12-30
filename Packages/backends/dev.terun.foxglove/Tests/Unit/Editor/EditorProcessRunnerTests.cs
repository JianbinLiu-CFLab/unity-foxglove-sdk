// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Editor
// Purpose: Runtime behavior tests for FoxgloveEditorProcessRunner timeout termination and output capture.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Unity.FoxgloveSDK.Editor;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Editor
{
    public sealed class EditorProcessRunnerTests
    {
        [Fact]
        public void ProcessRunnerTerminatesTimedOutProcessAndCapturesQuickOutput()
        {
            var python = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "python" : "python3";

            var quickInfo = new ProcessStartInfo(python);
            quickInfo.ArgumentList.Add("-c");
            quickInfo.ArgumentList.Add("print('runner-ok')");
            var quick = FoxgloveEditorProcessRunner.Run(quickInfo, timeoutMs: 5000);
            Assert.False(quick.TimedOut);
            Assert.Equal(0, quick.ExitCode);
            Assert.Equal("runner-ok", quick.Stdout.Trim());

            var slowInfo = new ProcessStartInfo(python);
            slowInfo.ArgumentList.Add("-c");
            slowInfo.ArgumentList.Add("import time; time.sleep(10)");
            var sw = Stopwatch.StartNew();
            var timedOut = FoxgloveEditorProcessRunner.Run(slowInfo, timeoutMs: 150);
            sw.Stop();

            Assert.True(timedOut.TimedOut);
            Assert.Equal(-1, timedOut.ExitCode);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"Expected prompt timeout kill; elapsed={sw.Elapsed}");
        }
    }
}
