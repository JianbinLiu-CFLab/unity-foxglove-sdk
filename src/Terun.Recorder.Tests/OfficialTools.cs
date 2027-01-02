// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder.Tests
// Purpose: Shared bounded subprocess helpers for official mcap, rerun-sdk, CLI, WSS certs, and Linux signal tests.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using Unity.RerunSDK.Core;
using Xunit;

namespace Terun.Recorder.Tests
{
    internal sealed class OfficialMcapFactAttribute : FactAttribute
    {
        public OfficialMcapFactAttribute()
        {
            var (exe, reason) = OfficialTools.ProbeMcap.Value;
            if (string.IsNullOrEmpty(exe) && !OfficialTools.IsLinuxCi)
                Skip = reason;
        }
    }

    internal sealed class OfficialRerunFactAttribute : FactAttribute
    {
        public OfficialRerunFactAttribute()
        {
            var (exe, reason) = OfficialTools.ProbeRerun.Value;
            if (string.IsNullOrEmpty(exe) && !OfficialTools.IsLinuxCi)
                Skip = reason;
        }
    }

    internal sealed class OfficialDualFactAttribute : FactAttribute
    {
        public OfficialDualFactAttribute()
        {
            var (mcapExe, mcapReason) = OfficialTools.ProbeMcap.Value;
            var (rerunExe, rerunReason) = OfficialTools.ProbeRerun.Value;
            if (string.IsNullOrEmpty(mcapExe) && !OfficialTools.IsLinuxCi)
                Skip = mcapReason;
            else if (string.IsNullOrEmpty(rerunExe) && !OfficialTools.IsLinuxCi)
                Skip = rerunReason;
        }
    }

