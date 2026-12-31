using System;
using System.Buffers.Binary;
using System.Collections;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Google.Protobuf.WellKnownTypes;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.Camera;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity2Foxglove.Ros2Bridge;
using Unity2Foxglove.Ros2Bridge.Protocol;
using Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Unity2Foxglove.Tests.PlayMode
{
    [Category("DirectoryValidationMigration")]
    public sealed class ManagerOrdinaryBridgePublishTests
    {
        [UnityTest]
        public IEnumerator ManagerSendsFoxgloveProtobufMessageWhenBridgeProviderIsEnabled()
            => RunProtobufPublishAndVerify(resetStaticsBeforeEnable: false);

        [UnityTest]
        public IEnumerator BridgeProviderResetStaticsPreservesCodecRegistration()
            => RunProtobufPublishAndVerify(resetStaticsBeforeEnable: true);

        private static IEnumerator RunProtobufPublishAndVerify(bool resetStaticsBeforeEnable)
        {
            const string topic = "/u2f_test/manager_protobuf_log";
            const ulong timeNs = 1_712_345_678_901_234_567;
            var log = new Foxglove.Log
            {
                Timestamp = Timestamp.FromDateTimeOffset(DateTimeOffset.FromUnixTimeSeconds(1712345678)),
                Level = Foxglove.Log.Types.Level.Info,
                Message = resetStaticsBeforeEnable ? "after-reset-statics" : "registered-on-enable",
                Name = "playmode-test"
            };
            var expectedPayload = Ros2CdrSerializerRegistry.Serialize("foxglove_msgs/msg/Log", log);
            var request = new TerunOrdinaryPayloadRequest(
                "manager-protobuf-log",
                topic,
                "foxglove.Log",
                log,
                timeNs,
                9,
                TerunDeliveryPolicy.ProviderDefault);
            var receiver = new TcpListener(IPAddress.Loopback, 0);
            var host = new GameObject(nameof(ManagerOrdinaryBridgePublishTests));
            host.SetActive(false);
            Task<(U2R2Message Message, byte[] Payload)> received = null;

            try
            {
                if (resetStaticsBeforeEnable)
                {
                    var reset = typeof(Ros2BridgeTransportProvider).GetMethod(
                        "ResetStatics",
                        BindingFlags.Static | BindingFlags.NonPublic);
                    Assert.That(reset, Is.Not.Null);
                    reset.Invoke(null, null);
                }

                receiver.Start(1);
                received = ReceiveBridgePublish(receiver);

                var manager = host.AddComponent<FoxgloveManager>();
                var provider = host.AddComponent<Ros2BridgeTransportProvider>();
                SetTransportConfiguration(manager, "_startOnEnable", false);
                SetTransportConfiguration(provider, "_port", ((IPEndPoint)receiver.LocalEndpoint).Port);
                manager.ConfigureTerunTransports(
                    new[] { provider.Id.Value },
                    subscriptionsEnabled: false,
                    subscribeTransportId: null);
                host.SetActive(true);

                var deadline = Time.realtimeSinceStartupAsDouble + 15;
                TerunOrdinaryTransportFanoutResult published = default;
                while (!published.AnyAccepted && !received.IsCompleted && Time.realtimeSinceStartupAsDouble < deadline)
                {
                    published = manager.PublishOrdinaryTransports(in request);
                    yield return null;
                }

                if (received.IsFaulted)
                    received.GetAwaiter().GetResult();
                Assert.That(published.Matched, Is.EqualTo(1));
                Assert.That(published.Accepted, Is.EqualTo(1));

                while (!received.IsCompleted && Time.realtimeSinceStartupAsDouble < deadline)
                    yield return null;
                Assert.That(received.IsCompleted, Is.True, provider.GetStatsSnapshot().LastError);
                var publication = received.GetAwaiter().GetResult();
                Assert.That(publication.Message.Topic, Is.EqualTo(topic));
                Assert.That(publication.Message.SchemaName, Is.EqualTo("foxglove_msgs/msg/Log"));
                Assert.That(publication.Message.LogTimeNs, Is.EqualTo(timeNs));
                Assert.That(publication.Payload, Is.EqualTo(expectedPayload));
            }
            finally
            {
                host.SetActive(false);
                Object.Destroy(host);
                receiver.Stop();
                if (received != null && !received.IsCompletedSuccessfully)
                    _ = received.ContinueWith(task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
            }
        }

        [UnityTest]
        public IEnumerator ManagerSendsNeutralCameraFrameToTheSelectedBridge()
        {
            const string topic = "/u2f_test/manager_camera";
            const ulong timeNs = 1_712_345_678_901_234_567;
            var bytes = new byte[] { 0xff, 0xd8, 0x11, 0xff, 0xd9 };
            var frame = new SensorCompressedImageFrame(timeNs, "manager_camera", bytes, "jpeg");
            var request = new TerunOrdinaryPayloadRequest("manager-camera", topic,
                typeof(SensorCompressedImageFrame).FullName, frame, timeNs, 7, TerunDeliveryPolicy.ProviderDefault);
            var receiver = new TcpListener(IPAddress.Loopback, 0);
            var host = new GameObject(nameof(ManagerOrdinaryBridgePublishTests));
            host.SetActive(false);
            Task<(U2R2Message Message, byte[] Payload)> received = null;

            try
            {
                receiver.Start(1);
                received = ReceiveBridgePublish(receiver);

                var manager = host.AddComponent<FoxgloveManager>();
                var provider = host.AddComponent<Ros2BridgeTransportProvider>();
                SetTransportConfiguration(manager, "_startOnEnable", false);
                SetTransportConfiguration(provider, "_port", ((IPEndPoint)receiver.LocalEndpoint).Port);

                var references = typeof(FoxgloveManager).Assembly.GetReferencedAssemblies();
                var providerAssembly = typeof(Ros2BridgeTransportProvider).Assembly.GetName().Name;
                Assert.That(references.Select(reference => reference.Name), Has.None.EqualTo(providerAssembly));
                Assert.That(manager.PublishOrdinaryTransports(in request).Matched, Is.Zero);
                manager.ConfigureTerunTransports(new[] { provider.Id.Value },
                    subscriptionsEnabled: false, subscribeTransportId: null);
                host.SetActive(true);

                var deadline = Time.realtimeSinceStartupAsDouble + 15;
                TerunOrdinaryTransportFanoutResult published = default;
                while (!published.AnyAccepted && !received.IsCompleted && Time.realtimeSinceStartupAsDouble < deadline)
                {
                    published = manager.PublishOrdinaryTransports(in request);
                    yield return null;
                }

                if (received.IsFaulted)
                    received.GetAwaiter().GetResult();
                Assert.That(manager.IsRunning, Is.False, "The WebSocket server must remain stopped.");
                Assert.That(manager.ActiveTerunTransportSession?.PublishTransportIds, Is.EqualTo(new[] { provider.Id }));
                Assert.That(published.Matched, Is.EqualTo(1));
                Assert.That(published.Accepted, Is.EqualTo(1));

                while (!received.IsCompleted && Time.realtimeSinceStartupAsDouble < deadline)
                    yield return null;
                Assert.That(received.IsCompleted, Is.True, provider.GetStatsSnapshot().LastError);
                var publication = received.GetAwaiter().GetResult();
                Assert.That(publication.Message.Topic, Is.EqualTo(topic));
                Assert.That(publication.Message.SchemaName, Is.EqualTo("sensor_msgs/msg/CompressedImage"));
                Assert.That(publication.Message.LogTimeNs, Is.EqualTo(timeNs));
                var payload = new Ros2CdrReader(publication.Payload);
                Assert.That(payload.ReadInt32(), Is.EqualTo(1712345678));
                Assert.That(payload.ReadUInt32(), Is.EqualTo(901234567));
                Assert.That(payload.ReadString(), Is.EqualTo("manager_camera"));
                Assert.That(payload.ReadString(), Is.EqualTo("jpeg"));
                Assert.That(payload.ReadByteArray(), Is.EqualTo(bytes));
                Assert.That(payload.RemainingBytes, Is.Zero);

                manager.enabled = false;
                Assert.That(manager.PublishOrdinaryTransports(in request).Matched, Is.Zero);
            }
            finally
            {
                host.SetActive(false);
                Object.Destroy(host);
                receiver.Stop();
                if (received != null && !received.IsCompletedSuccessfully)
                    _ = received.ContinueWith(task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
            }
        }

        [UnityTest]
        public IEnumerator BridgeRefusesRoutesThatAreNotRos2Cdr()
        {
            var host = new GameObject(nameof(ManagerOrdinaryBridgePublishTests));
            host.SetActive(false);
            try
            {
                var manager = host.AddComponent<FoxgloveManager>();
                var provider = host.AddComponent<Ros2BridgeTransportProvider>();
                SetTransportConfiguration(manager, "_startOnEnable", false);
                SetTransportConfiguration(provider, "_port", 1);
                manager.ConfigureTerunTransports(new[] { provider.Id.Value },
                    subscriptionsEnabled: false, subscribeTransportId: null);
                host.SetActive(true);
                yield return null;
                Assert.That(manager.ActiveTerunTransportSession.TryGetPublishTransport(provider.Id, out var session), Is.True);
                Assert.That(new[] { typeof(PackedPointCloudFrame), typeof(SensorCompressedImageFrame), typeof(string) }
                    .Select(((ITerunOrdinaryValueSession)session).HasOrdinaryDemand), Is.EqualTo(new[] { true, true, false }));
                var text = new TerunOrdinaryPayloadRequest("text", "/u2f_test/text", typeof(string).FullName, "text", 1, 1,
                    TerunDeliveryPolicy.ProviderDefault);
                Assert.That(manager.PublishOrdinaryTransports(in text).Rejected, Is.EqualTo(1));

                TerunTransportPublishResult Publish(string schema, string encoding, string schemaEncoding)
                {
                    var route = new TerunTransportPublishRoute("route", "/u2f_test/route", schema,
                        new byte[] { 0, 1, 0, 0, 1 }, 1, 1, TerunDeliveryPolicy.ProviderDefault, encoding, schemaEncoding);
                    return session.Publish(in route);
                }

                const string image = "sensor_msgs/msg/CompressedImage";
                foreach (var (result, reason) in new[]
                         {
                             (Publish(image, "json", "ros2msg"), "'cdr' payloads"),
                             (Publish(" ", "cdr", "ros2msg"), "canonical schema name"),
                             (Publish(image, "cdr", "protobuf"), "'ros2msg'")
                         })
                {
                    Assert.That(result.State, Is.EqualTo(TerunTransportRouteResultState.Rejected));
                    Assert.That(result.Reason, Does.Contain(reason));
                }

                host.SetActive(false);
                Assert.That(Publish(image, "cdr", "ros2msg").State, Is.EqualTo(TerunTransportRouteResultState.Unavailable));
            }
            finally
            {
                host.SetActive(false);
                Object.Destroy(host);
            }
        }

        public enum ContentSource
        {
            Value,
            Payload,
            PayloadOfMappedMessage,
            PayloadOfRejectedMessage
        }

        [UnityTest]
        public IEnumerator PublishedContentDoesNotFollowLaterChangesOfItsSource([Values] ContentSource contentSource)
        {
            var fields = new[] { new PointCloudPackedField("x", 0, PointCloudPackedNumericType.Float32) };
            var points = Enumerable.Range(1, 32).Select(value => (byte)value).ToArray();
            var expected = Ros2CdrSensorPointCloud2Builder.Serialize(7, "source", 1, 8, fields, 4, points, true);
            var source = contentSource == ContentSource.Value ? points : expected.ToArray();
            var receiver = new TcpListener(IPAddress.Loopback, 0);
            var host = new GameObject(nameof(ManagerOrdinaryBridgePublishTests));
            host.SetActive(false);
            var sourceChanged = new TaskCompletionSource<bool>();

            try
            {
                receiver.Start(1);
                var received = ReceiveBridgePublish(receiver, sourceChanged.Task);
                var manager = host.AddComponent<FoxgloveManager>();
                var provider = host.AddComponent<Ros2BridgeTransportProvider>();
                SetTransportConfiguration(manager, "_startOnEnable", false);
                SetTransportConfiguration(provider, "_port", ((IPEndPoint)receiver.LocalEndpoint).Port);
                manager.ConfigureTerunTransports(new[] { provider.Id.Value },
                    subscriptionsEnabled: false, subscribeTransportId: null);
                host.SetActive(true);

                var deadline = Time.realtimeSinceStartupAsDouble + 15;
                while (!Publish(manager, provider.Id) && Time.realtimeSinceStartupAsDouble < deadline)
                    yield return null;
                Array.Clear(source, 0, source.Length);
                sourceChanged.SetResult(true);

                while (!received.IsCompleted && Time.realtimeSinceStartupAsDouble < deadline)
                    yield return null;
                Assert.That(received.IsCompleted, Is.True, provider.GetStatsSnapshot().LastError);
                Assert.That(received.GetAwaiter().GetResult().Payload, Is.EqualTo(expected));
            }
            finally
            {
                sourceChanged.TrySetResult(true);
                host.SetActive(false);
                Object.Destroy(host);
                receiver.Stop();
            }

            bool Publish(FoxgloveManager manager, TerunTransportId id)
            {
                const string topic = "/u2f_test/source";
                var frame = new PackedPointCloudFrame(7, "source", 1, 8, fields, 4, points, true);
                var request = new TerunOrdinaryPayloadRequest("source", topic,
                    typeof(PackedPointCloudFrame).FullName, frame, 7, 1, TerunDeliveryPolicy.ProviderDefault);
                if (contentSource == ContentSource.Value)
                    return manager.PublishOrdinaryTransports(in request).AnyAccepted;

                if (manager.ActiveTerunTransportSession is not { } active
                    || !active.TryGetPublishTransport(id, out var session))
                {
                    return false;
                }
                if (contentSource != ContentSource.Payload)
                {
                    Assert.That(((ITerunOrdinaryPayloadMapper)session).TryMap(in request, out var mapped, out var reason),
                        Is.True, reason);
                    Assert.That(MemoryMarshal.TryGetArray(mapped.Payload, out var buffer), Is.True);
                    source = buffer.Array;
                    if (contentSource == ContentSource.PayloadOfRejectedMessage)
                        Assert.That(PublishAs("json", mapped.Payload), Is.EqualTo(TerunTransportRouteResultState.Rejected));
                    return PublishAs("cdr", mapped.Payload) == TerunTransportRouteResultState.Accepted;
                }
                return PublishAs("cdr", source) == TerunTransportRouteResultState.Accepted;

                TerunTransportRouteResultState PublishAs(string encoding, ReadOnlyMemory<byte> payload)
                {
                    var route = new TerunTransportPublishRoute("source", topic, "sensor_msgs/msg/PointCloud2",
                        payload, 7, 1, TerunDeliveryPolicy.ProviderDefault, encoding);
                    return session.Publish(in route).State;
                }
            }
        }

        public enum LargeCloud
        {
            First,
            WhileTheQueueIsFull,
            WhileThePublisherIsRefused,
            WithAnInvalidField
        }

        [UnityTest]
        public IEnumerator OnlyTheFirstLargeCloudsNeedNewBuffers([Values] LargeCloud cloud)
        {
            const int size = 2 * 1024 * 1024 - 64 * 1024;
            var isRefused = cloud == LargeCloud.WhileThePublisherIsRefused;
            var isInvalid = cloud == LargeCloud.WithAnInvalidField;
            var fields = new[] { new PointCloudPackedField("x", 0, PointCloudPackedNumericType.Float32) };
            var receiver = new TcpListener(IPAddress.Loopback, 0);
            var host = new GameObject(nameof(ManagerOrdinaryBridgePublishTests));
            host.SetActive(false);
            var measured = new TaskCompletionSource<bool>();

            try
            {
                receiver.Start(1);
                var received = ReceiveBridgePublish(receiver, measured.Task, isRefused);
                var manager = host.AddComponent<FoxgloveManager>();
                var provider = host.AddComponent<Ros2BridgeTransportProvider>();
                SetTransportConfiguration(manager, "_startOnEnable", false);
                SetTransportConfiguration(provider, "_port", ((IPEndPoint)receiver.LocalEndpoint).Port);
                manager.ConfigureTerunTransports(new[] { provider.Id.Value },
                    subscriptionsEnabled: false, subscribeTransportId: null);
                host.SetActive(true);

                var deadline = Time.realtimeSinceStartupAsDouble + 15;
                while (Publish(new byte[4]) == 0 && Time.realtimeSinceStartupAsDouble < deadline)
                    yield return null;
                while (isRefused && Publish(new byte[4]) != 0 && Time.realtimeSinceStartupAsDouble < deadline)
                    yield return null;
                var points = new byte[size];
                if (isInvalid)
                    fields = new PointCloudPackedField[] { null };
                for (var earlier = 0; earlier < 20 && cloud != LargeCloud.First; earlier++)
                    Publish(points);
                yield return null;

                using var allocated = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 4);
                Assert.That(Publish(points), Is.EqualTo(isRefused || isInvalid ? 0 : 1));
                for (var frame = 0; frame < 3; frame++)
                    yield return null;
                Assert.That(allocated.ToArray().Max(sample => sample.Value),
                    cloud == LargeCloud.First ? Is.InRange(size, size * 3 / 2) : Is.LessThan(size / 2));

                measured.SetResult(true);
                while (!received.IsCompleted && Time.realtimeSinceStartupAsDouble < deadline)
                    yield return null;
                Assert.That(received.IsCompletedSuccessfully, Is.True, provider.GetStatsSnapshot().LastError);

                int Publish(byte[] data)
                {
                    var frame = new PackedPointCloudFrame(7, "cloud", 1, (uint)data.Length / 4, fields, 4, data, true);
                    var request = new TerunOrdinaryPayloadRequest("cloud", "/u2f_test/cloud",
                        typeof(PackedPointCloudFrame).FullName, frame, 7, 1, TerunDeliveryPolicy.ProviderDefault);
                    return manager.PublishOrdinaryTransports(in request).Accepted;
                }
            }
            finally
            {
                measured.TrySetResult(true);
                host.SetActive(false);
                Object.Destroy(host);
                receiver.Stop();
            }
        }

        private static void SetTransportConfiguration(object target, string fieldName, object value)
        {
            var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, fieldName);
            field.SetValue(target, value);
        }

        private static async Task<(U2R2Message Message, byte[] Payload)> ReceiveBridgePublish(
            TcpListener listener,
            Task beforePublisherIsReady = null,
            bool refusesPublisher = false)
        {
            using var client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
            client.ReceiveTimeout = 12000;
            client.SendTimeout = 12000;
            using var stream = client.GetStream();

            var helloFrame = ReadBridgeFrame(stream);
            var hello = U2R2ProtocolCodec.ParseV2(helloFrame);
            Assert.That(hello.Operation, Is.EqualTo(U2R2Operation.Hello));
            var acknowledgement = new JObject
            {
                ["protocolVersion"] = 2,
                ["op"] = "hello_ack",
                ["requestId"] = hello.RequestId,
                ["connectionGeneration"] = 1,
                ["sessionId"] = "u2f-manager-contract",
                ["status"] = "ok",
                ["capabilities"] = helloFrame.Header["capabilities"].DeepClone()
            };
            WriteBridgeReply(stream, acknowledgement);

            var preparation = U2R2ProtocolCodec.ParseV2(ReadBridgeFrame(stream));
            Assert.That(preparation.Operation, Is.EqualTo(U2R2Operation.PreparePublisher));
            var ready = BridgeSuccess(preparation, "publisher_ready");
            if (refusesPublisher)
            {
                RefusePublisher(ready);
                WriteBridgeReply(stream, ready);
            }
            if (beforePublisherIsReady != null)
                await beforePublisherIsReady.ConfigureAwait(false);
            if (refusesPublisher)
                return default;
            WriteBridgeReply(stream, ready);

            var publishFrame = ReadBridgeFrame(stream);
            var publish = U2R2ProtocolCodec.ParseV2(publishFrame);
            Assert.That(publish.Operation, Is.EqualTo(U2R2Operation.Publish));
            var response = BridgeSuccess(publish, "publish_result");
            response["messageId"] = publish.MessageId;
            WriteBridgeReply(stream, response);
            return (publish, publishFrame.Payload.ToArray());
        }

        internal static JObject BridgeSuccess(U2R2Message request, string operation)
            => new JObject
            {
                ["protocolVersion"] = 2,
                ["op"] = operation,
                ["requestId"] = request.RequestId,
                ["connectionGeneration"] = request.ConnectionGeneration,
                ["sessionId"] = request.SessionId,
                ["status"] = "ok"
            };

        internal static void RefusePublisher(JObject reply)
        {
            reply["status"] = "error";
            reply["errorCode"] = "publisher_unavailable";
            reply["message"] = "The topic is not allowed.";
            reply["terminal"] = false;
        }

        internal static void WriteBridgeReply(Stream stream, JObject header)
        {
            var bytes = U2R2ProtocolCodec.EncodeFrame(header, Array.Empty<byte>());
            stream.Write(bytes, 0, bytes.Length);
        }

        internal static U2R2Frame ReadBridgeFrame(Stream stream)
        {
            var fixedHeader = new byte[16];
            ReadBridgeBytes(stream, fixedHeader, 0);
            var headerSize = BinaryPrimitives.ReadUInt32LittleEndian(fixedHeader.AsSpan(8, 4));
            var payloadSize = BinaryPrimitives.ReadUInt32LittleEndian(fixedHeader.AsSpan(12, 4));
            Assert.That((long)headerSize + payloadSize, Is.InRange(1, 4 * 1024 * 1024));
            var frame = new byte[fixedHeader.Length + (int)headerSize + (int)payloadSize];
            fixedHeader.CopyTo(frame, 0);
            ReadBridgeBytes(stream, frame, fixedHeader.Length);
            return U2R2ProtocolCodec.DecodeFrame(frame);
        }

        private static void ReadBridgeBytes(Stream stream, byte[] buffer, int offset)
        {
            while (offset < buffer.Length)
            {
                var read = stream.Read(buffer, offset, buffer.Length - offset);
                if (read == 0)
                    throw new EndOfStreamException("Bridge closed the connection during the test frame.");
                offset += read;
            }
        }
    }
}
