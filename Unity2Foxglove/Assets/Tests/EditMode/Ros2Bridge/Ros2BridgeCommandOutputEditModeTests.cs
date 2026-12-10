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
                "/d /c start \"\" /b powershell -NoProfile -Command \"Start-Sleep -Milliseconds 800; Write-Output TAIL\" & echo HEAD",
                10000);
            Assert.That(result.Succeeded, Is.True, result.FailureMessage);
            Assert.That(result.Stdout, Does.Contain("HEAD").And.Contain("TAIL"));
        }
    }
}
#endif
