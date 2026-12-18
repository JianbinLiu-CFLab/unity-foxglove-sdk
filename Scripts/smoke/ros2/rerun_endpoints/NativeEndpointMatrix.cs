// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.Camera;
using Unity2Foxglove.Ros2ForUnity.Native;
using UnityEngine;
using UnityEngine.TestTools;

namespace Unity.FoxgloveSDK.Rerun.PlayModeTests
{
    public sealed class NativeEndpointMatrix
    {
        [UnityTest] public IEnumerator NativeAlone() => CheckDelivery("native");
        [UnityTest] public IEnumerator WithWebSocket() => CheckDelivery("ws");
        [UnityTest] public IEnumerator WithoutWebSocket() => CheckDelivery("hero");
        [UnityTest] public IEnumerator AllOutputs() => CheckDelivery("all");
        [UnityTest] public IEnumerator RetireWebSocket() => CheckDelivery("stop-web");
        [UnityTest] public IEnumerator RetireRerun() => CheckDelivery("stop-rr");
        [UnityTest] public IEnumerator BusyPort() => CheckDelivery("busy");
        [UnityTest] public IEnumerator LostWebSocket() => CheckDelivery("lost");
        [UnityTest] public IEnumerator ViewerRestart() => CheckDelivery("disconnect");
        [UnityTest] public IEnumerator BlockedDisk() => CheckDelivery("stalled");
        [UnityTest] public IEnumerator InvalidFile() => CheckDelivery("invalid");

