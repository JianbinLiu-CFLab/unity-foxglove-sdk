// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.IO.Rrd;
using UnityEngine;
using Xunit;
using Wire = global::Rerun.Common.V1Alpha1;
using Log = global::Rerun.LogMsg.V1Alpha1;

namespace Unity.FoxgloveSDK.Rerun.UnitTests
{
    public sealed class RerunMappingConfigurationTests
    {
        [Fact]
        public void NextRecordingSettingsDoNotChangeAnActiveStream()
        {
            var host = new GameObject("pending settings");
            var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var provider = host.AddComponent<RerunTransportProvider>();
                provider.ConfigureOutput(RerunOutputMode.FileAndLive, "first", Path.Combine(root, "a.rrd"), "invalid",
                    reconnect: false, maximumQueueMessages: 13, maximumQueueMegabytes: 3, shutdownTimeoutMilliseconds: 5000);
                for (ulong generation = 1; generation <= 2; generation++)
                {
                    Assert.True(provider.TryCaptureSession(generation, out var session, out var reason), reason);
                    var output = Assert.IsType<RerunTransportSession>(session);
                    using (session)
                    {
                        if (generation == 1)
                        {
                            provider.ConfigureFileOnly("second", Path.Combine(root, "b.rrd"), shutdownTimeoutMilliseconds: 5000);
                            provider.RecordingCompression = RerunRecordingCompression.Lz4;
                        }
                        var active = output.OutputDiagnostics;
                        Assert.Equal(generation == 1 ? "first" : "second", active.ApplicationId);
                        Assert.Equal(generation == 1 ? RerunRecordingCompression.None : RerunRecordingCompression.Lz4,
                            active.RecordingCompression);
                        Assert.Equal(output.RecordingPath, active.RecordingPath);
                        Assert.Equal(generation == 1 ? RerunOutputMode.FileAndLive : RerunOutputMode.FileOnly, active.Mode);
                        Assert.Equal(generation == 1 ? "invalid" : string.Empty, active.GrpcEndpoint);
                        Assert.Equal(generation != 1, active.Reconnect);
                        Assert.Equal(generation == 1 ? 13 : 256, active.MaximumQueueMessages);
                        Assert.Equal((generation == 1 ? 3L : 16L) << 20, active.MaximumQueueBytes);
                        Assert.Equal(5000, active.ShutdownTimeoutMilliseconds);
                        Assert.Equal(RerunIngressPointBudget.DefaultFrameLimit, active.MaximumIngressPointsPerFrame);
                        Assert.Equal(RerunIngressPointBudget.DefaultRate, active.MaximumIngressPointsPerSecond);
                        Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, 2.5, 1).Accepted);
                    }
                    Assert.Equal(1, output.OutputDiagnostics.File.Written);
                    using var input = new BinaryReader(File.OpenRead(output.RecordingPath));
                    input.BaseStream.Position = RrdConstants.StreamHeaderSize;
                    Assert.Equal(RrdConstants.MsgKindSetStoreInfo, input.ReadUInt64());
                    var length = checked((long)input.ReadUInt64());
                    input.BaseStream.Seek(length, SeekOrigin.Current);
                    Assert.Equal(RrdConstants.MsgKindArrowMsg, input.ReadUInt64());
                    var message = Log.ArrowMsg.Parser.ParseFrom(input.ReadBytes(checked((int)input.ReadUInt64())));
                    Assert.Equal(generation == 1 ? Wire.Compression.None : Wire.Compression.Lz4, message.Compression);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                Directory.Delete(root, true);
            }
        }
    }
}
