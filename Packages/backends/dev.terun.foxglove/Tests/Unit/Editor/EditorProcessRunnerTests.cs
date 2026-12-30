// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Editor
// Purpose: Runtime behavior tests for FoxgloveEditorProcessRunner timeout termination and output capture.

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Unity.FoxgloveSDK.Editor;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Editor
{
    public sealed class EditorProcessRunnerTests
    {
        private const int TimedOutTreeTimeoutMs = 6000;
        private static readonly TimeSpan ExitDeadline = TimeSpan.FromSeconds(5);

        private const string ChildScript =
            "import os, sys, time\n"
            + "path = sys.argv[1]\n"
            + "with open(path + '.part', 'w') as f:\n"
            + "    f.write(str(os.getpid()))\n"
            + "os.replace(path + '.part', path)\n"
            + "time.sleep(60)\n";

        private const string ParentScript =
            "import os, subprocess, sys, time\n"
            + "parent_path, child_path, child_code = sys.argv[1], sys.argv[2], sys.argv[3]\n"
            + "subprocess.Popen([sys.executable, '-c', child_code, child_path],\n"
            + "                 stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)\n"
            + "deadline = time.time() + 30\n"
            + "while not os.path.exists(child_path) and time.time() < deadline:\n"
            + "    time.sleep(0.02)\n"
            + "with open(parent_path + '.part', 'w') as f:\n"
            + "    f.write(str(os.getpid()))\n"
            + "os.replace(parent_path + '.part', parent_path)\n"
            + "time.sleep(60)\n";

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

            var token = Guid.NewGuid().ToString("N");
            var parentPidPath = Path.Combine(Path.GetTempPath(), "foxglove-runner-parent-" + token + ".txt");
            var childPidPath = Path.Combine(Path.GetTempPath(), "foxglove-runner-child-" + token + ".txt");
            var parentPid = 0;
            var childPid = 0;
            try
            {
                var treeInfo = new ProcessStartInfo(python);
                treeInfo.ArgumentList.Add("-c");
                treeInfo.ArgumentList.Add(ParentScript);
                treeInfo.ArgumentList.Add(parentPidPath);
                treeInfo.ArgumentList.Add(childPidPath);
                treeInfo.ArgumentList.Add(ChildScript);

                var timedOut = FoxgloveEditorProcessRunner.Run(treeInfo, timeoutMs: TimedOutTreeTimeoutMs);

                childPid = ReadPid(childPidPath);
                parentPid = ReadPid(parentPidPath);
                Assert.True(timedOut.TimedOut);
                Assert.Equal(-1, timedOut.ExitCode);
                Assert.True(parentPid > 0, "Parent did not record its PID before the runner timeout.");
                Assert.True(childPid > 0, "Spawned child did not record its PID before the runner timeout.");

                var watch = Stopwatch.StartNew();
                while ((IsRunning(parentPid) || IsRunning(childPid)) && watch.Elapsed < ExitDeadline)
                    Thread.Sleep(50);
                Assert.False(IsRunning(parentPid), $"Timed-out parent PID {parentPid} is still running {watch.Elapsed} after Run returned.");
                Assert.False(IsRunning(childPid), $"Spawned child PID {childPid} survived the timed-out process tree for {watch.Elapsed}.");
            }
            finally
            {
                KillIfRunning(childPid);
                KillIfRunning(parentPid);
                foreach (var path in new[] { parentPidPath, childPidPath })
                {
                    File.Delete(path);
                    File.Delete(path + ".part");
                }
            }
        }

        private static int ReadPid(string path)
        {
            if (!File.Exists(path))
                return 0;
            return int.TryParse(File.ReadAllText(path).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid) ? pid : 0;
        }

        private static bool IsRunning(int pid)
        {
            if (pid <= 0)
                return false;

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                string stat;
                try
                {
                    stat = File.ReadAllText("/proc/" + pid.ToString(CultureInfo.InvariantCulture) + "/stat");
                }
                catch (IOException)
                {
                    return false;
                }
                catch (UnauthorizedAccessException)
                {
                    return false;
                }

                var close = stat.LastIndexOf(')');
                var state = close >= 0 && close + 2 < stat.Length ? stat[close + 2] : 'Z';
                return state != 'Z' && state != 'X';
            }

            try
            {
                using var process = Process.GetProcessById(pid);
                return !process.HasExited;
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        private static void KillIfRunning(int pid)
        {
            if (!IsRunning(pid))
                return;

            try
            {
                using var process = Process.GetProcessById(pid);
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
            catch (ArgumentException)
            {
            }
            catch (InvalidOperationException)
            {
            }
        }
    }
}