    internal sealed class LinuxSignalFactAttribute : FactAttribute
    {
        public LinuxSignalFactAttribute()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                Skip = "POSIX SIGTERM graceful shutdown test runs on Linux only.";
        }
    }

    internal static class OfficialTools
    {
        internal static bool IsLinuxCi =>
            RuntimeInformation.IsOSPlatform(OSPlatform.Linux)
            && string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase);

        internal static readonly Lazy<(string Exe, string Reason)> ProbeMcap =
            new(() => ProbePythonModule("import mcap.stream_reader; print('OK')", "Official Python 'mcap' package is unavailable."));

        internal static readonly Lazy<(string Exe, string Reason)> ProbeRerun =
            new(() => ProbePythonModule("import rerun, pyarrow; print(rerun.__version__)", "Official Python 'rerun-sdk'/'pyarrow' packages are unavailable."));

        private static (string Exe, string Reason) ProbePythonModule(string code, string missingReason)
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
                    psi.ArgumentList.Add(code);
                    using var proc = Process.Start(psi);
                    if (proc != null)
                    {
                        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                        var outTask = proc.StandardOutput.ReadToEndAsync(cts.Token);
                        var errTask = proc.StandardError.ReadToEndAsync(cts.Token);
                        if (!proc.WaitForExit(15_000))
                        {
                            KillAndReap(proc);
                        }
                        else
                        {
                            try { Task.WaitAll(new Task[] { outTask, errTask }, 2_000); } catch { }
                            if (proc.ExitCode == 0)
                                return (exe, null);
                        }
                    }
                }
                catch { }
            }

            return (null, missingReason);
        }

        internal static async Task<(int ExitCode, string Stdout, string Stderr)> RunProcessAsync(
            string fileName,
            string[] arguments,
            IDictionary<string, string> environment = null,
            int timeoutSeconds = 30)
        {
            var psi = new ProcessStartInfo(fileName)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var arg in arguments)
                psi.ArgumentList.Add(arg);
            if (environment != null)
            {
                foreach (var kv in environment)
                    psi.Environment[kv.Key] = kv.Value;
            }

            using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start '{fileName}'.");
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
            var stdoutTask = proc.StandardOutput.ReadToEndAsync(cts.Token);
            var stderrTask = proc.StandardError.ReadToEndAsync(cts.Token);
            try
            {
                await proc.WaitForExitAsync(cts.Token);
                await Task.WhenAll(stdoutTask, stderrTask);
                return (proc.ExitCode, await stdoutTask, await stderrTask);
            }
            catch (OperationCanceledException)
            {
                KillAndReap(proc);
                throw new TimeoutException($"Process '{fileName}' timed out after {timeoutSeconds}s.");
            }
        }

        internal static Task<(int ExitCode, string Stdout, string Stderr)> RunPythonAsync(
            string pythonExe,
            string[] arguments,
            int timeoutSeconds = 30)
        {
            Assert.False(string.IsNullOrEmpty(pythonExe), "Required Python interpreter was not found.");
            var allArgs = new string[arguments.Length + 1];
            allArgs[0] = "-B";
            Array.Copy(arguments, 0, allArgs, 1, arguments.Length);
            return RunProcessAsync(pythonExe, allArgs, timeoutSeconds: timeoutSeconds);
        }

        internal static Task<(int ExitCode, string Stdout, string Stderr)> RunRecorderCliAsync(
            string[] recorderArgs,
            IDictionary<string, string> environment = null,
            int timeoutSeconds = 20)
        {
            var dllPath = typeof(RecorderHost).Assembly.Location;
            var args = new string[recorderArgs.Length + 2];
            args[0] = "exec";
            args[1] = dllPath;
            Array.Copy(recorderArgs, 0, args, 2, recorderArgs.Length);
            return RunProcessAsync("dotnet", args, environment, timeoutSeconds);
        }

        internal static async Task VerifyRrdAsync(string rrdPath)
        {
            var (code, stdout, stderr) = await RunPythonAsync(ProbeRerun.Value.Exe, new[] { "-m", "rerun", "rrd", "verify", rrdPath });
            Assert.True(code == 0, $"rerun rrd verify failed ({code}) for '{rrdPath}':\n{stderr}\n{stdout}");
        }

        internal static async Task<string> DumpMcapJsonAsync(IReadOnlyList<string> mcapPaths)
        {
            const string script =
                "import io, json, sys\n" +
                "from mcap.stream_reader import StreamReader\n" +
                "from mcap.records import Schema, Channel, Message\n" +
                "rows = []\n" +
                "for path in sys.argv[1:]:\n" +
                "    raw = open(path, 'rb').read()\n" +
                "    schemas = {}\n" +
                "    channels = {}\n" +
                "    for rec in StreamReader(io.BytesIO(raw), validate_crcs=True).records:\n" +
                "        if isinstance(rec, Schema): schemas[rec.id] = (rec.name, rec.encoding)\n" +
                "        elif isinstance(rec, Channel): channels[rec.id] = (rec.topic, rec.message_encoding, rec.schema_id)\n" +
                "        elif isinstance(rec, Message):\n" +
                "            topic, enc, sid = channels[rec.channel_id]\n" +
                "            sname, senc = schemas.get(sid, ('', ''))\n" +
                "            rows.append({'file': path, 'topic': topic, 'encoding': enc, 'schemaName': sname, 'schemaEncoding': senc, 'logTimeNs': str(rec.log_time), 'dataUtf8': rec.data.decode('utf-8', errors='replace')})\n" +
                "print(json.dumps(rows))\n";

            var args = new List<string> { "-c", script };
            args.AddRange(mcapPaths);
            var (code, stdout, stderr) = await RunPythonAsync(ProbeMcap.Value.Exe, args.ToArray());
            Assert.True(code == 0, $"Official mcap reader failed ({code}):\n{stderr}\n{stdout}");
            return stdout;
        }

        internal static async Task<string> DumpRrdJsonAsync(IReadOnlyList<string> rrdPaths)
        {
            const string script =
                "import json, sys\n" +
                "import pyarrow as pa\n" +
                "import rerun as rr\n" +
                "rows = []\n" +
                "for path in sys.argv[1:]:\n" +
                "    rec = rr.recording.load_recording(path)\n" +
                "    for chunk in rec.chunks():\n" +
                "        ep = '/' + chunk.entity_path.lstrip('/')\n" +
                "        if ep == '/__properties': continue\n" +
                "        b = chunk.to_record_batch()\n" +
                "        src_times = None\n" +
                "        comps = {}\n" +
                "        for f in b.schema:\n" +
                "            m = f.metadata or {}\n" +
                "            k = m.get(b'rerun:kind')\n" +
                "            if k == b'index' and m.get(b'rerun:index_name') == b'source_time':\n" +
                "                src_times = b.column(f.name).cast(pa.int64()).to_pylist()\n" +
                "            elif k == b'data':\n" +
                "                name = m.get(b'rerun:component', f.name.encode()).decode()\n" +
                "                comps[name] = b.column(f.name).to_pylist()\n" +
                "        for i in range(b.num_rows):\n" +
                "            row = {'file': path, 'entity': ep, 'sourceTimeNs': str(src_times[i]) if src_times is not None else None, 'components': {c: v[i] for c, v in comps.items() if v[i] is not None}}\n" +
                "            rows.append(row)\n" +
                "print(json.dumps(rows))\n";

            var args = new List<string> { "-c", script };
            args.AddRange(rrdPaths);
            var (code, stdout, stderr) = await RunPythonAsync(ProbeRerun.Value.Exe, args.ToArray());
            Assert.True(code == 0, $"Official rerun reader failed ({code}):\n{stderr}\n{stdout}");
            return stdout;
        }

        internal static Task<OfficialRerunGrpcServer> StartRerunGrpcServerAsync()
            => OfficialRerunLiveHelper.StartRerunGrpcServerAsync();

        internal static Task<List<LiveRerunRow>> ReadLiveRerunRowsAsync(
            int port,
            string appId,
            int expectedRows,
            int timeoutSeconds = 15)
            => OfficialRerunLiveHelper.ReadLiveRerunRowsAsync(port, appId, expectedRows, timeoutSeconds);

        internal static async Task WaitForLiveConnectedAsync(RecorderHost host, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                if (host.RerunLiveState == RerunLiveState.Connected)
                    return;
                await Task.Delay(25);
            }
            Assert.Equal(RerunLiveState.Connected, host.RerunLiveState);
        }

        internal static void CreateSelfSignedPfx(string pfxPath, string password)
        {
            using var rsa = RSA.Create(2048);
            var req = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var san = new SubjectAlternativeNameBuilder();
            san.AddDnsName("localhost");
            san.AddIpAddress(IPAddress.Loopback);
            req.CertificateExtensions.Add(san.Build());
            using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
            var bytes = cert.Export(X509ContentType.Pfx, password);
            File.WriteAllBytes(pfxPath, bytes);
        }

        internal static int FindClosedLoopbackPort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        internal static void KillAndReap(Process proc)
        {
            try
            {
                if (!proc.HasExited)
                    proc.Kill(entireProcessTree: true);
            }
            catch { }
            try { proc.WaitForExit(2_000); } catch { }
        }

        internal static string CreateTempDir(string prefix)
        {
            var dir = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        internal static void DeleteTempDir(string dir)
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }

        internal static async Task<string> WaitShortAsync(Task<string> task)
        {
            var done = await Task.WhenAny(task, Task.Delay(2000));
            return done == task ? await task : "<stderr still open>";
        }
    }
}
