// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Packages/dev.unity2foxglove.rerun/Tests/Runtime
// Purpose: Checks generated publishing through the real Hub, Manager, MCAP and RRD outputs.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.IO;
using Unity.RerunSDK.IO.Rrd;
using UnityEngine;
using RerunLogMsg = Rerun.LogMsg.V1Alpha1;

namespace Unity.FoxgloveSDK.Rerun.Tests
{
    public sealed class RerunCaptureTests
    {
        [TestCase("/test/capture", true, true, false)]
        [TestCase("/test/explicit", true, true, false)]
        [TestCase("/test/capture", true, false, false)]
        [TestCase("/test/capture", false, true, false)]
        [TestCase("/test/capture", true, true, true)]
        public void GeneratedEndpointsShareOneCapture(
            string topic, bool foxglove, bool rerun, bool failDisk)
        {
            var root = Path.Combine(Path.GetTempPath(), "capture-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var host = new GameObject("RerunCapture");
            var manager = host.AddComponent<FoxgloveManager>();
            var hub = host.AddComponent<FoxgloveLogHub>();
            IFoxgloveLogSource source = topic == "/test/explicit"
                ? (IFoxgloveLogSource)host.AddComponent<RerunExplicitProbe>()
                : host.AddComponent<RerunCaptureProbe>();
            try
            {
                var port = new TcpListener(IPAddress.Loopback, 0);
                port.Start();
                var availablePort = ((IPEndPoint)port.LocalEndpoint).Port;
                port.Stop();
                ConfigureCapture(manager, "_port", availablePort);
                ConfigureCapture(manager, "_foxgloveOutputEnabled", foxglove);
                ConfigureCapture(manager, "_enableRecording", foxglove);
                ConfigureCapture(manager, "_recordingDirectory", root);
                ConfigureCapture(hub, "_manager", manager);
                ConfigureCapture(hub, "_enableFallbackSceneScan", false);
                var output = host.AddComponent<RerunTransportProvider>();
                var path = Path.Combine(root, "probe.rrd");
                if (failDisk)
                {
                    File.WriteAllBytes(path, new byte[1]);
                    path = Path.Combine(path, "unwritable.rrd");
                }
                output.ConfigureFileOnly("capture-tests", path, 64, 4, 5000);
                var observer = new Int32TransportProbe();
                var ids = new List<string>();
                if (foxglove)
                    ids.Add(FoxgloveWebSocketTransport.Id);
                if (rerun && topic != "/test/explicit")
                    ids.Add(output.Id.Value);
                if (foxglove && rerun)
                {
                    manager.RegisterFoxRunTransportProvider(observer);
                    ids.Add(observer.Id.Value);
                }
                manager.ConfigureFoxRunTransports(ids, false, null);
                manager.StartServer();
                Assert.That(manager.IsRunning, Is.EqualTo(foxglove));
                Assert.That(manager.LastFoxRunTransportSessionCaptureError, Is.Null);
                Assert.That(manager.ActiveFoxRunTransportSession.TryGetPublishTransport(
                    output.Id, out var transport), Is.EqualTo(rerun));
                var session = (RerunTransportSession)transport;
                if (failDisk)
                    Assert.That(session.CaptureStatus(FoxRunTransportCapabilities.Publish).State,
                        Is.EqualTo(FoxRunTransportObservedState.Failed));

                var index = Enumerable.Range(0, source.FoxgloveLog_TopicCount)
                    .Single(i => source.FoxgloveLog_GetTopic(i).Topic == topic);
                for (var i = 1; i <= 2; i++)
                {
                    Assert.That(FoxgloveLogHub.Trigger(source, index), Is.True);
                    var reads = source is RerunExplicitProbe explicitProbe
                        ? explicitProbe.Reads : ((RerunCaptureProbe)source).Reads;
                    Assert.That(reads, Is.EqualTo(i));
                }

                EndCaptureManager(manager);
                var records = foxglove ? ReadCaptureMcap(root, topic) : new List<McapMessage>();
                var rows = rerun && !failDisk ? ReadCaptureRrd(session.RecordingPath, topic) : new List<Sample>();
                var evidence = Environment.GetEnvironmentVariable("RERUN_VALIDATION_OUTPUT");
                if (!string.IsNullOrEmpty(evidence) && rerun && !failDisk)
                {
                    var sampleDir = Path.Combine(evidence, Path.GetFileName(root));
                    Directory.CreateDirectory(sampleDir);
                    foreach (var file in Directory.GetFiles(root))
                        File.Copy(file, Path.Combine(sampleDir, Path.GetFileName(file)));
                }
                var hasRos = foxglove && rerun && topic == "/test/capture";
                Assert.That(records.Count, Is.EqualTo(foxglove ? 2 : 0));
                Assert.That(rows.Count, Is.EqualTo(rerun && !failDisk ? 2 : 0));
                Assert.That(observer.Received.Count, Is.EqualTo(hasRos ? 2 : 0));
                if (!rerun)
                    Assert.That(Directory.GetFiles(root, "*.rrd"), Is.Empty);
                for (var i = 0; i < 2; i++)
                {
                    if (foxglove)
                    {
                        var data = JsonUtility.FromJson<Values>(Encoding.UTF8.GetString(records[i].Data));
                        Assert.That(topic == "/test/capture" ? data.CaptureValue : data.ExplicitValue, Is.EqualTo(i + 1));
                        Assert.That(records[i].Sequence, Is.EqualTo(i));
                        Assert.That(records[i].LogTime, Is.Positive);
                    }
                    if (rerun && !failDisk)
                    {
                        Assert.That(rows[i].Value, Is.EqualTo(i + 1));
                        Assert.That(rows[i].Sequence, Is.EqualTo(i));
                        if (foxglove)
                            Assert.That(rows[i].Time, Is.EqualTo(records[i].LogTime));
                    }
                    if (hasRos)
                    {
                        Assert.That(observer.Received[i].Value, Is.EqualTo(i + 1));
                        Assert.That(observer.Received[i].Time, Is.EqualTo(records[i].LogTime));
                        Assert.That(observer.Received[i].Sequence, Is.EqualTo(records[i].Sequence));
                    }
                }
            }
            finally
            {
                FoxgloveLogHub.UnregisterSource(source);
                if (manager.ActiveFoxRunTransportSession != null)
                    EndCaptureManager(manager);
                UnityEngine.Object.DestroyImmediate(host);
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void ExplicitSelectionDoesNotExpandInheritedTopics()
        {
            var host = new GameObject("ScopedTransportCapture");
            var manager = host.AddComponent<FoxgloveManager>();
            var hub = host.AddComponent<FoxgloveLogHub>();
            var inherited = host.AddComponent<RerunCaptureProbe>();
            var declared = host.AddComponent<RerunExplicitProbe>();
            var output = host.AddComponent<RerunTransportProvider>();
            string path = null;
            try
            {
                ConfigureCapture(manager, "_foxgloveOutputEnabled", false);
                ConfigureCapture(hub, "_manager", manager);
                output.ConfigureFileOnly("selection", Path.Combine(Path.GetTempPath(), "selection.rrd"));
                var observer = new Int32TransportProbe();
                manager.RegisterFoxRunTransportProvider(observer);
                manager.ConfigureFoxRunTransports(new[] { observer.Id.Value }, false, null);
                manager.StartServer();
                Assert.That(manager.ActiveFoxRunTransportSession.TryGetPublishTransport(output.Id, out var transport), Is.True);
                var session = (RerunTransportSession)transport;
                path = session.RecordingPath;
                Assert.That(FoxgloveLogHub.Trigger(inherited, 0), Is.True);
                Assert.That(observer.Received.Count, Is.EqualTo(1));
                Assert.That(session.Diagnostics.Queued, Is.Zero);
                Assert.That(FoxgloveLogHub.Trigger(declared, 0), Is.True);
                Assert.That(observer.Received.Count, Is.EqualTo(1));
                EndCaptureManager(manager);
                Assert.That(session.Diagnostics.Written, Is.EqualTo(1));
                Assert.That(ReadCaptureRrd(path, "/test/explicit").Count, Is.EqualTo(1));
            }
            finally
            {
                FoxgloveLogHub.UnregisterSource(inherited);
                FoxgloveLogHub.UnregisterSource(declared);
                if (manager.ActiveFoxRunTransportSession != null)
                    EndCaptureManager(manager);
                UnityEngine.Object.DestroyImmediate(host);
                if (path != null)
                    File.Delete(path);
            }
        }

        [Test]
        public void ScheduledCaptureHonorsCadenceAndSkipsTriggerTopics()
        {
            var host = new GameObject("CaptureCadence");
            var hub = host.AddComponent<FoxgloveLogHub>();
            var probe = host.AddComponent<RerunCaptureProbe>();
            try
            {
                ConfigureCapture(hub, "_enableFallbackSceneScan", false);
                FoxgloveLogHub.RegisterSource(probe);
                EnableHub(hub);
                UpdateHub(hub);
                UpdateHub(hub);
                Assert.That(probe.SlowReads, Is.EqualTo(1));
                Assert.That(probe.Reads, Is.Zero);
            }
            finally
            {
                FoxgloveLogHub.UnregisterSource(probe);
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ParentChildCompositionConvertsOnlyUnityPoses()
        {
            var parent = new Pose(new Vector3(3, -4, 5), Quaternion.Euler(0, 90, 0));
            var child = new Pose(Vector3.forward, Quaternion.Euler(90, 0, 0));
            var world = child.GetTransformedBy(parent);
            var expected = RerunFrameTransformConverter.FromUnity(world.position, world.rotation);
            var result = RerunFrameTransformConverter.FromUnity(child.position, child.rotation)
                .GetTransformedBy(RerunFrameTransformConverter.FromUnity(parent.position, parent.rotation));
            Assert.That(Vector3.Distance(result.position, expected.position), Is.LessThan(0.00001f));
            Assert.That(Quaternion.Angle(result.rotation, expected.rotation), Is.LessThan(0.01f));
            var encoded = RerunTransportEncoding.RightHandedTransform(expected);
            Assert.That(BitConverter.ToSingle(encoded.Payload.Span.Slice(8)), Is.EqualTo(-world.position.z));
        }

        private static void ConfigureCapture(object target, string field, object value)
            => target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);

        private static void EnableHub(FoxgloveLogHub hub)
            => typeof(FoxgloveLogHub).GetMethod("OnEnable", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(hub, null);

        private static void UpdateHub(FoxgloveLogHub hub)
            => typeof(FoxgloveLogHub).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(hub, null);

        private static void EndCaptureManager(FoxgloveManager manager)
            => typeof(FoxgloveManager).GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(manager, null);

        private static List<McapMessage> ReadCaptureMcap(string root, string topic)
        {
            using var stream = File.OpenRead(Directory.GetFiles(root, "*.mcap").Single());
            using var reader = new McapReader(stream);
            var summary = reader.ReadSummary();
            var id = summary.Channels.Single(c => c.Topic == topic).Id;
            return reader.ReadSequentialMessages(summary.DataSectionEndOffset)
                .Where(m => m.ChannelId == id).ToList();
        }

        private static List<Sample> ReadCaptureRrd(string path, string topic)
        {
            var result = new List<Sample>();
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);
            stream.Position = RrdConstants.StreamHeaderSize;
            while (stream.Position < stream.Length)
            {
                var kind = reader.ReadUInt64();
                var length = checked((int)reader.ReadUInt64());
                if (kind == RrdConstants.MsgKindEnd)
                    break;
                var bytes = reader.ReadBytes(length);
                if (kind != RrdConstants.MsgKindArrowMsg)
                    continue;
                var message = RerunLogMsg.ArrowMsg.Parser.ParseFrom(bytes);
                using var ipc = new ArrowStreamReader(new MemoryStream(message.Payload.ToByteArray()));
                using var batch = ipc.ReadNextRecordBatch();
                Assert.That(batch.Schema.Metadata["rerun:entity_path"], Is.EqualTo("telemetry" + topic));
                result.Add(new Sample(
                    ((DoubleArray)((ListArray)batch.Column("Scalars:scalars")).Values).Values[0],
                    (ulong)((TimestampArray)batch.Column("source_time")).Values[0],
                    (ulong)((Int64Array)batch.Column("log_tick")).Values[0]));
            }
            return result;
        }

        [Serializable]
        private sealed class Values
        {
            public int CaptureValue = -1;
            public int ExplicitValue = -1;
        }

        private readonly struct Sample
        {
            internal Sample(double value, ulong time, ulong sequence)
                => (Value, Time, Sequence) = (value, time, sequence);

            internal readonly double Value;
            internal readonly ulong Time;
            internal readonly ulong Sequence;
        }

        private sealed class Int32TransportProbe : IFoxRunTransportProvider, IFoxRunTransportSession,
            IFoxRunGeneratedTransportSession
        {
            internal readonly List<Sample> Received = new List<Sample>();
            public FoxRunTransportId Id => new FoxRunTransportId("test.ros2.int32");
            public FoxRunTransportCapabilities Capabilities => FoxRunTransportCapabilities.Publish;
            public FoxRunTransportLifecycleState LifecycleState => FoxRunTransportLifecycleState.Available;
            public ulong Generation { get; private set; }

            public bool TryCaptureSession(ulong generation, out IFoxRunTransportSession session, out string reason)
            {
                Generation = generation;
                session = this;
                reason = string.Empty;
                return true;
            }

            public FoxRunTransportPublishResult PublishGenerated(in FoxRunGeneratedTransportPublishRequest request)
            {
                var topic = request.Topic;
                var source = request.Source;
                var member = Enumerable.Range(0, source.FoxRunTransport_MemberCount)
                    .Select(source.FoxRunTransport_GetMember).Single(m => m.Topic == topic);
                Received.Add(new Sample((int)member.ReadBoxed(), request.LogTimeNs, request.CaptureSequence));
                return FoxRunTransportPublishResult.Accepted();
            }

            public FoxRunTransportPublishResult Publish(in FoxRunTransportPublishRoute route)
                => throw new NotSupportedException();

            public FoxRunTransportSubscribeResult Subscribe(in FoxRunTransportSubscribeRoute route)
                => throw new NotSupportedException();

            void IDisposable.Dispose() { }
        }
    }
}
