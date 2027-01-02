// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder.Tests
// Purpose: Official Rerun gRPC test server launcher and Arrow IPC live readback decoder.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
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
    internal sealed class LiveRerunRow
    {
        public string Entity { get; set; }
        public long? SourceTimeNs { get; set; }
        public string Component { get; set; }
        public double? Scalar { get; set; }
        public string Text { get; set; }
        public string Level { get; set; }
        public float[] Translation { get; set; }
        public float[] Quaternion { get; set; }
    }

    internal static class OfficialRerunLiveHelper
    {
        internal static async Task<OfficialRerunGrpcServer> StartRerunGrpcServerAsync()
        {
            const string script =
                "import socket, sys, time, rerun as rr\n" +
                "last_err = None\n" +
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
                "    except Exception as exc:\n" +
                "        last_err = exc\n" +
                "raise RuntimeError(f'Failed to start official rerun gRPC server: {last_err}')\n";

            var psi = new ProcessStartInfo(OfficialTools.ProbeRerun.Value.Exe)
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
                        throw new InvalidOperationException($"Rerun gRPC server exited early: {await OfficialTools.WaitShortAsync(stderrTask)}");
                    if (line.StartsWith("READY ", StringComparison.Ordinal))
                    {
                        var parts = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
                        var stdoutDrainTask = proc.StandardOutput.ReadToEndAsync();
                        return new OfficialRerunGrpcServer(proc, int.Parse(parts[1], CultureInfo.InvariantCulture), parts[2], stdoutDrainTask, stderrTask);
                    }
                }
            }
            catch
            {
                OfficialTools.KillAndReap(proc);
                proc.Dispose();
                throw;
            }
        }

        internal static async Task<List<LiveRerunRow>> ReadLiveRerunRowsAsync(
            int port,
            string appId,
            int expectedRows,
            int timeoutSeconds = 15)
        {
            var rows = new List<LiveRerunRow>();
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
                        ExtractBatchRows(batch, rows);
                }
            }

            return rows;
        }

        private static void ExtractBatchRows(RecordBatch batch, List<LiveRerunRow> rows)
        {
            var entity = batch.Schema.Metadata != null && batch.Schema.Metadata.TryGetValue("rerun:entity_path", out var ep)
                ? "/" + ep.TrimStart('/')
                : "/";
            if (string.Equals(entity, "/__properties", StringComparison.Ordinal))
                return;

            long[] srcTimes = null;
            var firstComp = string.Empty;
            double?[] scalars = null;
            string[] texts = null;
            string[] levels = null;
            float[][] translations = null;
            float[][] quaternions = null;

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
                    if (comp == "Scalars:scalars" && batch.Column(c) is ListArray sList && sList.Values is DoubleArray doubles)
                    {
                        scalars = new double?[batch.Length];
                        for (var r = 0; r < batch.Length; r++)
                            if (!sList.IsNull(r) && sList.ValueOffsets[r] < sList.ValueOffsets[r + 1])
                                scalars[r] = doubles.GetValue(sList.ValueOffsets[r]);
                    }
                    else if (comp == "TextLog:text" && batch.Column(c) is ListArray tList && tList.Values is StringArray tStrings)
                    {
                        texts = ReadFirstStrings(tList, tStrings, batch.Length);
                    }
                    else if (comp == "TextLog:level" && batch.Column(c) is ListArray lList && lList.Values is StringArray lStrings)
                    {
                        levels = ReadFirstStrings(lList, lStrings, batch.Length);
                    }
                    else if (comp == "Transform3D:translation" && batch.Column(c) is ListArray trList && trList.Values is FixedSizeListArray trFixed && trFixed.Values is FloatArray trFloats)
                    {
                        translations = ReadFirstFloatVectors(trList, trFloats, 3, batch.Length);
                    }
                    else if (comp == "Transform3D:quaternion" && batch.Column(c) is ListArray qList && qList.Values is FixedSizeListArray qFixed && qFixed.Values is FloatArray qFloats)
                    {
                        quaternions = ReadFirstFloatVectors(qList, qFloats, 4, batch.Length);
                    }
                }
            }

            for (var r = 0; r < batch.Length; r++)
            {
                rows.Add(new LiveRerunRow
                {
                    Entity = entity,
                    SourceTimeNs = srcTimes != null ? srcTimes[r] : (long?)null,
                    Component = firstComp,
                    Scalar = scalars != null ? scalars[r] : null,
                    Text = texts != null ? texts[r] : null,
                    Level = levels != null ? levels[r] : null,
                    Translation = translations != null ? translations[r] : null,
                    Quaternion = quaternions != null ? quaternions[r] : null,
                });
            }
        }

        private static string[] ReadFirstStrings(ListArray list, StringArray values, int len)
        {
            var result = new string[len];
            for (var r = 0; r < len; r++)
                if (!list.IsNull(r) && list.ValueOffsets[r] < list.ValueOffsets[r + 1])
                    result[r] = values.GetString(list.ValueOffsets[r]);
            return result;
        }

        private static float[][] ReadFirstFloatVectors(ListArray list, FloatArray values, int dim, int len)
        {
            var result = new float[len][];
            for (var r = 0; r < len; r++)
            {
                if (!list.IsNull(r) && list.ValueOffsets[r] < list.ValueOffsets[r + 1])
                {
                    var baseIdx = list.ValueOffsets[r] * dim;
                    var vec = new float[dim];
                    for (var k = 0; k < dim; k++)
                        vec[k] = values.GetValue(baseIdx + k).Value;
                    result[r] = vec;
                }
            }
            return result;
        }
    }

    internal sealed class OfficialRerunGrpcServer : IDisposable
    {
        private readonly Process _process;
        private readonly Task<string> _stdoutDrainTask;
        private readonly Task<string> _stderrTask;
        private bool _disposed;

        internal OfficialRerunGrpcServer(Process process, int port, string url, Task<string> stdoutDrainTask, Task<string> stderrTask)
        {
            _process = process;
            Port = port;
            Url = url;
            _stdoutDrainTask = stdoutDrainTask;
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
            _ = _stdoutDrainTask;
            _ = _stderrTask;
            _process.Dispose();
        }
    }
}