        private static IEnumerator CheckDelivery(string variant)
        {
            var target = Path.Combine(Environment.GetEnvironmentVariable("MATRIX_DESTINATION"), variant);
            Directory.CreateDirectory(target);
            var web = variant != "native" && variant != "hero";
            var record = variant != "native" && variant != "ws";
            var topic = "/probe_" + Guid.NewGuid().ToString("N") + "/image/compressed";
            var host = new GameObject("Native endpoint matrix");
            var rig = new GameObject("Camera");
            host.SetActive(false);
            rig.SetActive(false);
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.ExclusiveAddressUse = true;
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var dual = variant == "stalled" || variant == "disconnect";
            System.Diagnostics.Process child = null;
            PausedWrite paused = null;
            int receiverPort = 0;
            var sent = new List<SensorCompressedImageFrame>();
            var received = new List<SensorCompressedImageFrame>();
            try
            {
                var native = host.AddComponent<FoxRunRos2TransportProvider>();
                var rerun = record ? host.AddComponent<RerunTransportProvider>() : null;
                var manager = host.AddComponent<FoxgloveManager>();
                var bridge = host.AddComponent<Ros2ForUnityCompressedImageInboundBridge>();
                bridge.Topic = topic;
                bridge.FrameReceived += frame => received.Add(CopyOf(frame));
                var router = host.AddComponent<Ros2ForUnityIngressRouter>();
                var ids = new List<string> { native.Id.Value };
                if (web) ids.Add(FoxgloveWebSocketTransport.Id);
                if (record)
                {
                    var path = Path.Combine(target, "capture.rrd");
                    if (variant == "invalid")
                    {
                        path = Path.Combine(target, "parent-file");
                        File.WriteAllText(path, "regular file");
                        path = Path.Combine(path, "not-a-directory.rrd");
                    }
                    if (dual)
                    {
                        var probe = new TcpListener(IPAddress.Loopback, 0);
                        probe.Start();
                        receiverPort = ((IPEndPoint)probe.LocalEndpoint).Port;
                        probe.Stop();
                        rerun.ConfigureOutput(Unity.RerunSDK.Core.RerunOutputMode.FileAndLive, "dds-matrix", path,
                            $"rerun+http://127.0.0.1:{receiverPort}/proxy", shutdownTimeoutMilliseconds: 5000);
                    }
                    else rerun.ConfigureFileOnly("dds-matrix", path, 128, 8, 5000);
                    ids.Add(rerun.Id.Value);
                }
                manager.ConfigureFoxRunTransports(ids, false, null);
                AssignSensor(manager, "_startOnEnable", false);
                AssignSensor(manager, "_host", "127.0.0.1");
                AssignSensor(manager, "_port", port);
                AssignSensor(manager, "_foxgloveOutputEnabled", web);
                AssignSensor(manager, "_enableRecording", web && variant != "busy");
                AssignSensor(manager, "_recordingDirectory", target);
                host.SetActive(true);
                yield return null;
                if (variant == "busy")
                    Assert.That(Assert.Catch(() => manager.StartServer()).GetBaseException(), Is.InstanceOf<SocketException>());
                else
                {
                    listener.Stop();
                    manager.StartServer();
                }
                yield return null;
                var snapshot = manager.ActiveFoxRunTransportSession;
                Assert.That(snapshot, Is.Not.Null, manager.LastFoxRunTransportSessionCaptureError.ToString());
                Assert.That(snapshot.TryGetPublishTransport(native.Id, out var nativeBefore), Is.True);
                Assert.That(manager.IsRunning, Is.EqualTo(web && variant != "busy"));
                IRerunProviderDiagnosticsSource diag = null;
                IFoxRunTransportSession writer = null;
                if (record)
                {
                    Assert.That(snapshot.TryGetPublishTransport(rerun.Id, out writer), Is.True);
                    diag = (IRerunProviderDiagnosticsSource)writer;
                    if (variant == "invalid")
                    {
                        Assert.That(diag.OutputDiagnostics.File.IsFaulted);
                        Assert.That(diag.OutputDiagnostics.LastError, Is.Not.Empty);
                    }
                }
                if (!web)
                {
                    listener = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
                    listener.Start();
                    listener.Stop();
                }
                var camera = rig.AddComponent<Camera>();
                camera.enabled = false;
                var image = rig.AddComponent<FoxgloveCameraPublisher>();
                AssignSensor(image, "_manager", manager);
                AssignSensor(image, "_topic", topic);
                AssignSensor(image, "_publishOnEnable", false);
                AssignSensor(image, "_encodingOverride", PublisherEncodingOverride.Protobuf);
                AssignSensor(image, "_publishRateSource", PublisherRateSource.OverrideLocal);
                AssignSensor(image, "_publishRateHz", 1000f);
                AssignSensor(image, "_width", 64);
                AssignSensor(image, "_height", 48);
                AssignSensor(image, "_useAsyncJpeg", false);
                AssignSensor(image, "_mainLoopCaptureCooldownThresholdMs", 0f);
                AssignSensor(image, "_frameId", "eye");
                image.SensorCompressedImageReady += frame => sent.Add(CopyOf(frame));
                rig.SetActive(true);
                if (dual)
                {
                    yield return WaitForRenderCooldown(image);
                    PublishCamera(image);
                    child = Receiver("receiver0", target, receiverPort);
                    yield return Until(() => diag.OutputDiagnostics.Live.SentStoreInfoCount > 0, "No StoreInfo");
                }
                Assert.That(image.SensorCameraImageTopic, Is.EqualTo(topic));
                if (web && variant != "busy")
                {
                    Assert.That(manager.TryPrepareSchemaPublish(
                        topic, "foxglove.CompressedImage", "protobuf", out _, requireDemand: false));
                    var socket = Path.Combine(target, "socket.txt");
                    File.WriteAllLines(socket + ".tmp", new[] { port.ToString(), topic });
                    File.Move(socket + ".tmp", socket);
                    yield return Until(() => File.Exists(Path.Combine(target, "subscribed")), "No WebSocket subscription");
                }
                yield return new WaitForSecondsRealtime(1.25f);
                for (var i = 0; i < 24 && received.Count == 0; i++)
                {
                    PublishCamera(image);
                    yield return new WaitForSecondsRealtime(.35f);
                }
                Assert.That(received.Count, Is.Positive, "No DDS delivery after discovery, sent " + sent.Count);
                yield return new WaitForSecondsRealtime(.6f);
                if (web && variant != "busy")
                    yield return Until(() => File.Exists(Path.Combine(target, sent.Last().UnixNs + ".proto")),
                        "No initial WebSocket image");
                if (variant == "stop-web") manager.StopServer();
                if (variant == "stop-rr")
                {
                    Assert.That(snapshot.TryGetPublishTransport(rerun.Id, out var retiring), Is.True);
                    retiring.Dispose();
                }
                if (variant == "lost")
                {
                    var runtime = InspectField(manager, "_runtime");
                    ((Unity.FoxgloveSDK.Transport.IFoxgloveTransport)InspectField(runtime, "_transport")).Stop();
                    Assert.That(manager.IsRunning, Is.False);
                }
                if (variant == "disconnect")
                {
                    yield return Until(() => diag.OutputDiagnostics.Live.SentDataCount >= 2, "Before crash");
                    var stores = diag.OutputDiagnostics.Live.SentStoreInfoCount;
                    RetireReceiver(child);
                    child = null;
                    yield return WaitForRenderCooldown(image);
                    PublishCamera(image);
                    yield return new WaitForSecondsRealtime(.35f);
                    child = Receiver("receiver1", target, receiverPort);
                    yield return Until(() => diag.OutputDiagnostics.Live.SentStoreInfoCount > stores,
                        "No reconnect");
                }
                if (variant == "stalled")
                {
                    yield return WaitForRenderCooldown(image);
                    yield return Until(() => diag.OutputDiagnostics.File.Written == diag.OutputDiagnostics.File.Queued,
                        "Waiting for previous frames");
                    var sink = InspectField(InspectField(writer, "_output"), "_backend");
                    var rrd = InspectField(sink, "_writer");
                    paused = new PausedWrite((Stream)InspectField(rrd, "_stream"));
                    AssignSensor(rrd, "_stream", paused);
                    PublishCamera(image);
                    yield return Until(() => paused.Entered.IsSet, "Disk injection did not execute");
                    yield return new WaitForSecondsRealtime(2.1f);
                    Assert.That(diag.OutputDiagnostics.File.QueueDepth, Is.Positive);
                }
                yield return WaitForRenderCooldown(image);
                var previousLive = dual ? diag.OutputDiagnostics.Live.SentDataCount : 0;
                var beforeDDS = received.Count;
                var beforeCapture = sent.Count;
                PublishCamera(image);
                for (var i = 0; i < 60 && received.Count == beforeDDS; i++)
                    yield return new WaitForSecondsRealtime(.1f);
                yield return new WaitForSecondsRealtime(.6f);
                Assert.That(sent.Count, Is.EqualTo(beforeCapture + 1));
                Assert.That(received.Count, Is.EqualTo(beforeDDS + 1));
                var original = sent.Last();
                var actual = received.Last();
                Assert.That(original.UnixNs, Is.Positive);
                Assert.That(actual.UnixNs, Is.EqualTo(original.UnixNs));
                Assert.That(actual.Topic, Is.EqualTo(topic));
                Assert.That(actual.FrameId, Is.EqualTo("eye"));
                Assert.That(original.Data.Length, Is.GreaterThan(100));
                Assert.That(actual.Data, Is.EqualTo(original.Data));
                Assert.That(manager.IsRunning, Is.EqualTo(web && variant != "busy" && variant != "stop-web" && variant != "lost"));
                Assert.That(manager.ActiveFoxRunTransportSession, Is.SameAs(snapshot));
                Assert.That(snapshot.TryGetPublishTransport(native.Id, out var nativeAfter), Is.True);
                Assert.That(nativeAfter, Is.SameAs(nativeBefore));
                if (manager.IsRunning)
                    yield return Until(() => File.Exists(Path.Combine(target, actual.UnixNs + ".proto")),
                        "WebSocket data stopped");
                var stored = record && variant != "invalid" && variant != "stop-rr";
                Assert.That(router.LastResult.Accepted, Is.EqualTo(stored ? 1 : 0), router.LastError);
                if (variant == "disconnect")
                {
                    Assert.That(diag.OutputDiagnostics.Live.SentStoreInfoCount, Is.GreaterThan(1));
                }
                if (dual)
                {
                    yield return Until(() => diag.OutputDiagnostics.Live.SentDataCount >= previousLive + 2, "No live data");
                    if (paused != null)
                    {
                        Assert.That(paused.Allow.IsSet, Is.False);
                        Assert.That(diag.OutputDiagnostics.File.QueueDepth, Is.GreaterThanOrEqualTo(3));
                        paused.Allow.Set();
                    }
                    yield return Until(() => diag.OutputDiagnostics.File.Written == diag.OutputDiagnostics.File.Queued,
                        "Disk did not drain");
                    yield return new WaitForSecondsRealtime(.5f);
                }
                rig.SetActive(false);
                host.SetActive(false);
                if (dual)
                {
                    var final = diag.OutputDiagnostics;
                    Assert.That(final.File.Dropped, Is.Zero);
                    Assert.That(final.File.Faulted, Is.Zero);
                    Assert.That(final.File.Written, Is.EqualTo(1 + sent.Count + received.Count));
                    Assert.That(final.File.StopTimedOut || final.LiveStopTimedOut, Is.False);
                    Assert.That(final.Live.SentDataCount + final.LiveUnsent, Is.EqualTo(final.LiveAccepted));
                    Assert.That(final.LiveAccepted, Is.EqualTo(final.File.Written));
                    File.WriteAllText(Path.Combine(target, "sinks.txt"),
                        $"written={final.File.Written} live={final.Live.SentDataCount} unsent={final.LiveUnsent} stores={final.Live.SentStoreInfoCount}");
                }
                File.WriteAllBytes(Path.Combine(target, "target.jpg"), actual.Data);
                File.WriteAllLines(Path.Combine(target, "result.txt"), new[] { topic, original.UnixNs.ToString(),
                    sent.Count.ToString(), received.Count.ToString() });
                var files = Directory.GetFiles(target, "capture.*.rrd");
                Assert.That(files.Length, Is.EqualTo(record && variant != "invalid" ? 1 : 0));
                foreach (var file in files)
                {
                    using var handle = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None);
                    Assert.That(handle.Length, Is.Positive);
                }
            }
            finally
            {
                paused?.Allow.Set();
                listener.Stop();
                rig.SetActive(false);
                host.SetActive(false);
                RetireReceiver(child);
                UnityEngine.Object.Destroy(rig);
                UnityEngine.Object.Destroy(host);
            }
            yield return null;
        }

