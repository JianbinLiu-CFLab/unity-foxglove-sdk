// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Rerun.Tests
// Purpose: Public-API end-to-end verification of the Unity-independent Terun.Rerun library.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using Grpc.Core;
using Grpc.Net.Client;
using K4os.Compression.LZ4;
using Rerun.Common.V1Alpha1;
using Rerun.LogMsg.V1Alpha1;
using Rerun.SdkComms.V1Alpha1;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Xunit;

namespace Terun.Rerun.Tests
{
    /// <summary>End-to-end .rrd recording, official rerun verify/readback, and official live gRPC server tests.</summary>
    public sealed class RerunLibraryEndToEndTests
    {
        private const long BaseTimeNs = 1_700_000_000_000_000_000L;

        /// <summary>Verifies Terun.Rerun references no Unity or Foxglove assemblies and rejects insecure remote endpoints by default.</summary>
        [Fact]
        public void LibraryAssemblyIsUnityAndFoxgloveIndependentAndEnforcesRemoteTls()
        {
            var referenced = typeof(RerunOutputSession).Assembly.GetReferencedAssemblies();
            Assert.DoesNotContain(
                referenced,
                name => name.Name != null
                    && (name.Name.StartsWith("UnityEngine", StringComparison.OrdinalIgnoreCase)
                        || name.Name.StartsWith("UnityEditor", StringComparison.OrdinalIgnoreCase)
                        || name.Name.StartsWith("Terun.Foxglove", StringComparison.OrdinalIgnoreCase)
                        || name.Name.StartsWith("Unity.FoxgloveSDK", StringComparison.OrdinalIgnoreCase)));

            using var session = new RerunOutputSession(new RerunOutputSessionOptions
            {
                OutputMode = RerunOutputMode.LiveOnly,
                GrpcEndpoint = "rerun+http://remote.example.invalid:9876/proxy",
                AllowInsecureRemoteEndpoint = false,
                Reconnect = false,
            });
            Assert.False(session.IsRunning);
            Assert.Equal(RerunLiveState.Failed, session.LiveDiagnostics.LiveState);
            Assert.False(string.IsNullOrWhiteSpace(session.LiveDiagnostics.LastError));
        }

        /// <summary>Records all public archetypes to uncompressed and LZ4 .rrd files without Python dependencies.</summary>
        [Fact]
        public void FileOnlySessionRecordsAllPublicArchetypesWithZeroDropAndValidMagic()
        {
            var tempDir = CreateTempDirectory("terun-rerun-managed-");
            try
            {
                foreach (var compression in new[] { RerunRecordingCompression.None, RerunRecordingCompression.Lz4 })
                {
                    var rrdPath = Path.Combine(tempDir, $"sample_{compression}.rrd");
                    WriteRepresentativeRecording(rrdPath, compression);

                    Assert.True(File.Exists(rrdPath));
                    var bytes = File.ReadAllBytes(rrdPath);
                    Assert.True(bytes.Length > 32);
                    Assert.Equal((byte)'R', bytes[0]);
                    Assert.Equal((byte)'R', bytes[1]);
                    Assert.Equal((byte)'F', bytes[2]);
                    Assert.Equal((byte)'2', bytes[3]);
                }
            }
            finally
            {
                DeleteTempDirectory(tempDir);
            }
        }

