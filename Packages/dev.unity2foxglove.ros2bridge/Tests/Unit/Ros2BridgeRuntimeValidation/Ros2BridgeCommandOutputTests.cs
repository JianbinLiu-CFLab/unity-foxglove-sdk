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
            var result = RunDelayedOutput(3000, CancellationToken.None, delaySeconds: 6);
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

        private static Ros2BridgeCommandResult RunDelayedOutput(int timeoutMs, CancellationToken token, int delaySeconds = 1)
        {
            var windows = Environment.OSVersion.Platform == PlatformID.Win32NT;
            return new ProcessRos2BridgeCommandRunner().Run(
                windows ? "cmd.exe" : "/bin/sh",
                windows
                    ? $"/d /c start \"\" /b cmd.exe /d /c \"ping.exe -n {delaySeconds + 1} 127.0.0.1 >NUL & echo TAIL & echo FINAL 1>&2\" & echo HEAD"
                    : $"-c \"(sleep {delaySeconds}; echo TAIL; echo FINAL >&2) & echo HEAD\"",
                timeoutMs, token);
        }
    }
}
