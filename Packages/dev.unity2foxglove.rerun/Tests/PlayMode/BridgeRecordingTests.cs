// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

#if RERUN_SENSOR_BRIDGE_TEST
using System;
using System.Collections;
using System.IO;
using System.Linq;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using Google.Protobuf;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.RerunSDK.IO.Rrd;
using UnityEngine;
using UnityEngine.TestTools;
using Log = global::Rerun.LogMsg.V1Alpha1;
using Msg = global::Foxglove;

namespace Unity.FoxgloveSDK.Rerun.PlayModeTests
{
    public sealed class BridgeRecordingTests
    {
        [UnityTest]
        public IEnumerator BridgeAndRerunShareACloudWithWebSocketOff()
        {
            var root = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var host = new GameObject("Bridge and Rerun");
            host.SetActive(false);
            try
            {
                var manager = host.AddComponent<FoxgloveManager>();
                typeof(FoxgloveManager).GetField("_foxgloveOutputEnabled",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(manager, false);
                manager.enabled = false;
                var provider = host.AddComponent<RerunTransportProvider>();
                provider.enabled = false;
                provider.ConfigureFileOnly("bridge", Path.Combine(root, "bridge.rrd"), shutdownTimeoutMilliseconds: 5000);
                var bridge = new RerunSensorBridgeProbe(host.transform);
                host.SetActive(true);
                yield return null;
                Assert.That(manager.RegisterFoxRunTransportProvider(bridge),
                    Is.EqualTo(FoxRunTransportRegistrationResult.Added));
                provider.enabled = true;
                yield return null;
                Assert.That(provider.isActiveAndEnabled, Is.True);
                manager.RegisterFoxRunTransportProvider(provider);
                manager.ConfigureFoxRunTransports(new[] { provider.Id.Value, bridge.Id.Value }, false, null);
                manager.enabled = true;
                yield return null;
                Assert.That(manager.ActiveFoxRunTransportSession, Is.Not.Null);
                Assert.That(manager.ActiveFoxRunTransportSession.PublishTransportIds.Count, Is.EqualTo(2));
                var cloud = new Msg.PointCloud
                {
                    FrameId = "eye",
                    Timestamp = new Google.Protobuf.WellKnownTypes.Timestamp { Seconds = 17, Nanos = 23 },
                    Pose = new Msg.Pose
                    {
                        Position = new Msg.Vector3(),
                        Orientation = new Msg.Quaternion { W = 1 }
                    },
                    PointStride = 12,
                    Data = ByteString.CopyFrom(new[] { 2f, 3f, 4f }.SelectMany(BitConverter.GetBytes).ToArray())
                };
                foreach (var name in new[] { "x", "y", "z" })
                    cloud.Fields.Add(new Msg.PackedElementField
                    {
                        Name = name, Type = Msg.PackedElementField.Types.NumericType.Float32,
                        Offset = (uint)cloud.Fields.Count * 4
                    });
                const ulong captureTime = 17000000023;
                var request = new FoxRunOrdinaryPayloadRequest("lidar", "/points", cloud.GetType().FullName,
                    cloud, captureTime, 1, FoxRunDeliveryPolicy.ProviderDefault);
                var result = manager.PublishOrdinaryTransports(in request);
                Assert.That(result.Matched, Is.EqualTo(2));
                Assert.That(result.Accepted, Is.EqualTo(2));
                Assert.That(result.Rejected, Is.Zero);
                bridge.VerifyBridgeCloud(root, captureTime);
                host.SetActive(false);
                Assert.That(Directory.GetFiles(root, "*.mcap"), Is.Empty);
                var mapped = Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg.Ros2CdrGeneratedDeserializers
                    .DeserializePointCloud(File.ReadAllBytes(Path.Combine(root, "points.cdr")));
                Assert.That(mapped.Data, Is.EqualTo(cloud.Data));
                Assert.That(mapped.Timestamp, Is.EqualTo(cloud.Timestamp));
                Assert.That(mapped.FrameId, Is.EqualTo(cloud.FrameId));
                using var stream = new BinaryReader(File.OpenRead(Directory.GetFiles(root, "*.rrd").Single()));
                stream.BaseStream.Position = RrdConstants.StreamHeaderSize;
                Assert.That(stream.ReadUInt64(), Is.EqualTo(RrdConstants.MsgKindSetStoreInfo));
                stream.BaseStream.Seek(checked((long)stream.ReadUInt64()), SeekOrigin.Current);
                Assert.That(stream.ReadUInt64(), Is.EqualTo(RrdConstants.MsgKindArrowMsg));
                var arrow = Log.ArrowMsg.Parser.ParseFrom(stream.ReadBytes(checked((int)stream.ReadUInt64())));
                using var reader = new ArrowStreamReader(new MemoryStream(arrow.Payload.ToByteArray()));
                using var row = reader.ReadNextRecordBatch();
                Assert.That(((TimestampArray)row.Column("source_time")).Values[0], Is.EqualTo((long)captureTime));
                Assert.That(((Int64Array)row.Column("log_tick")).Values[0], Is.EqualTo(1));
                var xyz = (FixedSizeListArray)((ListArray)row.Column("Points3D:positions")).Values;
                Assert.That(((FloatArray)xyz.Values).Values.ToArray(), Is.EqualTo(new[] { -3f, 4f, -2f }));
                Assert.That(stream.ReadUInt64(), Is.EqualTo(RrdConstants.MsgKindEnd));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                Directory.Delete(root, true);
            }
        }
    }
}
#endif