        /// <summary>Verifies uncompressed and LZ4 .rrd files pass official rerun rrd verify and Python readback with exact content.</summary>
        [OfficialRerunFact]
        public async Task RecordedRrdPassesOfficialRerunVerifyAndPythonReadback()
        {
            var tempDir = CreateTempDirectory("terun-rerun-rrd-");
            try
            {
                const string readbackScript =
                    "import sys\n" +
                    "import rerun as rr\n" +
                    "rec = rr.recording.load_recording(sys.argv[1])\n" +
                    "scalars, texts, transforms, points, boxes, lines, images, pinholes, view_coords = [], [], [], [], [], [], [], [], []\n" +
                    "for chunk in rec.chunks():\n" +
                    "    ep = '/' + chunk.entity_path.lstrip('/')\n" +
                    "    b = chunk.to_record_batch()\n" +
                    "    if ep == '/__properties': continue\n" +
                    "    cols = {}\n" +
                    "    for f in b.schema:\n" +
                    "        meta = f.metadata or {}\n" +
                    "        if meta.get(b'rerun:kind') == b'data':\n" +
                    "            comp = meta.get(b'rerun:component', f.name.encode()).decode()\n" +
                    "            cols[comp] = b.column(f.name).to_pylist()\n" +
                    "    if ep == '/world': view_coords.extend(cols['ViewCoordinates:xyz'])\n" +
                    "    elif ep == '/telemetry/scalar': scalars.extend(v[0] for v in cols['Scalars:scalars'])\n" +
                    "    elif ep == '/logs/app': texts.extend(zip(cols['TextLog:text'], cols['TextLog:level']))\n" +
                    "    elif ep == '/world/arm': transforms.extend(cols['Transform3D:translation'])\n" +
                    "    elif ep == '/world/points': points.extend(cols['Points3D:positions'])\n" +
                    "    elif ep == '/world/boxes': boxes.extend(cols['Boxes3D:half_sizes'])\n" +
                    "    elif ep == '/world/lines': lines.extend(cols['LineStrips3D:strips'])\n" +
                    "    elif ep == '/world/cam/image': images.extend(cols['EncodedImage:media_type'])\n" +
                    "    elif ep == '/world/cam/pinhole': pinholes.extend(cols['Pinhole:resolution'])\n" +
                    "assert view_coords == [[[3, 1, 6]]], view_coords\n" +
                    "assert sorted(scalars) == [0.5, 1.0, 1.5, 2.0, 2.5], scalars\n" +
                    "assert sorted(texts) == [(['arm \\u81c2 0'], ['INFO']), (['arm \\u81c2 1'], ['WARN']), (['arm \\u81c2 2'], ['INFO'])], texts\n" +
                    "assert len(transforms) == 2, transforms\n" +
                    "assert len(points) == 2, points\n" +
                    "assert len(boxes) == 1, boxes\n" +
                    "assert len(lines) == 1, lines\n" +
                    "assert images == [['image/png']], images\n" +
                    "assert len(pinholes) == 1, pinholes\n" +
                    "print('OFFICIAL_RRD_READBACK_OK')\n";

                foreach (var compression in new[] { RerunRecordingCompression.None, RerunRecordingCompression.Lz4 })
                {
                    var rrdPath = Path.Combine(tempDir, $"official_{compression}.rrd");
                    WriteRepresentativeRecording(rrdPath, compression);

                    await OfficialRerunToolchain.VerifyRrdWithOfficialCliAsync(rrdPath);

                    var (code, stdout, stderr) = await OfficialRerunToolchain.RunPythonAsync(new[] { "-c", readbackScript, rrdPath });
                    Assert.True(code == 0, $"Official Python readback failed for {compression} ({code}):\n{stderr}\n{stdout}");
                    Assert.Contains("OFFICIAL_RRD_READBACK_OK", stdout, StringComparison.Ordinal);
                }
            }
            finally
            {
                DeleteTempDirectory(tempDir);
            }
        }

