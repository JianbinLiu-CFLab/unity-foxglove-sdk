using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Transport;
using Unity2Foxglove.Ros2Bridge;
using Unity2Foxglove.Ros2Bridge.Protocol;
using Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Unity2Foxglove.Tests.PlayMode
{
    /// <summary>Publishes /clock from Unity game time and reads it as the sidecar does.</summary>
    [Category("BridgeClock")]
    public sealed class BridgeClockPublisherTests
    {
        private readonly List<GameObject> _objects = new List<GameObject>();
        private Sidecar _sidecar;
        private Action _cleanup;

        [SetUp]
        public void StartSidecar() => _sidecar = new Sidecar();

        [UnityTearDown]
        public IEnumerator StopSidecar()
        {
            _cleanup?.Invoke();
            _cleanup = null;
            Time.timeScale = 1f;
            foreach (var item in _objects)
                Object.Destroy(item);
            _objects.Clear();
            yield return null;
            _sidecar.Dispose();
        }

        [UnityTest]
        public IEnumerator ClockFollowsGameTimeAndRepeatsOncePerSecondWhileItIsStopped()
        {
            var manager = CreateManager(FoxgloveTimeSource.Simulation, _sidecar);
            var startNs = manager.NowNs;
            AddClockPublisher();
            yield return WaitForMessages(20);
            var running = _sidecar.Drain();
            Assert.That(running, Is.Ordered);
            Assert.That(running, Is.Unique);
            Assert.That(running[0], Is.InRange(startNs, manager.NowNs));
            Assert.That(_sidecar.Prepared, Is.EqualTo(new[] { "publish,clock /clock rosgraph_msgs/msg/Clock" }));

            Time.timeScale = 0f;
            yield return null;
            var stoppedNs = manager.NowNs;
            yield return WaitUntil(() => _sidecar.Received.LastOrDefault() == stoppedNs, "/clock did not send the last time.");
            _sidecar.Drain();
            // Three repeats need at least two full intervals. A slow frame can only make them later.
            var stoppedAt = Time.realtimeSinceStartupAsDouble;
            yield return WaitForMessages(3);
            Assert.That(Time.realtimeSinceStartupAsDouble - stoppedAt, Is.GreaterThan(1.9d));
            Assert.That(_sidecar.Drain(), Is.All.EqualTo(stoppedNs));

            Time.timeScale = 1f;
            yield return WaitForMessages(10);
            Assert.That(_sidecar.Drain().Last(), Is.GreaterThan(stoppedNs));
        }

        [UnityTest]
        public IEnumerator ClockUsesTheMainConnectionOfASidecarWithoutClockSessions()
        {
            _sidecar.KnowsClockSessions = false;
            LogAssert.Expect(LogType.Warning, new Regex("Build the sidecar again"));
            CreateManager(FoxgloveTimeSource.Simulation, _sidecar);
            AddClockPublisher();
            yield return WaitForMessages(20);
            Assert.That(_sidecar.Drain(), Is.Ordered);
            Assert.That(_sidecar.Prepared, Is.EqualTo(new[] { "publish,subscribe /clock rosgraph_msgs/msg/Clock" }));
        }

        [UnityTest]
        public IEnumerator AnotherTransportContinuesTheClockWhileTheSidecarIsGone()
        {
            var manager = CreateManager(FoxgloveTimeSource.Simulation, _sidecar);
            AddClockPublisher();
            yield return WaitForMessages(5);
            LogAssert.Expect(LogType.Warning, new Regex("Another Clock Publisher"));
            var other = AddOtherTransport(manager);
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.That(other.Published, Is.Empty);

            _sidecar.Stop();
            yield return WaitUntil(() => other.Published.Count > 5, "The other transport did not take over.");
            _sidecar.Drain();
            var restartNs = manager.NowNs;
            _sidecar.Start();
            yield return WaitUntil(() => _sidecar.Prepared.Length > 1, "The Bridge did not connect again.");
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.That(_sidecar.Drain(), Is.Empty, "Two transports sent /clock.");

            Object.Destroy(other.gameObject);
            yield return WaitForMessages(5);
            var afterRestart = _sidecar.Drain();
            Assert.That(afterRestart, Is.Ordered);
            Assert.That(afterRestart[0], Is.GreaterThan(restartNs), "The Bridge sent a time from before the restart.");
        }

        [UnityTest]
        public IEnumerator AnotherTransportContinuesTheClockAfterTheLastMessageOfAStoppedPublisher([Values] bool destroyed)
        {
            var manager = CreateManager(FoxgloveTimeSource.Simulation, _sidecar);
            var clock = AddClockPublisher();
            yield return WaitForMessages(5);
            _sidecar.AllowPublishResults.Reset();
            yield return WaitUntil(() => _sidecar.HoldsPublishResult, "The sidecar did not receive another message.");
            var held = _sidecar.Received.Last();
            // Every physics step queues a message.
            yield return new WaitForSeconds(0.3f);

            if (destroyed)
                Object.Destroy(clock.gameObject);
            else
                clock.enabled = false;
            yield return null;
            var other = AddOtherTransport(manager);
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.That(other.Published, Is.Empty, "The last message of the Bridge was still on its way.");

            _sidecar.AllowPublishResults.Set();
            yield return WaitUntil(() => other.Published.Count > 5, "The other transport did not take over.");
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.That(_sidecar.Received.Last(), Is.EqualTo(held), "The Bridge sent an old time after it had stopped.");
            Assert.That(other.Published[0], Is.GreaterThan(held));
            Assert.That(_sidecar.Prepared.Length, Is.EqualTo(1), "The connection was lost.");
        }

        [UnityTest]
        public IEnumerator ClockContinuesWithoutOldTimesAfterASidecarRestart()
        {
            var manager = CreateManager(FoxgloveTimeSource.Simulation, _sidecar);
            AddClockPublisher();
            yield return WaitForMessages(5);
            _sidecar.Stop();
            yield return WaitUntil(() => !Stats(manager).Connected, "The Bridge did not notice the lost sidecar.");
            _sidecar.Drain();
            yield return new WaitForSecondsRealtime(0.5f);

            var restartNs = manager.NowNs;
            _sidecar.Start();
            yield return WaitForMessages(5);
            var afterRestart = _sidecar.Drain();
            Assert.That(afterRestart, Is.Ordered);
            Assert.That(afterRestart[0], Is.GreaterThan(restartNs));
        }

        [UnityTest]
        public IEnumerator RefusedTopicWarnsAndLetsAnotherTransportPublish()
        {
            var refused = CountWarnings("Publishing /clock failed");
            _sidecar.RefusesPublishers = true;
            var manager = CreateManager(FoxgloveTimeSource.Simulation, _sidecar);
            AddClockPublisher();
            yield return WaitUntil(() => refused() == 1, "The refused topic gave no warning.");

            var other = AddOtherTransport(manager);
            yield return WaitUntil(() => other.Published.Count > 5, "The other transport did not take over.");
            Assert.That(_sidecar.Received, Is.Empty);
        }

        [UnityTest]
        public IEnumerator RefusedTopicIsPublishedAfterTheSidecarRestartsAndAllowsIt()
        {
            var refused = CountWarnings("Publishing /clock failed");
            _sidecar.RefusesPublishers = true;
            CreateManager(FoxgloveTimeSource.Simulation, _sidecar);
            AddClockPublisher();
            yield return WaitUntil(() => refused() == 1, "The refused topic gave no warning.");

            _sidecar.Stop();
            _sidecar.RefusesPublishers = false;
            _sidecar.Start();
            yield return WaitForMessages(5);
        }

        [UnityTest]
        public IEnumerator OnlyAManagerThatPublishesThroughTheBridgeWithGameTimeStartsTheClock()
        {
            var warnings = CountWarnings("/clock is not published");
            var system = CreateManager(FoxgloveTimeSource.System, _sidecar);
            var clock = AddClockPublisher();
            yield return WaitUntil(() => warnings() == 1, "System time gave no warning.");
            system.gameObject.SetActive(false);

            CreateManager(FoxgloveTimeSource.Simulation, _sidecar, FoxgloveWebSocketTransport.Id);
            yield return new WaitForSecondsRealtime(1f);
            Assert.That(warnings(), Is.EqualTo(1));
            Assert.That(_sidecar.Prepared, Is.Empty);
            Assert.That(clock.enabled, Is.True);
        }

        private FoxgloveManager CreateManager(FoxgloveTimeSource source, Sidecar sidecar,
            string publishTransport = Ros2BridgeTransportProvider.ProviderId)
        {
            var host = new GameObject("BridgeClockManager");
            _objects.Add(host);
            host.SetActive(false);
            var manager = host.AddComponent<FoxgloveManager>();
            Set(manager, "_startOnEnable", false);
            Set(manager, "_timeSource", source);
            var provider = host.AddComponent<Ros2BridgeTransportProvider>();
            Set(provider, "_port", sidecar.Port);
            Set(provider, "_reconnectIntervalMs", 100);
            Set(provider, "_sendTimeoutMs", 10000);
            manager.ConfigureFoxRunTransports(new[] { publishTransport },
                subscriptionsEnabled: false, subscribeTransportId: null);
            host.SetActive(true);
            return manager;
        }

        private Ros2BridgeClockPublisher AddClockPublisher()
        {
            var host = new GameObject("BridgeClock");
            _objects.Add(host);
            return host.AddComponent<Ros2BridgeClockPublisher>();
        }

        private OtherTransportClockPublisher AddOtherTransport(FoxgloveManager manager)
        {
            var host = new GameObject("OtherTransportClock");
            _objects.Add(host);
            var other = host.AddComponent<OtherTransportClockPublisher>();
            Set(other, "_manager", manager);
            return other;
        }

        private static Ros2BridgeStatsSnapshot Stats(FoxgloveManager manager)
            => manager.GetComponent<Ros2BridgeTransportProvider>().GetStatsSnapshot();

        private IEnumerator WaitForMessages(int count)
            => WaitUntil(() => _sidecar.Received.Count >= count, "The sidecar did not receive " + count + " messages.");

        private static IEnumerator WaitUntil(Func<bool> condition, string failure)
        {
            var deadline = Time.realtimeSinceStartupAsDouble + 15d;
            while (!condition() && Time.realtimeSinceStartupAsDouble < deadline)
                yield return null;
            Assert.That(condition(), Is.True, failure);
        }

        private Func<int> CountWarnings(string text)
        {
            var count = 0;
            void OnLog(string message, string stackTrace, LogType type)
            {
                if (type == LogType.Warning && message.Contains(text))
                    count++;
            }
            Application.logMessageReceived += OnLog;
            _cleanup += () => Application.logMessageReceived -= OnLog;
            return () => count;
        }

        private static void Set(MonoBehaviour component, string field, object value)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = component.GetType();
            while (type.GetField(field, flags) == null)
                type = type.BaseType;
            type.GetField(field, flags).SetValue(component, value);
        }

        /// <summary>Accepts the connections of Unity and records the /clock messages.</summary>
        private sealed class Sidecar : IDisposable
        {
            internal readonly ConcurrentQueue<ulong> Received = new ConcurrentQueue<ulong>();
            internal readonly ManualResetEventSlim AllowPublishResults = new ManualResetEventSlim(true);
            internal volatile bool KnowsClockSessions = true;
            internal volatile bool RefusesPublishers;
            internal volatile bool HoldsPublishResult;
            private readonly ConcurrentQueue<string> _prepared = new ConcurrentQueue<string>();
            private readonly List<TcpClient> _clients = new List<TcpClient>();
            private TcpListener _listener;
            private int _generation;

            internal Sidecar() => Start();

            internal int Port { get; private set; }
            internal string[] Prepared => _prepared.ToArray();

            internal void Start()
            {
                _listener = new TcpListener(IPAddress.Loopback, Port);
                _listener.Start(2);
                Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                var listener = _listener;
                Task.Run(() => Serve(listener));
            }

            internal void Stop()
            {
                AllowPublishResults.Set();
                lock (_clients)
                {
                    _listener?.Stop();
                    _listener = null;
                    _clients.ForEach(client => client.Close());
                    _clients.Clear();
                }
            }

            public void Dispose() => Stop();

            internal ulong[] Drain()
            {
                var values = new List<ulong>();
                while (Received.TryDequeue(out var value))
                    values.Add(value);
                return values.ToArray();
            }

            private void Serve(TcpListener listener)
            {
                while (true)
                {
                    TcpClient client;
                    try
                    {
                        client = listener.AcceptTcpClient();
                    }
                    catch (Exception)
                    {
                        // Stop ends the wait for a connection.
                        return;
                    }

                    lock (_clients)
                    {
                        if (_listener != listener)
                        {
                            client.Close();
                            return;
                        }
                        _clients.Add(client);
                    }
                    Task.Run(() => Serve(client, Interlocked.Increment(ref _generation)));
                }
            }

            private void Serve(TcpClient client, int generation)
            {
                using (client)
                {
                    try
                    {
                        ServeClient(client.GetStream(), generation);
                    }
                    catch (Exception exception) when (exception is IOException || exception is InvalidOperationException)
                    {
                        // Unity or Stop closed the connection.
                    }
                    catch (Exception exception)
                    {
                        // The logged exception fails the test. NUnit does not see it on this thread.
                        Debug.LogException(exception);
                    }
                }
            }

            private void ServeClient(Stream stream, int generation)
            {
                var capabilities = "";
                while (true)
                {
                    var frame = ManagerOrdinaryBridgePublishTests.ReadBridgeFrame(stream);
                    var message = U2R2ProtocolCodec.ParseV2(frame);
                    JObject reply;
                    switch (message.Operation)
                    {
                        case U2R2Operation.Hello:
                            capabilities = string.Join(",", frame.Header["capabilities"].Values<string>());
                            if (capabilities.Contains("clock") && !KnowsClockSessions)
                                return;
                            reply = new JObject
                            {
                                ["protocolVersion"] = 2,
                                ["op"] = "hello_ack",
                                ["requestId"] = message.RequestId,
                                ["connectionGeneration"] = generation,
                                ["sessionId"] = "u2f-clock-" + Guid.NewGuid().ToString("N"),
                                ["status"] = "ok",
                                ["capabilities"] = frame.Header["capabilities"].DeepClone()
                            };
                            break;
                        case U2R2Operation.PreparePublisher:
                            _prepared.Enqueue(capabilities + " " + message.Topic + " " + message.SchemaName);
                            reply = ManagerOrdinaryBridgePublishTests.BridgeSuccess(message, "publisher_ready");
                            if (RefusesPublishers)
                            {
                                reply["status"] = "error";
                                reply["errorCode"] = "publisher_unavailable";
                                reply["message"] = "The topic is not allowed.";
                                reply["terminal"] = false;
                            }
                            break;
                        case U2R2Operation.HealthPing:
                            reply = ManagerOrdinaryBridgePublishTests.BridgeSuccess(message, "health_pong");
                            break;
                        default:
                            Assert.That(message.Operation, Is.EqualTo(U2R2Operation.Publish));
                            var payload = new Ros2CdrReader(frame.Payload.ToArray());
                            Received.Enqueue((ulong)payload.ReadInt32() * 1_000_000_000UL + payload.ReadUInt32());
                            Assert.That(payload.RemainingBytes, Is.Zero);
                            reply = ManagerOrdinaryBridgePublishTests.BridgeSuccess(message, "publish_result");
                            reply["messageId"] = message.MessageId;
                            HoldsPublishResult = !AllowPublishResults.IsSet;
                            AllowPublishResults.Wait();
                            HoldsPublishResult = false;
                            break;
                    }
                    ManagerOrdinaryBridgePublishTests.WriteBridgeReply(stream, reply);
                }
            }
        }

        private sealed class OtherTransportClockPublisher : GameTimeClockPublisher
        {
            internal readonly List<ulong> Published = new List<ulong>();

            protected override string TransportName => "Other transport";

            protected override int CountManagers(out FoxgloveManager manager)
            {
                manager = null;
                return 0;
            }

            protected override bool CanPublish(FoxgloveManager manager) => true;

            protected override bool TryPublish(FoxgloveManager manager, ulong unixNanoseconds)
            {
                Published.Add(unixNanoseconds);
                return true;
            }
        }
    }
}
