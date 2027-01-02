// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Rerun.Tests
// Purpose: Manages bounded subprocess execution against the pinned official rerun-sdk==0.31.4 toolchain.

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Terun.Rerun.Tests
{
    /// <summary>Executes official rerun-sdk==0.31.4 verification; required on Linux CI, cleanly skipped if absent elsewhere.</summary>
    internal sealed class OfficialRerunFactAttribute : FactAttribute
    {
        private static readonly Lazy<(string Exe, string Reason)> Probe = new(ProbePythonWithRerun);

        public OfficialRerunFactAttribute()
        {
            var (exe, reason) = Probe.Value;
            if (string.IsNullOrEmpty(exe))
            {
                var isLinuxCi = RuntimeInformation.IsOSPlatform(OSPlatform.Linux)
                    && string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase);
                if (!isLinuxCi)
                    Skip = reason;
            }
        }

        internal static (string Exe, string Reason) ResolvePythonWithRerun() => Probe.Value;

        private static (string Exe, string Reason) ProbePythonWithRerun()
        {
            var candidates = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? new[] { "python", "python3" }
                : new[] { "python3", "python" };

            foreach (var exe in candidates)
            {
                try
                {
                    var psi = new ProcessStartInfo(exe)
                    {
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    };
                    psi.ArgumentList.Add("-B");
                    psi.ArgumentList.Add("-c");
                    psi.ArgumentList.Add("import rerun, pyarrow; print(rerun.__version__)");

                    using var proc = Process.Start(psi);
                    if (proc != null)
                    {
                        _ = proc.StandardOutput.ReadToEndAsync();
                        _ = proc.StandardError.ReadToEndAsync();
                        if (!proc.WaitForExit(15_000))
                        {
                            try { proc.Kill(entireProcessTree: true); } catch { }
                        }
                        else if (proc.ExitCode == 0)
                        {
                            return (exe, null);
                        }
                    }
                }
                catch
                {
                    // Try next candidate executable.
                }
            }

            return (null, "Official Python 'rerun-sdk' and 'pyarrow' packages are not installed in this environment.");
        }
    }

    /// <summary>Bounded helper methods for invoking official rerun-sdk CLI, Python readback, and gRPC proxy server.</summary>
    internal static class OfficialRerunToolchain
    {
        internal static async Task<(int ExitCode, string Stdout, string Stderr)> RunPythonAsync(
            string[] arguments,
            int timeoutSeconds = 30,
            string workingDirectory = null)
        {
            var (pythonExe, reason) = OfficialRerunFactAttribute.ResolvePythonWithRerun();
            Assert.False(string.IsNullOrEmpty(pythonExe), reason ?? "Official Python rerun-sdk is unavailable.");

            var psi = new ProcessStartInfo(pythonExe)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            if (!string.IsNullOrEmpty(workingDirectory))
                psi.WorkingDirectory = workingDirectory;

            psi.ArgumentList.Add("-B");
            foreach (var arg in arguments)
                psi.ArgumentList.Add(arg);

            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start Python process.");
            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
            var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            try
            {
                await proc.WaitForExitAsync(timeoutCts.Token);
                await Task.WhenAll(stdoutTask, stderrTask);
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                throw new TimeoutException($"Official Rerun Python process timed out after {timeoutSeconds} seconds.");
            }

            return (proc.ExitCode, await stdoutTask, await stderrTask);
        }

        internal static async Task VerifyRrdWithOfficialCliAsync(string rrdPath)
        {
            var (exitCode, stdout, stderr) = await RunPythonAsync(new[] { "-m", "rerun", "rrd", "verify", rrdPath });
            Assert.True(exitCode == 0, $"Official 'rerun rrd verify' failed ({exitCode}) for '{rrdPath}':\n{stderr}\n{stdout}");
        }

        internal static async Task<OfficialGrpcServerHandle> StartOfficialGrpcServerAsync(int startupTimeoutSeconds = 20)
        {
            var (pythonExe, reason) = OfficialRerunFactAttribute.ResolvePythonWithRerun();
            Assert.False(string.IsNullOrEmpty(pythonExe), reason ?? "Official Python rerun-sdk is unavailable.");

            const string serverScript =
                "import socket, sys, time, rerun as rr\n" +
                "last_err = None\n" +
                "for _ in range(5):\n" +
                "    s = socket.socket(socket.AF_INET, socket.SOCK_STREAM)\n" +
                "    s.bind(('127.0.0.1', 0))\n" +
                "    port = s.getsockname()[1]\n" +
                "    s.close()\n" +
                "    try:\n" +
                "        rr.init('terun_official_proxy_host')\n" +
                "        url = rr.serve_grpc(grpc_port=port, server_memory_limit='256MiB')\n" +
                "        ready = False\n" +
                "        for _ in range(100):\n" +
                "            try:\n" +
                "                with socket.create_connection(('127.0.0.1', port), timeout=0.2):\n" +
                "                    ready = True\n" +
                "                    break\n" +
                "            except OSError:\n" +
                "                time.sleep(0.05)\n" +
                "        if ready:\n" +
                "            print(f'READY {port} {url}', flush=True)\n" +
                "            sys.stdin.read()\n" +
                "            sys.exit(0)\n" +
                "    except Exception as ex:\n" +
                "        last_err = ex\n" +
                "raise RuntimeError(f'Failed to start official rerun gRPC server: {last_err}')\n";

            var psi = new ProcessStartInfo(pythonExe)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-B");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(serverScript);

            var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start official Rerun gRPC server.");
            var stderrTask = proc.StandardError.ReadToEndAsync();
            try
            {
                using var startupCts = new CancellationTokenSource(TimeSpan.FromSeconds(startupTimeoutSeconds));
                string readyLine = null;
                while (true)
                {
                    var candidate = await proc.StandardOutput.ReadLineAsync(startupCts.Token);
                    if (candidate == null)
                        break;
                    if (candidate.StartsWith("READY ", StringComparison.Ordinal))
                    {
                        readyLine = candidate;
                        break;
                    }
                }
                if (string.IsNullOrWhiteSpace(readyLine))
                {
                    var err = await WaitShortStderrAsync(stderrTask);
                    throw new InvalidOperationException($"Official Rerun gRPC server failed to signal readiness: {err}");
                }

                var parts = readyLine.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
                Assert.Equal(3, parts.Length);
                var port = int.Parse(parts[1], CultureInfo.InvariantCulture);
                var url = parts[2];
                return new OfficialGrpcServerHandle(proc, port, url, stderrTask);
            }
            catch
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                proc.Dispose();
                throw;
            }
        }

        internal static string LocateRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "spec"))
                    && File.Exists(Path.Combine(dir.FullName, "NuGet.config")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException($"Could not locate repository root from '{AppContext.BaseDirectory}'.");
        }

        private static async Task<string> WaitShortStderrAsync(Task<string> stderrTask)
        {
            var completed = await Task.WhenAny(stderrTask, Task.Delay(TimeSpan.FromSeconds(2)));
            return completed == stderrTask ? await stderrTask : "<stderr still open>";
        }
    }

    /// <summary>Owns one ephemeral official Rerun gRPC proxy server process and guarantees process-tree cleanup.</summary>
    internal sealed class OfficialGrpcServerHandle : IDisposable
    {
        private readonly Process _process;
        private readonly Task<string> _stderrTask;
        private bool _disposed;

        internal OfficialGrpcServerHandle(Process process, int port, string url, Task<string> stderrTask)
        {
            _process = process;
            Port = port;
            Url = url;
            _stderrTask = stderrTask;
        }

        internal int Port { get; }
        internal string Url { get; }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            try { _process.StandardInput.Close(); } catch { }
            try
            {
                if (!_process.HasExited && !_process.WaitForExit(2000))
                    _process.Kill(entireProcessTree: true);
            }
            catch { }

            try { _process.WaitForExit(2000); } catch { }
            _ = _stderrTask;
            _process.Dispose();
        }
    }
}