        /// <summary>Streams live gRPC data to an official rerun-sdk==0.31.4 proxy server and reads every row back via MessageProxyService.ReadMessages.</summary>
        [OfficialRerunFact]
        public async Task LiveGrpcSessionStreamsThroughOfficialRerunServerWithFullReadback()
        {
            var tempDir = CreateTempDirectory("terun-rerun-live-");
            var rrdPath = Path.Combine(tempDir, "live_mirror.rrd");
            const string appId = "terun_dotnet_live_e2e";

            try
            {
                using var server = await OfficialRerunToolchain.StartOfficialGrpcServerAsync();

                using (var session = new RerunOutputSession(new RerunOutputSessionOptions
                {
                    OutputMode = RerunOutputMode.FileAndLive,
                    GrpcEndpoint = server.Url,
                    RrdPath = rrdPath,
                    ApplicationId = appId,
                    RecordingCompression = RerunRecordingCompression.Lz4,
                    WriteViewCoordinates = true,
                    ConnectTimeoutMilliseconds = 5000,
                    WriteTimeoutMilliseconds = 5000,
                    ShutdownTimeoutMilliseconds = 10_000,
                }))
                {
                    await WaitForLiveConnectedAsync(session, TimeSpan.FromSeconds(10));

                    for (var i = 0; i < 10; i++)
                    {
                        var snap = RerunTimelineSnapshot.Create(BaseTimeNs + i * 1_000_000L, logTick: i + 1);
                        Assert.True(session.WriteScalar("/telemetry/live_scalar", i * 0.5, snap));
                    }
                    for (var i = 0; i < 3; i++)
                    {
                        var snap = RerunTimelineSnapshot.Create(BaseTimeNs + (10 + i) * 1_000_000L, logTick: 11 + i);
                        Assert.True(session.WriteTextLog("/logs/live", $"live-log-{i}", "INFO", snap));
                    }
                    for (var i = 0; i < 2; i++)
                    {
                        var snap = RerunTimelineSnapshot.Create(BaseTimeNs + (13 + i) * 1_000_000L, logTick: 14 + i);
                        Assert.True(session.WriteTransform3D("/world/live_arm", i * 1.0f, 2.0f, -3.0f, 0f, 0f, 0f, 1f, snap));
                    }
                    Assert.True(session.WritePoints3D(
                        "/world/live_points",
                        new[] { new RerunPoint3DValue(1f, 2f, 3f, 0xFF00AAFFu, 0.25f) },
                        RerunTimelineSnapshot.Create(BaseTimeNs + 15_000_000L, logTick: 16)));

                    session.Flush();
                    session.Stop();

                    Assert.False(session.Diagnostics.IsFaulted, session.Diagnostics.LastError);
                    Assert.Equal(16, session.Diagnostics.Written);
                    Assert.Equal(0, session.Diagnostics.Dropped);
                    Assert.False(session.LiveStopTimedOut);
                    Assert.Equal(0, session.LiveDiagnostics.DroppedCount);
                    Assert.Equal(0, session.LiveDiagnostics.WriteTimeoutCount);
                }

                // Read every forwarded LogMsg back from the official Rerun 0.31.4 gRPC proxy server.
                var observedAppIds = new List<string>();
                var rowCountsByEntity = new Dictionary<string, int>(StringComparer.Ordinal);
                var readScalars = new List<double>();
                var readLogs = new List<string>();
                var totalDataRows = 0;

                using (var httpHandler = new SocketsHttpHandler { EnableMultipleHttp2Connections = true })
                using (var channel = GrpcChannel.ForAddress(
                    $"http://127.0.0.1:{server.Port}",
                    new GrpcChannelOptions { HttpHandler = httpHandler }))
                {
                    var client = new MessageProxyService.MessageProxyServiceClient(channel);
                    using var readCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    using var call = client.ReadMessages(new ReadMessagesRequest(), cancellationToken: readCts.Token);

                    while (totalDataRows < 17 && await call.ResponseStream.MoveNext(readCts.Token))
                    {
                        var logMsg = call.ResponseStream.Current?.LogMsg;
                        if (logMsg == null)
                            continue;

                        if (logMsg.SetStoreInfo != null)
                        {
                            var seenAppId = logMsg.SetStoreInfo.Info?.StoreId?.ApplicationId?.Id;
                            if (!string.IsNullOrEmpty(seenAppId))
                                observedAppIds.Add(seenAppId);
                            continue;
                        }

                        if (logMsg.ArrowMsg == null)
                            continue;

                        var chunkAppId = logMsg.ArrowMsg.StoreId?.ApplicationId?.Id;
                        if (!string.Equals(chunkAppId, appId, StringComparison.Ordinal))
                            continue;

                        var ipcBytes = DecodeArrowPayload(logMsg.ArrowMsg);
                        using var ms = new MemoryStream(ipcBytes, writable: false);
                        using var arrowReader = new ArrowStreamReader(ms);
                        RecordBatch batch;
                        while ((batch = await arrowReader.ReadNextRecordBatchAsync(readCts.Token)) != null)
                        {
                            using (batch)
                            {
                                var entity = ReadEntityPath(batch);
                                if (string.Equals(entity, "/__properties", StringComparison.Ordinal))
                                    continue;

                                rowCountsByEntity[entity] = rowCountsByEntity.TryGetValue(entity, out var existing)
                                    ? existing + batch.Length
                                    : batch.Length;
                                totalDataRows += batch.Length;

                                if (string.Equals(entity, "/telemetry/live_scalar", StringComparison.Ordinal))
                                    ExtractDoubleScalars(batch, readScalars);
                                else if (string.Equals(entity, "/logs/live", StringComparison.Ordinal))
                                    ExtractStringsByComponent(batch, "TextLog:text", readLogs);
                            }
                        }
                    }
                }

                Assert.Contains(appId, observedAppIds);
                Assert.Equal(17, totalDataRows);
                Assert.Equal(1, rowCountsByEntity["/world"]);
                Assert.Equal(10, rowCountsByEntity["/telemetry/live_scalar"]);
                Assert.Equal(3, rowCountsByEntity["/logs/live"]);
                Assert.Equal(2, rowCountsByEntity["/world/live_arm"]);
                Assert.Equal(1, rowCountsByEntity["/world/live_points"]);

                readScalars.Sort();
                Assert.Equal(new[] { 0.0, 0.5, 1.0, 1.5, 2.0, 2.5, 3.0, 3.5, 4.0, 4.5 }, readScalars);
                readLogs.Sort(StringComparer.Ordinal);
                Assert.Equal(new[] { "live-log-0", "live-log-1", "live-log-2" }, readLogs);

                // Also verify the simultaneously recorded .rrd mirror passes official verify and matches 17 rows.
                await OfficialRerunToolchain.VerifyRrdWithOfficialCliAsync(rrdPath);
                const string mirrorCheckScript =
                    "import sys, rerun as rr\n" +
                    "rows = sum(c.to_record_batch().num_rows for c in rr.recording.load_recording(sys.argv[1]).chunks() if '/' + c.entity_path.lstrip('/') != '/__properties')\n" +
                    "assert rows == 17, rows\n" +
                    "print('MIRROR_OK')\n";
                var (mirrorCode, mirrorOut, mirrorErr) = await OfficialRerunToolchain.RunPythonAsync(new[] { "-c", mirrorCheckScript, rrdPath });
                Assert.True(mirrorCode == 0, $"Mirror .rrd check failed ({mirrorCode}):\n{mirrorErr}\n{mirrorOut}");
                Assert.Contains("MIRROR_OK", mirrorOut, StringComparison.Ordinal);
            }
            finally
            {
                DeleteTempDirectory(tempDir);
            }
        }

