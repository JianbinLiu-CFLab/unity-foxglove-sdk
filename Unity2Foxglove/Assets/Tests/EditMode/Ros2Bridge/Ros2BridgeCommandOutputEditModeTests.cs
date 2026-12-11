// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

#if UNITY_EDITOR_WIN
using NUnit.Framework;

namespace Unity2Foxglove.Ros2Bridge.Tests
{
    public sealed class Ros2BridgeCommandOutputEditModeTests
    {
        [Test]
        [Category("FoxRunBridgeDiagnostics")]
        public void EditorProcessRunnerReadsOutputUntilTheLastChildClosesItsPipe()
        {
            var result = new ProcessRos2BridgeCommandRunner().Run(
                "cmd.exe",
                "/d /c start \"\" /b cmd.exe /d /c \"ping.exe -n 2 127.0.0.1 >NUL & echo TAIL & echo FINAL 1>&2\" & echo HEAD",
                10000);
            Assert.That(result.Succeeded, Is.True, $"{result.FailureMessage} ({result.DurationMs} ms): stdout={result.Stdout}, stderr={result.Stderr}");
            Assert.That(result.Stdout, Does.Contain("HEAD").And.Contain("TAIL"));
            Assert.That(result.Stderr, Does.Contain("FINAL"));
        }
    }
}
#endif
