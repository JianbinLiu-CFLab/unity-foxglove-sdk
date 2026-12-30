// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Threading;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Runtime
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

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TerminationFailurePreservesTheReasonForStopping(bool cancel)
        {
            var windows = Environment.OSVersion.Platform == PlatformID.Win32NT;
            using var cancellation = new CancellationTokenSource();
            var runner = new ProcessRos2BridgeCommandRunner(process =>
            {
                process.Kill();
                throw new System.ComponentModel.Win32Exception(5, "termination denied");
            });
            if (cancel)
                cancellation.CancelAfter(300);
            var result = runner.Run(windows ? "ping.exe" : "/bin/sleep",
                windows ? "-n 10 127.0.0.1" : "10", cancel ? 10000 : 300, cancellation.Token);
            Assert.Equal(!cancel, result.TimedOut);
            Assert.Contains(cancel ? "cancelled" : "timed out", result.FailureMessage);
            Assert.Contains("termination denied", result.FailureMessage);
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