        private static System.Diagnostics.Process Receiver(string name, string root, int port)
        {
            var path = Path.Combine(root, name + ".rrd");
            var start = new System.Diagnostics.ProcessStartInfo(Environment.GetEnvironmentVariable("RERUN_CLI"))
            {
                UseShellExecute = false, CreateNoWindow = true,
                Arguments = $"--bind 127.0.0.1 --port {port} --threads 2 --save \"{path}\""
            };
            return System.Diagnostics.Process.Start(start);
        }

        private static void RetireReceiver(System.Diagnostics.Process child)
        {
            if (child == null) return;
            try
            {
                if (!child.HasExited)
                {
                    using var tree = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "taskkill.exe",
                        Arguments = $"/PID {child.Id} /T /F",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    });
                    tree.WaitForExit(5000);
                }
                Assert.That(child.WaitForExit(12000));
            }
            finally { child.Dispose(); }
        }

        private static object InspectField(object obj, string name)
            => obj.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(obj);

        private sealed class PausedWrite : Stream
        {
            private readonly Stream _destination;
            public readonly System.Threading.ManualResetEventSlim Entered = new System.Threading.ManualResetEventSlim();
            public readonly System.Threading.ManualResetEventSlim Allow = new System.Threading.ManualResetEventSlim();
            public PausedWrite(Stream destination) => _destination = destination;
            public override bool CanRead => false;
            public override bool CanWrite => true;
            public override bool CanSeek => false;
            public override long Length => _destination.Length;
            public override long Position { get => _destination.Position; set => throw new NotSupportedException(); }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override int Read(byte[] data, int index, int count) => throw new NotSupportedException();
            public override void SetLength(long size) => throw new NotSupportedException();
            public override void Flush() => _destination.Flush();
            public override void Write(byte[] data, int offset, int count)
            {
                Entered.Set();
                if (!Allow.Wait(20000)) throw new TimeoutException("Stall test did not release the stream.");
                _destination.Write(data, offset, count);
            }
        }

        private static IEnumerator Until(Func<bool> check, string name)
        {
            var end = Time.realtimeSinceStartup + 18f;
            while (!check() && Time.realtimeSinceStartup < end) yield return null;
            Assert.That(check(), name);
        }

        private static SensorCompressedImageFrame CopyOf(SensorCompressedImageFrame frame)
            => new SensorCompressedImageFrame(frame.UnixNs, frame.FrameId, (byte[])frame.Data.Clone(), frame.Format, frame.Topic);

        private static IEnumerator WaitForRenderCooldown(FoxgloveCameraPublisher camera)
        {
            var deadline = (double)InspectField(camera, "_pipelineCooldownUntilSeconds");
            return Until(() => Time.realtimeSinceStartupAsDouble >= deadline, "Camera render cooldown did not expire");
        }

        private static void PublishCamera(FoxgloveCameraPublisher camera)
        {
            AssignSensor(camera, "_publishOnEnable", true);
            try
            {
                typeof(FoxgloveCameraPublisher).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(camera, null);
            }
            finally
            {
                AssignSensor(camera, "_publishOnEnable", false);
            }
        }

        private static void AssignSensor(object obj, string name, object value)
        {
            for (var type = obj.GetType(); type != null; type = type.BaseType)
            {
                var field = type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
                if (field == null) continue;
                field.SetValue(obj, value);
                return;
            }
            throw new MissingFieldException(obj.GetType().Name, name);
        }
    }
}
