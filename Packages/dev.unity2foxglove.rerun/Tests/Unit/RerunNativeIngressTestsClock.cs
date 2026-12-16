// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Reflection;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.Camera;
using Unity.RerunSDK.IO.Rrd;
using Unity2Foxglove.Ros2ForUnity.Native;
using Xunit;
using Log = global::Rerun.LogMsg.V1Alpha1;

namespace Unity.FoxgloveSDK.Rerun.UnitTests
{
    public sealed class RerunNativeIngressTestsClock
    {
        [Fact]
        public void ReenablingRouterAppliesTheNewClockAndKeepsTheSessionSequence()
        {
            var provider = new RerunTransportProvider { isActiveAndEnabled = true };
            provider.ConfigureFileOnly("clocks", Path.Combine(Path.GetTempPath(), "clocks.rrd"),
                shutdownTimeoutMilliseconds: 5000);
            var registry = new FoxRunTransportProviderRegistry();
            registry.Register(provider);
            var selection = new FoxRunTransportSelection(new[] { provider.Id.Value }, false, null);
            Assert.True(registry.TryCaptureSession(selection, 17, out var session, out _));
            Assert.True(session.TryGetPublishTransport(provider.Id, out var sink));
            var output = Assert.IsType<RerunTransportSession>(sink);
            var manager = new FoxgloveManager { ActiveFoxRunTransportSession = session };
            var router = new Ros2ForUnityIngressRouter();
            var bridge = new Ros2ForUnityCompressedImageInboundBridge
                { gameObject = new UnityEngine.GameObject("image"), Topic = "/camera" };
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = router.GetType();
            type.GetField("_manager", flags).SetValue(router, manager);
            type.GetField("_images", flags).SetValue(router, bridge);
            try
            {
                using (session)
                {
                    for (var i = 0; i < 3; i++)
                    {
                        if (i == 2)
                            type.GetField("_timeDomain", flags).SetValue(router, FoxRunIngressTimeDomain.RosSimulation);
                        type.GetMethod("OnEnable", flags).Invoke(router, null);
                        var image = new SensorCompressedImageFrame((ulong)(10 - i), "cam",
                            RerunIngressRecording.Png, "png", "/camera");
                        type.GetMethod("OnImage", flags).Invoke(router, new object[] { image });
                        Assert.Equal(1, router.LastResult.Accepted);
                        type.GetMethod("OnDisable", flags).Invoke(router, null);
                    }
                }
                using var input = new BinaryReader(File.OpenRead(output.RecordingPath));
                input.BaseStream.Position = RrdConstants.StreamHeaderSize;
                int count = 0;
                while (true)
                {
                    var kind = input.ReadUInt64();
                    if (kind == RrdConstants.MsgKindEnd) break;
                    var payload = input.ReadBytes(checked((int)input.ReadUInt64()));
                    if (kind != RrdConstants.MsgKindArrowMsg) continue;
                    using var ipc = new ArrowStreamReader(new MemoryStream(Log.ArrowMsg.Parser.ParseFrom(payload).Payload.ToByteArray()));
                    using var row = ipc.ReadNextRecordBatch();
                    Assert.Equal(count, ((Int64Array)row.Column("log_tick")).Values[0]);
                    if (count < 2)
                        Assert.Equal(10 - count, ((TimestampArray)row.Column("source_time")).Values[0]);
                    else
                    {
                        Assert.DoesNotContain(row.Schema.FieldsList, field => field.Name == "source_time");
                        Assert.Equal(8, Assert.IsType<DurationArray>(row.Column("sim_time")).Values[0]);
                    }
                    count++;
                }
                Assert.Equal(3, count);
            }
            finally
            {
                session.Dispose();
                File.Delete(output.RecordingPath);
            }
        }
    }
}
