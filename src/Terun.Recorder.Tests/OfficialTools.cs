// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder.Tests
// Purpose: Shared bounded subprocess helpers for official mcap, rerun-sdk, and Linux signal tests.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using Grpc.Net.Client;
using K4os.Compression.LZ4;
using Rerun.Common.V1Alpha1;
using Rerun.LogMsg.V1Alpha1;
using Rerun.SdkComms.V1Alpha1;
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
                catch { }
            }

            return (null, missingReason);
        }

        internal static async Task<(int ExitCode, string Stdout, string Stderr)> RunPythonAsync(
            string pythonExe,
            string[] arguments,
            int timeoutSeconds = 30)
        {
            Assert.False(string.IsNullOrEmpty(pythonExe), "Required Python interpreter was not found.");
            var psi = new ProcessStartInfo(pythonExe)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-B");
            foreach (var arg in arguments)
                psi.ArgumentList.Add(arg);

            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start Python.");
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
            var stdoutTask = proc.StandardOutput.ReadToEndAsync(cts.Token);
            var stderrTask = proc.StandardError.ReadToEndAsync(cts.Token);
            try
            {
                await proc.WaitForExitAsync(cts.Token);
                await Task.WhenAll(stdoutTask, stderrTask);
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                throw new TimeoutException($"Python process timed out after {timeoutSeconds}s.");
            }
            return (proc.ExitCode, await stdoutTask, await stderrTask);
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
                "    channels = {}\n" +
                "    for rec in StreamReader(io.BytesIO(raw), validate_crcs=True).records:\n" +
                "        if isinstance(rec, Channel): channels[rec.id] = (rec.topic, rec.message_encoding)\n" +
                "        elif isinstance(rec, Message):\n" +
                "            topic, enc = channels[rec.channel_id]\n" +
                "            rows.append({'file': path, 'topic': topic, 'encoding': enc, 'logTimeNs': str(rec.log_time), 'dataUtf8': rec.data.decode('utf-8', errors='replace')})\n" +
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

        internal static async Task<OfficialRerunGrpcServer> StartRerunGrpcServerAsync()
        {
            const string script =
                "import socket, sys, time, rerun as rr\n" +
                "for _ in range(5):\n" +
                "    s = socket.socket(socket.AF_INET, socket.SOCK_STREAM)\n" +
                "    s.bind(('127.0.0.1', 0))\n" +
                "    port = s.getsockname()[1]\n" +
                "    s.close()\n" +
                "    try:\n" +
                "        rr.init('terun_recorder_test_host')\n" +
                "        url = rr.serve_grpc(grpc_port=port, server_memory_limit='256MiB')\n" +
                "        for _ in range(100):\n" +
                "            try:\n" +
                "                with socket.create_connection(('127.0.0.1', port), timeout=0.2):\n" +
                "                    print(f'READY {port} {url}', flush=True)\n" +
                "                    sys.stdin.read()\n" +
                "                    sys.exit(0)\n" +
                "            except OSError:\n" +
                "                time.sleep(0.05)\n" +
                "    except Exception:\n" +
                "        pass\n" +
                "raise RuntimeError('Failed to start official rerun gRPC server.')\n";

            var psi = new ProcessStartInfo(ProbeRerun.Value.Exe)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-B");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);

            var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start rerun server.");
            var stderrTask = proc.StandardError.ReadToEndAsync();
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                while (true)
                {
                    var line = await proc.StandardOutput.ReadLineAsync(cts.Token);
                    if (line == null)
                        throw new InvalidOperationException($"Rerun gRPC server exited early: {await WaitShortAsync(stderrTask)}");
                    if (line.StartsWith("READY ", StringComparison.Ordinal))
                    {
                        var parts = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
                        return new OfficialRerunGrpcServer(proc, int.Parse(parts[1], CultureInfo.InvariantCulture), parts[2], stderrTask);
                    }
                }
            }
            catch
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                proc.Dispose();
                throw;
            }
        }

        internal static async Task<List<(string Entity, long? SourceTimeNs, string Component, double? Scalar)>> ReadLiveRerunRowsAsync(
            int port,
            string appId,
            int expectedRows,
            int timeoutSeconds = 15)
        {
            var rows = new List<(string Entity, long? SourceTimeNs, string Component, double? Scalar)>();
            using var handler = new System.Net.Http.SocketsHttpHandler { EnableMultipleHttp2Connections = true };
            using var channel = GrpcChannel.ForAddress($"http://127.0.0.1:{port}", new GrpcChannelOptions { HttpHandler = handler });
            var client = new MessageProxyService.MessageProxyServiceClient(channel);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
            using var call = client.ReadMessages(new ReadMessagesRequest(), cancellationToken: cts.Token);

            while (rows.Count < expectedRows && await call.ResponseStream.MoveNext(cts.Token))
            {
                var arrow = call.ResponseStream.Current?.LogMsg?.ArrowMsg;
                if (arrow == null || !string.Equals(arrow.StoreId?.ApplicationId?.Id, appId, StringComparison.Ordinal))
                    continue;

                var raw = arrow.Payload.ToByteArray();
                byte[] ipc;
                if (arrow.Compression == Compression.None)
                    ipc = raw;
                else if (arrow.Compression == Compression.Lz4)
                {
                    ipc = new byte[checked((int)arrow.UncompressedSize)];
                    var decoded = LZ4Codec.Decode(raw, 0, raw.Length, ipc, 0, ipc.Length);
                    Assert.Equal(ipc.Length, decoded);
                }
                else
                    throw new NotSupportedException($"Unexpected compression {arrow.Compression}.");

                using var ms = new MemoryStream(ipc, writable: false);
                using var reader = new ArrowStreamReader(ms);
                RecordBatch batch;
                while ((batch = await reader.ReadNextRecordBatchAsync(cts.Token)) != null)
                {
                    using (batch)
                    {
                        var entity = batch.Schema.Metadata != null && batch.Schema.Metadata.TryGetValue("rerun:entity_path", out var ep)
                            ? "/" + ep.TrimStart('/')
                            : "/";
                        if (string.Equals(entity, "/__properties", StringComparison.Ordinal))
                            continue;

                        long[] srcTimes = null;
                        var firstComp = string.Empty;
                        double?[] scalars = null;
                        for (var c = 0; c < batch.Schema.FieldsList.Count; c++)
                        {
                            var f = batch.Schema.FieldsList[c];
                            if (f.Metadata == null) continue;
                            if (f.Metadata.TryGetValue("rerun:kind", out var kind)
                                && kind == "index"
                                && f.Metadata.TryGetValue("rerun:index_name", out var idx)
                                && idx == "source_time")
                            {
                                var arr = batch.Column(c);
                                srcTimes = new long[batch.Length];
                                if (arr is TimestampArray ts)
                                    for (var r = 0; r < batch.Length; r++) srcTimes[r] = ts.GetValue(r).Value;
                                else if (arr is Int64Array i64)
                                    for (var r = 0; r < batch.Length; r++) srcTimes[r] = i64.GetValue(r).Value;
                            }
                            else if (f.Metadata.TryGetValue("rerun:kind", out var dk)
                                     && dk == "data"
                                     && f.Metadata.TryGetValue("rerun:component", out var comp))
                            {
                                if (firstComp.Length == 0) firstComp = comp;
                                if (comp == "Scalars:scalars" && batch.Column(c) is ListArray list && list.Values is DoubleArray doubles)
                                {
                                    scalars = new double?[batch.Length];
                                    for (var r = 0; r < batch.Length; r++)
                                    {
                                        if (!list.IsNull(r) && list.ValueOffsets[r] < list.ValueOffsets[r + 1])
                                            scalars[r] = doubles.GetValue(list.ValueOffsets[r]);
                                    }
                                }
                            }
                        }

                        for (var r = 0; r < batch.Length; r++)
                        {
                            rows.Add((entity, srcTimes != null ? srcTimes[r] : (long?)null, firstComp, scalars != null ? scalars[r] : null));
                        }
                    }
                }
            }

            return rows;
        }

        internal static int FindClosedLoopbackPort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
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

        private static async Task<string> WaitShortAsync(Task<string> task)
        {
            var done = await Task.WhenAny(task, Task.Delay(2000));
            return done == task ? await task : "<stderr still open>";
        }
    }

    internal sealed class OfficialRerunGrpcServer : IDisposable
    {
        private readonly Process _process;
        private readonly Task<string> _stderrTask;
        private bool _disposed;

        internal OfficialRerunGrpcServer(Process process, int port, string url, Task<string> stderrTask)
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
            if (_disposed) return;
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
