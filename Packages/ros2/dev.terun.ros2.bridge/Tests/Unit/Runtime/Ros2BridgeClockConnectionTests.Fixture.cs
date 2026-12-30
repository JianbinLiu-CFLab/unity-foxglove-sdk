// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2BridgeRuntimeValidation
// Purpose: The sidecar that the /clock connection tests connect to.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Newtonsoft.Json.Linq;
using Unity2Foxglove.Ros2Bridge.Protocol;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Runtime
{
    public sealed partial class Ros2BridgeClockConnectionTests
    {
        /// <summary>Accepts several connections like the sidecar, and records what each one publishes.</summary>
        private sealed class Sidecar : IDisposable
        {
            private readonly object _gate = new object();
            private readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly List<TcpClient> _clients = new List<TcpClient>();
            private volatile TcpClient _clockClient;
            private volatile TcpClient _mainClient;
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

            internal void CloseMainConnection() => _mainClient.Dispose();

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
                else
                    _mainClient = client;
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