        private static void WriteRepresentativeRecording(string rrdPath, RerunRecordingCompression compression)
        {
            using var session = new RerunOutputSession(new RerunOutputSessionOptions
            {
                OutputMode = RerunOutputMode.FileOnly,
                RrdPath = rrdPath,
                ApplicationId = "terun_dotnet_file_e2e",
                RecordingCompression = compression,
                WriteViewCoordinates = true,
                ShutdownTimeoutMilliseconds = 10_000,
            });

            for (var i = 0; i < 5; i++)
            {
                var snap = RerunTimelineSnapshot.Create(BaseTimeNs + i * 1_000_000L, logTick: i + 1);
                Assert.True(session.WriteScalar("/telemetry/scalar", (i + 1) * 0.5, snap));
            }

            Assert.True(session.WriteTextLog("/logs/app", "arm 臂 0", "INFO", RerunTimelineSnapshot.Create(BaseTimeNs, logTick: 1)));
            Assert.True(session.WriteTextLog("/logs/app", "arm 臂 1", "WARN", RerunTimelineSnapshot.Create(BaseTimeNs + 1_000_000L, logTick: 2)));
            Assert.True(session.WriteTextLog("/logs/app", "arm 臂 2", "INFO", RerunTimelineSnapshot.Create(BaseTimeNs + 2_000_000L, logTick: 3)));

            Assert.True(session.WriteTransform3D("/world/arm", 0f, 2f, -3f, 0f, 0.6f, 0f, 0.8f, RerunTimelineSnapshot.Create(BaseTimeNs, logTick: 1)));
            Assert.True(session.WriteTransform3D("/world/arm", 1f, 2.5f, -2.5f, 0f, 0f, 0f, 1f, RerunTimelineSnapshot.Create(BaseTimeNs + 1_000_000L, logTick: 2)));

            Assert.True(session.WritePoints3D(
                "/world/points",
                new[]
                {
                    new RerunPoint3DValue(1f, 2f, -3f, 0x0A141EFFu, 0.25f),
                    new RerunPoint3DValue(4f, 5f, -6f, 0x141E28FFu, 0.5f),
                },
                RerunTimelineSnapshot.Create(BaseTimeNs, logTick: 1)));
            Assert.True(session.WritePoints3D(
                "/world/points",
                new[] { new RerunPoint3DValue(0.5f, -1.5f, 2.5f, 0xFF0000FFu, 0.125f) },
                RerunTimelineSnapshot.Create(BaseTimeNs + 1_000_000L, logTick: 2)));

            Assert.True(session.WriteBoxes3D(
                "/world/boxes",
                new[] { new RerunBox3D(new RerunVec3(1f, 2f, -3f), new RerunVec3(0.5f, 0.25f, 0.125f), new RerunQuat(0f, 0f, 0f, 1f), 0xFF8000FFu) },
                RerunTimelineSnapshot.Create(BaseTimeNs, logTick: 1)));

            Assert.True(session.WriteLineStrips3D(
                "/world/lines",
                new[] { new RerunLineStrip3D(new[] { new RerunVec3(0f, 0f, 0f), new RerunVec3(1f, 0.5f, -0.5f) }, 0x00FF80FFu) },
                RerunTimelineSnapshot.Create(BaseTimeNs, logTick: 1)));

            Assert.True(session.WriteEncodedImage(
                "/world/cam/image",
                new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x01, 0x02, 0x03, 0xFF },
                "image/png",
                RerunTimelineSnapshot.Create(BaseTimeNs, logTick: 1)));

