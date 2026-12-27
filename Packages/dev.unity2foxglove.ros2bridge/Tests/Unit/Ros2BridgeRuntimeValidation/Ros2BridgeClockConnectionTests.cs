// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2BridgeRuntimeValidation
// Purpose: Tests that /clock gets a connection of its own, and uses the main one if that is not possible.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2Bridge.Protocol;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.Tests
{
    public sealed class Ros2BridgeClockConnectionTests : IDisposable
    {
        private const string Main = "Publish,Subscribe";
        private const string Own = "Publish,Clock";

        private readonly Sidecar _sidecar = new Sidecar();
        private readonly FoxRunTransportRetirementOwner _owner = FoxRunTransportRetirementOwner.CreateForTests(6);
        private readonly List<string> _warnings = new List<string>();
        private readonly Ros2BridgeRuntime _main;
        private readonly Ros2BridgeClockConnection _clock;
        private Ros2BridgeClockClaim _claim;
        private ulong _sequence;

        public Ros2BridgeClockConnectionTests()
        {
            _main = Runtime("test.main", sinkFactory: null, requiresSubscription: true);
            _clock = new Ros2BridgeClockConnection(
                _main,
                transport => Runtime("test.clock", () => transport, requiresSubscription: false),
                message => _warnings.Add(message))
            {
                MaximumWaitMs = int.MaxValue,
            };
        }

        public void Dispose()
        {
            _sidecar.CloudResult.Set();
            _sidecar.HelloAnswer.Set();
            _clock.Dispose();
            _main.Dispose();
            _sidecar.Dispose();
        }

        [Fact]
        public void ClockIsSentWhileAMessageOnTheMainConnectionWaitsForItsResult()
        {
            StartMain();
            _sidecar.CloudResult.Reset();
            EnqueueCloud();
            WaitFor(() => _sidecar.Received("/cloud").Length == 1, "The large message was not sent.");

            PublishClockUntil(() => _sidecar.Received("/clock").Length >= 3);

            Assert.All(_sidecar.Received("/clock"), item => Assert.Equal(Own, item.Capabilities));
            Assert.Equal(0, _main.GetStatsSnapshot().SentFrames);
            Assert.Empty(_warnings);
        }

        [Fact]
        public void AnOldSidecarGetsClockOnTheMainConnectionUntilANewerOneConnects()
        {
            _sidecar.KnowsClock = false;
            StartMain();
            PublishClockUntil(() => _sidecar.Received("/clock").Length >= 3);
            Assert.Equal(1, _sidecar.RefusedHellos);

            ReplaceSidecar(knowsClock: true);
            PublishClockUntil(() => HasClockOn(Own));

            AssertClockConnections(Main, Own);
            Assert.Contains("Build the sidecar again", Assert.Single(_warnings), StringComparison.Ordinal);
        }

        [Fact]
        public void ClockReturnsToTheMainConnectionIfAnOlderSidecarReplacesANewerOne()
        {
            StartMain();
            PublishClockUntil(() => HasClockOn(Own));

            ReplaceSidecar(knowsClock: false);
            PublishClockUntil(() => HasClockOn(Main));

            AssertClockConnections(Own, Main);
        }

        [Fact]
        public void ClockThatStillWaitsOnTheMainConnectionIsDroppedIfTheConnectionChanges()
        {
            _sidecar.KnowsClock = false;
            StartMain();
            PublishClockUntil(() => HasClockOn(Main));
            _sidecar.CloudResult.Reset();
            EnqueueCloud();
            EnqueueCloud();
            WaitFor(() => _sidecar.Received("/cloud").Length == 1, "The large message was not sent.");
            var lastWaiting = _sequence + 6;
            PublishClockUntil(() => _sequence >= lastWaiting);

            ReplaceSidecar(knowsClock: true);
            PublishClockUntil(() => HasClockOn(Own));
            _sidecar.CloudResult.Set();
            WaitFor(() => _main.GetStatsSnapshot().QueuedFrames == 0, "The main connection did not send its messages.");
            EnqueueCloud();
            WaitFor(() => _sidecar.Received("/cloud").Last().Sequence == _sequence, "The last message was not sent.");

            AssertClockConnections(Main, Own);
        }

        [Fact]
        public void ClockContinuesWhileTheMainConnectionIsDown()
        {
            StartMain();
            PublishClockUntil(() => HasClockOn(Own));

            LoseMain();
            var before = _sidecar.Received("/clock").Length;
            PublishClockUntil(() => _sidecar.Received("/clock").Length >= before + 3);

            Assert.False(_main.IsConnected);
            Assert.True(_clock.IsConnected);
            AssertClockConnections(Own);
        }

        [Fact]
        public void ASidecarThatStopsIsNotReportedAsAnOldOne()
        {
            StartMain();
            PublishClockUntil(() => HasClockOn(Own));

            _sidecar.KnowsClock = false;
            LoseMain();
            PublishClockUntil(() => _sidecar.RefusedHellos != 0);
            var refusedUntil = _sequence + 20;
            PublishClockUntil(() => ++_sequence >= refusedUntil);
            Assert.False(_clock.IsConnected);

            _sidecar.KnowsClock = true;
            _sidecar.RefusesMain = false;
            var before = _sidecar.Received("/clock").Length;
            PublishClockUntil(() => _sidecar.Received("/clock").Length > before);

            AssertClockConnections(Own);
            Assert.Empty(_warnings);
        }

        [Fact]
        public void ABusyClockSessionIsTriedAgainAndNotReplacedByTheMainConnection()
        {
            _sidecar.BusyClockHellos = 2;
            StartMain();
            PublishClockUntil(() => HasClockOn(Own));

            Assert.Equal(0, _sidecar.BusyClockHellos);
            AssertClockConnections(Own);
            Assert.Empty(_warnings);
        }

        [Fact]
        public void ABusyClockSessionDoesNotFallBackToTheMainConnectionAfterMaximumWait()
        {
            _sidecar.BusyClockHellos = 1000;
            StartMain();
            PublishClockUntil(() => _clock.State == Ros2BridgeClockConnectionState.Busy);

            _clock.MaximumWaitMs = 50;
            var retriesBefore = _sidecar.BusyClockHellos;
            var deadline = DateTime.UtcNow.AddMilliseconds(250);
            while (DateTime.UtcNow < deadline)
            {
                Assert.False(_clock.TrySelect(ref _claim, out _));
                Assert.Equal(Ros2BridgeClockConnectionState.Busy, _clock.State);
                Thread.Sleep(5);
            }

            Assert.True(_sidecar.BusyClockHellos < retriesBefore, "The clock session did not retry while busy.");
            Assert.Empty(_sidecar.Received("/clock"));
            Assert.Empty(_warnings);

            _sidecar.BusyClockHellos = 0;
            PublishClockUntil(() => HasClockOn(Own));

            Assert.Equal(Ros2BridgeClockConnectionState.Ready, _clock.State);
            AssertClockConnections(Own);
            Assert.Empty(_warnings);
        }

        [Fact]
        public void ABusyClockSessionRemainsBusyAcrossATransientHandshakeDropUntilReady()
        {
            _sidecar.BusyClockHellos = 1000;
            StartMain();
            PublishClockUntil(() => _clock.State == Ros2BridgeClockConnectionState.Busy);

            _clock.MaximumWaitMs = 50;
            _sidecar.DropNextClockHellos = 2;
            WaitFor(
                () =>
                {
                    Assert.False(_clock.TrySelect(ref _claim, out _));
                    Assert.Equal(Ros2BridgeClockConnectionState.Busy, _clock.State);
                    Thread.Sleep(5);
                    return _sidecar.DroppedClockHellos == 2;
                },
                "The busy clock session did not encounter the transient handshake drops.");

            var busyBefore = _sidecar.BusyClockHellos;
            WaitFor(
                () =>
                {
                    Assert.False(_clock.TrySelect(ref _claim, out _));
                    Assert.Equal(Ros2BridgeClockConnectionState.Busy, _clock.State);
                    Thread.Sleep(5);
                    return _sidecar.BusyClockHellos < busyBefore;
                },
                "The clock session did not continue retrying in Busy after handshake drops.");

            var deadline = DateTime.UtcNow.AddMilliseconds(150);
            while (DateTime.UtcNow < deadline)
            {
                Assert.False(_clock.TrySelect(ref _claim, out _));
                Assert.Equal(Ros2BridgeClockConnectionState.Busy, _clock.State);
                Thread.Sleep(5);
            }

            Assert.Empty(_sidecar.Received("/clock"));
            Assert.Empty(_warnings);

            _sidecar.BusyClockHellos = 0;
            PublishClockUntil(() => HasClockOn(Own));

            Assert.Equal(Ros2BridgeClockConnectionState.Ready, _clock.State);
            AssertClockConnections(Own);
            Assert.Empty(_warnings);
        }

        [Fact]
        public void ATransientHandshakeDropAfterClockConnectedDoesNotDisableTheOwnConnection()
        {
            StartMain();
            PublishClockUntil(() => HasClockOn(Own));
            var mainSession = _main.GetStatsSnapshot().LastConnectedUnixMs;
            var before = _sidecar.Received("/clock").Length;

            _sidecar.DropNextClockHellos = 2;
            _sidecar.CloseClockConnection();
            PublishClockUntil(() =>
                _sidecar.DroppedClockHellos == 2 && _sidecar.Received("/clock").Length >= before + 3);

            Assert.Equal(mainSession, _main.GetStatsSnapshot().LastConnectedUnixMs);
            Assert.Equal(Ros2BridgeClockConnectionState.Ready, _clock.State);
            AssertClockConnections(Own);
            Assert.Empty(_warnings);
        }

        [Fact]
        public void AConnectionIsNotConnectedWhileItIsEstablishedAgain()
        {
            StartMain();
            _sidecar.HelloAnswer.Reset();
            _sidecar.CloseConnections();

            var stats = _main.GetStatsSnapshot();
            WaitFor(() => (stats = _main.GetStatsSnapshot()).Connecting, "The main connection did not start again.");
            Assert.False(stats.Connected);
        }

        [Fact]
        public void ClockUsesTheMainConnectionUntilItsOwnComesBack()
        {
            StartMain();
            PublishClockUntil(() => HasClockOn(Own));

            _clock.MaximumWaitMs = 100;
            _sidecar.HelloAnswer.Reset();
            _sidecar.CloseClockConnection();
            PublishClockUntil(() => HasClockOn(Main));
            _sidecar.HelloAnswer.Set();
            PublishClockUntil(() => _sidecar.Received("/clock").Last().Capabilities == Own);

            AssertClockConnections(Own, Main);
            Assert.Contains("Unity keeps trying", Assert.Single(_warnings), StringComparison.Ordinal);
        }

        [Fact]
        public void ClockUsesTheMainConnectionIfTheSidecarRejectsTheProtocolVersion()
        {
            _clock.MaximumWaitMs = 100;
            _sidecar.RejectsClockProtocol = true;
            StartMain();
            PublishClockUntil(() => HasClockOn(Main));

            AssertClockConnections(Main);
            Assert.Single(_warnings);
        }

        [Fact]
        public void ClockUsesTheMainConnectionIfItsOwnCannotStart()
        {
            Assert.True(_owner.TryReserveExclusive(
                new FoxRunTransportId("test.other"), FoxRunTransportDirection.Publish, 1, workerCount: 1, out var other));
            using (other)
            {
                StartMain();
                PublishClockUntil(() => HasClockOn(Main));
            }

            AssertClockConnections(Main);
            Assert.Single(_warnings);
        }

        [Fact]
        public void ClockIsNotSentIfTheSidecarRefusesTheTopic()
        {
            _sidecar.RefusesPublishers = true;
            StartMain();
            Ros2BridgeRuntime runtime = null;
            WaitFor(() => _clock.TrySelect(ref _claim, out runtime), "The connection for /clock was not established.");

            Assert.True(runtime.TryEnqueue(Frame("/clock", 1, _claim), out var reason), reason);
            WaitFor(() => !runtime.TryEnqueue(Frame("/clock", 2, _claim), out reason), "The topic was not refused.");
            WaitFor(() => runtime.GetStatsSnapshot().QueuedFrames == 0, "The message stayed in the queue.");

            Assert.Equal("The topic is not allowed.", reason);
            Assert.Empty(_sidecar.Received("/clock"));
        }

        [Theory]
        [InlineData("clock")]
        [InlineData("clock", "subscribe")]
        [InlineData("publish", "subscribe", "clock")]
        public void ClockCapabilityNeedsPublishAndExcludesSubscribe(params string[] capabilities)
        {
            var hello = U2R2ProtocolCodec.EncodeFrame(
                new JObject
                {
                    ["capabilities"] = new JArray(capabilities),
                    ["clientName"] = "test",
                    ["op"] = "hello",
                    ["protocolVersion"] = 2,
                    ["requestId"] = 1,
                },
                Array.Empty<byte>());

            var error = Assert.Throws<U2R2ProtocolException>(() => Ros2BridgeConnectionTests.Parse(hello));

            Assert.Equal("invalid_frame", error.ErrorCode);
            Assert.Contains("clock capability", error.Message, StringComparison.Ordinal);
        }

        private Ros2BridgeRuntime Runtime(string id, Func<IRos2BridgeSink> sinkFactory, bool requiresSubscription)
            => new Ros2BridgeRuntime(
                "127.0.0.1",
                _sidecar.Port,
                queueCapacity: 8,
                reconnectIntervalMs: 50,
                sendTimeoutMs: 5000,
                sinkFactory,
                _owner,
                new FoxRunTransportId(id),
                FoxRunTransportDirection.Publish,
                generation: 1,
                joinTimeoutMs: 5000,
                enableDuplexSession: true,
                requiresSubscription);

        private void StartMain()
        {
            _main.Start(enabled: true, autoConnect: true);
            WaitFor(() => _main.IsConnected, "The main connection was not established.");
        }

        private void ReplaceSidecar(bool knowsClock)
        {
            var lastConnected = _main.GetStatsSnapshot().LastConnectedUnixMs;
            _sidecar.KnowsClock = knowsClock;
            _sidecar.CloseConnections();
            WaitFor(() => _main.GetStatsSnapshot().LastConnectedUnixMs != lastConnected, "The main connection did not come back.");
        }

        private void LoseMain()
        {
            _sidecar.RefusesMain = true;
            _sidecar.CloseConnections();
            WaitFor(() => !_main.IsConnected, "The main connection did not end.");
        }

        private void EnqueueCloud()
            => Assert.True(_main.TryEnqueue(Frame("/cloud", ++_sequence), out var reason), reason);

        private void PublishClockUntil(Func<bool> condition)
            => WaitFor(
                () =>
                {
                    if (_clock.TrySelect(ref _claim, out var runtime))
                        runtime.TryEnqueue(Frame("/clock", ++_sequence, _claim), out _);
                    Thread.Sleep(2);
                    return condition();
                },
                "/clock did not arrive as expected.");

        private bool HasClockOn(string capabilities)
            => _sidecar.Received("/clock").Any(item => item.Capabilities == capabilities);

        /// <summary>Checks the connections that had /clock, and that its time never went back.</summary>
        private void AssertClockConnections(params string[] expected)
        {
            var received = _sidecar.Received("/clock");
            Assert.Equal(expected, received.Select(item => item.Capabilities).Distinct());
            Assert.Equal(received.OrderBy(item => item.Sequence), received);
        }

        private static Ros2BridgeFrame Frame(string topic, ulong sequence, Ros2BridgeClockClaim claim = null)
            => Ros2BridgeFrame.CreateOwned(
                topic,
                "rosgraph_msgs/msg/Clock",
                Ros2BridgeFrame.CdrEncoding,
                logTimeNs: sequence,
                sequence,
                payload: new byte[] { 0x00, 0x01, 0x00, 0x00 },
                FoxRunResolvedQos.Default,
                claim);

        private static void WaitFor(Func<bool> condition, string message)
            => Assert.True(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(10)), message);

        /// <summary>Accepts several connections like the sidecar, and records what each one publishes.</summary>
        private sealed class Sidecar : IDisposable
        {
            private readonly object _gate = new object();
            private readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly List<TcpClient> _clients = new List<TcpClient>();
            private volatile TcpClient _clockClient;
            private readonly List<(string Capabilities, string Topic, ulong Sequence)> _received =
                new List<(string Capabilities, string Topic, ulong Sequence)>();

            internal volatile bool KnowsClock = true;
            internal volatile bool RefusesMain;
            internal volatile bool RefusesPublishers;
            internal volatile bool RejectsClockProtocol;
            internal volatile int BusyClockHellos;
            internal volatile int DropNextClockHellos;
            internal volatile int DroppedClockHellos;
            internal volatile int RefusedHellos;
            internal readonly ManualResetEventSlim CloudResult = new ManualResetEventSlim(true);
            internal readonly ManualResetEventSlim HelloAnswer = new ManualResetEventSlim(true);

            internal Sidecar()
            {
                _listener.Start();
                Start(() => Accept());
            }

            internal int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

            internal (string Capabilities, string Topic, ulong Sequence)[] Received(string topic)
            {
                lock (_gate)
                    return _received.Where(item => item.Topic == topic).ToArray();
            }

            internal void CloseClockConnection() => _clockClient.Dispose();

            internal void CloseConnections()
            {
                lock (_gate)
                {
                    _clients.ForEach(client => client.Dispose());
                    _clients.Clear();
                }
            }

            public void Dispose()
            {
                _listener.Stop();
                CloseConnections();
            }

            private static void Start(Action body)
                => new Thread(() =>
                {
                    try
                    {
                        body();
                    }
                    catch (Exception exception) when (
                        exception is IOException || exception is SocketException || exception is ObjectDisposedException
                        || exception is InvalidOperationException)
                    {
                        // The connection or the listener was closed.
                    }
                }) { IsBackground = true }.Start();

            private void Accept()
            {
                while (true)
                {
                    var client = _listener.AcceptTcpClient();
                    lock (_gate)
                        _clients.Add(client);
                    Start(() =>
                    {
                        using (client)
                            Serve(client);
                    });
                }
            }

            private void Serve(TcpClient client)
            {
                var stream = client.GetStream();
                var hello = Read(stream);
                var isClock = hello.Capabilities.Contains(U2R2Capability.Clock);
                if (isClock)
                    _clockClient = client;
                HelloAnswer.Wait();
                if (!isClock && RefusesMain)
                    return;
                if (isClock && !KnowsClock)
                {
                    RefusedHellos++;
                    return;
                }
                if (isClock && DropNextClockHellos > 0)
                {
                    DropNextClockHellos--;
                    DroppedClockHellos++;
                    return;
                }
                if (isClock && BusyClockHellos > 0)
                {
                    BusyClockHellos--;
                    Write(stream, Error("busy", "busy", hello));
                    return;
                }
                if (isClock && RejectsClockProtocol)
                {
                    Write(stream, Error("fault", "unsupported_protocol", hello));
                    return;
                }

                Write(stream, Response("hello_ack", hello, new JProperty("capabilities",
                    new JArray(hello.Capabilities.Select(item => item.ToString().ToLowerInvariant())))));
                while (true)
                {
                    var request = Read(stream);
                    switch (request.Operation)
                    {
                        case U2R2Operation.PreparePublisher:
                            var ready = Response("publisher_ready", request);
                            if (RefusesPublishers)
                            {
                                ready["errorCode"] = "publisher_unavailable";
                                ready["message"] = "The topic is not allowed.";
                                ready["status"] = "error";
                                ready["terminal"] = false;
                            }
                            Write(stream, ready);
                            break;
                        case U2R2Operation.HealthPing:
                            Write(stream, Response("health_pong", request));
                            break;
                        case U2R2Operation.Publish:
                            lock (_gate)
                                _received.Add((string.Join(",", hello.Capabilities), request.Topic, request.Sequence));
                            if (request.Topic == "/cloud")
                                CloudResult.Wait();
                            Write(stream, Response("publish_result", request,
                                new JProperty("messageId", request.MessageId)));
                            break;
                        default:
                            throw new InvalidOperationException("Unexpected request " + request.Operation);
                    }
                }
            }

            private static JObject Error(string operation, string errorCode, U2R2Message hello)
                => new JObject
                {
                    ["errorCode"] = errorCode,
                    ["message"] = "The test sidecar rejects the connection.",
                    ["op"] = operation,
                    ["protocolVersion"] = 2,
                    ["requestId"] = hello.RequestId,
                    ["status"] = "error",
                    ["terminal"] = true,
                };

            private static JObject Response(string operation, U2R2Message request, params object[] fields)
                => new JObject(fields)
                {
                    ["connectionGeneration"] = 1,
                    ["op"] = operation,
                    ["protocolVersion"] = 2,
                    ["requestId"] = request.RequestId,
                    ["sessionId"] = "test-session",
                    ["status"] = "ok",
                };

            private static U2R2Message Read(Stream stream)
                => Ros2BridgeConnectionTests.Parse(Ros2BridgeConnectionTests.ReadWireFrame(stream));

            private static void Write(Stream stream, JObject header)
                => Ros2BridgeConnectionTests.WriteFrame(stream, header);
        }
    }
}
