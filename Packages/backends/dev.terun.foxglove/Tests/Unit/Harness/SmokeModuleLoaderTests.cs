// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class SmokeModuleLoaderTests
    {
        [Fact]
        public void SmokeModuleLoaderRestoresOnlyInsertedSysPathsBehaviorally()
        {
            var scriptPath = Path.Combine(TestSources.RepoRoot, "Scripts", "smoke", "test_core_smoke_scripts", "foundation.py");
            Assert.True(File.Exists(scriptPath), "Missing smoke foundation script: " + scriptPath);

            const string pythonProbe = @"
import ast, pathlib, sys, tempfile
script = pathlib.Path(sys.argv[1])
source = script.read_text(encoding='utf-8')
tree = ast.parse(source)
fn = next(n for n in ast.walk(tree) if isinstance(n, ast.FunctionDef) and n.name == 'load_smoke_module')
fn_src = ast.get_source_segment(source, fn)
assert 'inserted_paths = []' in fn_src, 'expected inserted_paths tracking'
assert 'sys.path.remove(inserted_path)' in fn_src, 'expected targeted sys.path removal'
assert 'original_path = list(sys.path)' not in fn_src, 'unexpected full sys.path copy'
assert 'sys.path[:] = original_path' not in fn_src, 'unexpected full sys.path slice overwrite'

# Behavioral check: load_smoke_module removes only the sibling path it inserted and preserves
# both pre-existing entries and entries added by the loaded module (would fail under sys.path[:] = original_path).
sys.path.insert(0, str(script.parent.parent))
import test_core_smoke_scripts.foundation as mod
pre_sentinel = '__plan229d_pre_sentinel__'
mod_sentinel = '__plan229d_mod_sentinel__'
sys.path.append(pre_sentinel)
with tempfile.TemporaryDirectory() as tmp:
    tmp_dir = pathlib.Path(tmp).resolve()
    probe_mod = tmp_dir / 'plan229d_probe_mod.py'
    probe_mod.write_text(f'import sys\nsys.path.append({mod_sentinel!r})\nVALUE = 42\n', encoding='utf-8')
    try:
        loaded = mod.load_smoke_module('plan229d_smoke_target', str(probe_mod))
        assert loaded.VALUE == 42
        assert str(tmp_dir) not in sys.path, 'loader leaked its own inserted sibling directory'
        assert pre_sentinel in sys.path, 'pre-existing sys.path sentinel was removed'
        assert mod_sentinel in sys.path, 'loader overwrote sys.path instead of removing only inserted paths'
    finally:
        for item in (pre_sentinel, mod_sentinel, str(tmp_dir)):
            while item in sys.path:
                sys.path.remove(item)
print('OK')
";

            var (exitCode, stdout, stderr) = RunSmokeLoaderPythonProbe(pythonProbe, scriptPath);
            Assert.True(exitCode == 0 && stdout.Trim().EndsWith("OK", StringComparison.Ordinal),
                $"Python smoke loader probe failed (exit={exitCode}): stdout={stdout} stderr={stderr}");
        }

        private static (int ExitCode, string Stdout, string Stderr) RunSmokeLoaderPythonProbe(string code, string scriptPath)
        {
            var candidates = OperatingSystem.IsWindows()
                ? new[] { "python", "python3" }
                : new[] { "python3", "python" };
            (int ExitCode, string Stdout, string Stderr)? lastResult = null;
            Exception lastError = null;
            foreach (var candidate in candidates)
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = candidate,
                        WorkingDirectory = TestSources.RepoRoot,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    psi.ArgumentList.Add("-c");
                    psi.ArgumentList.Add(code);
                    psi.ArgumentList.Add(scriptPath);
                    using var proc = Process.Start(psi);
                    if (proc == null)
                        continue;
                    var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                    var stderrTask = proc.StandardError.ReadToEndAsync();
                    if (!proc.WaitForExit(30000))
                    {
                        try { proc.Kill(entireProcessTree: true); } catch { }
                        Task.WaitAll(new Task[] { stdoutTask, stderrTask }, 5000);
                        return (-1, stdoutTask.IsCompletedSuccessfully ? stdoutTask.Result : string.Empty,
                            "Timed out waiting for " + candidate);
                    }
                    Task.WaitAll(new Task[] { stdoutTask, stderrTask }, 5000);
                    var stdout = stdoutTask.IsCompletedSuccessfully ? stdoutTask.Result : string.Empty;
                    var stderr = stderrTask.IsCompletedSuccessfully ? stderrTask.Result : string.Empty;
                    if (proc.ExitCode == 9009)
                    {
                        lastResult = (proc.ExitCode, stdout, stderr);
                        continue;
                    }
                    return (proc.ExitCode, stdout, stderr);
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }

            if (lastResult.HasValue)
                return lastResult.Value;
            throw new InvalidOperationException("Could not launch python/python3 for smoke loader probe.", lastError);
        }
    }
}