            Assert.True(session.WritePinhole(
                "/world/cam/pinhole",
                RerunPinhole.FromVerticalFov(640, 480, 60f),
                RerunTimelineSnapshot.Create(BaseTimeNs, logTick: 1)));

            session.Flush();
            session.Stop();

            Assert.False(session.Diagnostics.IsFaulted, session.Diagnostics.LastError);
            Assert.Equal(16, session.Diagnostics.Queued);
            Assert.Equal(16, session.Diagnostics.Written);
            Assert.Equal(0, session.Diagnostics.Dropped);
        }

        private static byte[] DecodeArrowPayload(ArrowMsg arrowMsg)
        {
            var raw = arrowMsg.Payload.ToByteArray();
            if (arrowMsg.Compression == Compression.None)
                return raw;
            if (arrowMsg.Compression == Compression.Lz4)
            {
                var uncompressedSize = checked((int)arrowMsg.UncompressedSize);
                var output = new byte[uncompressedSize];
                var decoded = LZ4Codec.Decode(raw, 0, raw.Length, output, 0, output.Length);
                Assert.Equal(uncompressedSize, decoded);
                return output;
            }
            throw new NotSupportedException($"Unsupported ArrowMsg compression: {arrowMsg.Compression}.");
        }

        private static string ReadEntityPath(RecordBatch batch)
        {
            if (batch.Schema.Metadata != null
                && batch.Schema.Metadata.TryGetValue("rerun:entity_path", out var path)
                && !string.IsNullOrEmpty(path))
            {
                return "/" + path.TrimStart('/');
            }
            return "/";
        }

        private static void ExtractDoubleScalars(RecordBatch batch, List<double> target)
        {
            for (var colIdx = 0; colIdx < batch.Schema.FieldsList.Count; colIdx++)
            {
                var field = batch.Schema.FieldsList[colIdx];
                if (field.Metadata == null
                    || !field.Metadata.TryGetValue("rerun:component", out var comp)
                    || !string.Equals(comp, "Scalars:scalars", StringComparison.Ordinal))
                    continue;

                var listArray = Assert.IsType<ListArray>(batch.Column(colIdx));
                var values = Assert.IsType<DoubleArray>(listArray.Values);
                for (var row = 0; row < listArray.Length; row++)
                {
                    if (listArray.IsNull(row))
                        continue;
                    var start = listArray.ValueOffsets[row];
                    var end = listArray.ValueOffsets[row + 1];
                    for (var j = start; j < end; j++)
                        target.Add(values.GetValue(j).Value);
                }
            }
        }

        private static void ExtractStringsByComponent(RecordBatch batch, string componentName, List<string> target)
        {
            for (var colIdx = 0; colIdx < batch.Schema.FieldsList.Count; colIdx++)
            {
                var field = batch.Schema.FieldsList[colIdx];
                if (field.Metadata == null
                    || !field.Metadata.TryGetValue("rerun:component", out var comp)
                    || !string.Equals(comp, componentName, StringComparison.Ordinal))
                    continue;

                var listArray = Assert.IsType<ListArray>(batch.Column(colIdx));
                var values = Assert.IsType<StringArray>(listArray.Values);
                for (var row = 0; row < listArray.Length; row++)
                {
                    if (listArray.IsNull(row))
                        continue;
                    var start = listArray.ValueOffsets[row];
                    var end = listArray.ValueOffsets[row + 1];
                    for (var j = start; j < end; j++)
                        target.Add(values.GetString(j));
                }
            }
        }

        private static async Task WaitForLiveConnectedAsync(RerunOutputSession session, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                var live = session.LiveDiagnostics;
                if (live.LiveState == RerunLiveState.Connected)
                    return;
                if (live.LiveState == RerunLiveState.Failed)
                    throw new InvalidOperationException($"Live gRPC session failed before connecting: {live.LastError}");
                await Task.Delay(25);
            }

            var finalStats = session.LiveDiagnostics;
            throw new TimeoutException(
                $"Live gRPC session did not reach Connected within {timeout.TotalSeconds:F1}s " +
                $"(state={finalStats.LiveState}, lastError='{finalStats.LastError}').");
        }

        private static string CreateTempDirectory(string prefix)
        {
            var path = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        private static void DeleteTempDirectory(string path)
        {
            try { Directory.Delete(path, recursive: true); } catch { }
        }
    }
}
