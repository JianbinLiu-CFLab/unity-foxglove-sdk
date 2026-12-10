// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Threading;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.Tests
{
    public sealed class Ros2BridgeCommandOutputTests
    {
        [Fact]
        public void SuccessfulCommandIncludesBothLateOutputLines()
        {
            var result = RunDelayedOutput(10000, CancellationToken.None);
            Assert.True(result.Succeeded, result.FailureMessage);
            Assert.Contains("HEAD", result.Stdout);
            Assert.Contains("TAIL", result.Stdout);
            Assert.Contains("FINAL", result.Stderr);
        }

        [Fact]
        public void MissingEndOfOutputAtDeadlineIsReported()
        {
            var result = RunDelayedOutput(3000, CancellationToken.None, delayedMs: 6000);
            Assert.True(result.TimedOut);
            Assert.False(result.Succeeded);
            Assert.Contains("complete output", result.FailureMessage);
        }

        [Fact]
        public void CancellationDuringCommandDoesNotReportSuccess()
        {
            using var cancel = new CancellationTokenSource(200);
            var result = RunDelayedOutput(10000, cancel.Token);
            Assert.False(result.TimedOut);
            Assert.False(result.Succeeded);
            Assert.Contains("cancel", result.FailureMessage, StringComparison.OrdinalIgnoreCase);
        }

        private static Ros2BridgeCommandResult RunDelayedOutput(int timeoutMs, CancellationToken token, int delayedMs = 800)
        {
            var windows = Environment.OSVersion.Platform == PlatformID.Win32NT;
            return new ProcessRos2BridgeCommandRunner().Run(
                windows ? "cmd.exe" : "/bin/sh",
                windows
                    ? $"/d /c start \"\" /b powershell -NoProfile -Command \"Start-Sleep -Milliseconds {delayedMs}; Write-Output TAIL; [Console]::Error.WriteLine('FINAL')\" & echo HEAD"
                    : $"-c \"(sleep {(delayedMs / 1000d).ToString(System.Globalization.CultureInfo.InvariantCulture)}; echo TAIL; echo FINAL >&2) & echo HEAD\"",
                timeoutMs, token);
        }
    }
}
