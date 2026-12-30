// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Ros2BridgeRuntimeValidation
// Purpose: Scripted sidecar transport for the live-worker tests of the U2R2 v2 session.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2Bridge.Protocol;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Runtime
{
    public sealed partial class Ros2BridgeV2LiveRuntimeTests
    {
        public enum ScriptMode
        {
            Happy = 1,
            HoldHello = 2,
            BusyAtHello = 3,
            MalformedHelloResponse = 4,
            WrongHelloCorrelation = 5,
            WrongPreparationGeneration = 6,
            UnsupportedProtocol = 7,
            CleanEofBeforeHelloResponse = 8,
            ReconnectBeforePublish = 9,
            HoldPreparation = 10,
            DisconnectDuringLeasedPreparation = 11,
            HoldPublish = 12,
        }

        private sealed class CapturedV2Request
        {
            internal CapturedV2Request(
                int connection,
                U2R2Message message,
                byte[] wireBytes)
            {
                Connection = connection;
                Message = message;
                WireBytes = wireBytes;
            }

            internal int Connection { get; }
            internal U2R2Message Message { get; }
            internal byte[] WireBytes { get; }
        }

        private sealed class CapturedRawWrite
        {
            internal CapturedRawWrite(
                int connection,
                byte[] wireBytes)
            {
                Connection = connection;
                WireBytes = wireBytes;
            }

            internal int Connection { get; }
            internal byte[] WireBytes { get; }
        }

        private sealed class ScriptedTransport :
            IRos2BridgeSink,
            IRos2BridgePublisherPreparationTransport,
            IRos2BridgeRawWireSink,
            IRos2BridgeV2SessionTransport
        {
            private readonly object _gate = new object();
            private readonly ScriptMode _mode;
            private readonly List<CapturedV2Request> _v2Requests =
                new List<CapturedV2Request>();
            private readonly List<int> _legacyPreparationConnections =
                new List<int>();
            private readonly List<CapturedRawWrite> _rawWrites =
                new List<CapturedRawWrite>();
            private int _connected;
            private int _connectCount;
            private int _disconnectCount;
            private int _currentConnection;
            private int _legacySendCount;
            private int _preparationCount;

            internal ScriptedTransport(ScriptMode mode)
            {
                _mode = mode;
                if (mode != ScriptMode.HoldHello)
                    AllowHelloAck.Set();
                if (mode != ScriptMode.ReconnectBeforePublish)
                    AllowSecondConnect.Set();
                if (mode != ScriptMode.HoldPreparation)
                    AllowPreparationAck.Set();
                if (mode != ScriptMode.HoldPublish)
                    AllowPublishResult.Set();
            }

            /// <summary>The second connection refuses a publisher for this topic.</summary>
            internal string RefusedTopic { get; set; }

            internal ManualResetEventSlim HelloEntered { get; } =
                new ManualResetEventSlim(false);

            internal ManualResetEventSlim AllowHelloAck { get; } =
                new ManualResetEventSlim(false);

            internal ManualResetEventSlim SecondConnectEntered { get; } =
                new ManualResetEventSlim(false);

            internal ManualResetEventSlim AllowSecondConnect { get; } =
                new ManualResetEventSlim(false);

            internal ManualResetEventSlim SecondPreparationObserved { get; } =
                new ManualResetEventSlim(false);

            internal ManualResetEventSlim PreparationEntered { get; } =
                new ManualResetEventSlim(false);

            internal ManualResetEventSlim AllowPreparationAck { get; } =
                new ManualResetEventSlim(false);

            internal ManualResetEventSlim PublishEntered { get; } =
                new ManualResetEventSlim(false);

            internal ManualResetEventSlim AllowPublishResult { get; } =
                new ManualResetEventSlim(false);

            public bool IsConnected => Volatile.Read(ref _connected) != 0;

            internal int ConnectCount => Volatile.Read(ref _connectCount);

            internal int DisconnectCount =>
                Volatile.Read(ref _disconnectCount);

            internal int LegacyPreparationCount
            {
                get
                {
                    lock (_gate)
                        return _legacyPreparationConnections.Count;
                }
            }

            internal int RawWriteCount
            {
                get
                {
                    lock (_gate)
                        return _rawWrites.Count;
                }
            }

            internal CapturedV2Request[] V2Requests
            {
                get
                {
                    lock (_gate)
                        return _v2Requests.ToArray();
                }
            }

            internal int[] LegacyPreparationConnections
            {
                get
                {
                    lock (_gate)
                        return _legacyPreparationConnections.ToArray();
                }
            }

            internal CapturedRawWrite[] RawWrites
            {
                get
                {
                    lock (_gate)
                        return _rawWrites.ToArray();
                }
            }

            public void Connect(string host, int port, int timeoutMs)
            {
                _ = host;
                _ = port;
                _ = timeoutMs;
                var connection = Interlocked.Increment(ref _connectCount);
                Volatile.Write(ref _currentConnection, connection);
                Volatile.Write(ref _connected, 1);
                if (_mode == ScriptMode.ReconnectBeforePublish
                    && connection == 2)
                {
                    SecondConnectEntered.Set();
                    if (!AllowSecondConnect.Wait(TimeSpan.FromSeconds(5)))
                    {
                        throw new TimeoutException(
                            "The test did not release the second connection.");
                    }
                }
            }

            public void Send(Ros2BridgeFrame frame, int timeoutMs)
            {
                _ = frame;
                _ = timeoutMs;
                Interlocked.Increment(ref _legacySendCount);
            }

            public byte[] ExchangePublisherPreparation(
                byte[] request,
                int timeoutMs)
            {
                _ = timeoutMs;
                var parsed =
                    Ros2BridgePublisherPreparationCodec.ParseRequest(request);
                lock (_gate)
                {
                    _legacyPreparationConnections.Add(
                        Volatile.Read(ref _currentConnection));
                }
                return Ros2BridgePublisherPreparationCodec
                    .WriteResponseForTests(parsed.RequestId, "ok");
            }

            public void SendWire(
                ReadOnlyMemory<byte> wireBytes,
                ReadOnlyMemory<byte> payload,
                int timeoutMs)
            {
                _ = timeoutMs;
                lock (_gate)
                {
                    _rawWrites.Add(
                        new CapturedRawWrite(
                            Volatile.Read(ref _currentConnection),
                            wireBytes.ToArray().Concat(payload.ToArray()).ToArray()));
                }
            }

            public byte[] ExchangeV2(
                ReadOnlyMemory<byte> request,
                U2R2ProtocolLimits limits,
                int timeoutMs)
            {
                _ = timeoutMs;
                var wireBytes = request.ToArray();
                var message = U2R2ProtocolCodec.ParseV2(
                    U2R2ProtocolCodec.DecodeFrame(wireBytes, limits));
                var connection = Volatile.Read(ref _currentConnection);
                lock (_gate)
                {
                    _v2Requests.Add(
                        new CapturedV2Request(
                            connection,
                            message,
                            wireBytes));
                }

                switch (message.Operation)
                {
                    case U2R2Operation.Hello:
                        HelloEntered.Set();
                        return RespondToHello(
                            message,
                            limits,
                            connection);
                    case U2R2Operation.PreparePublisher:
                        return RespondToPreparation(
                            message,
                            limits,
                            connection);
                    case U2R2Operation.Publish:
                        PublishEntered.Set();
                        if (!AllowPublishResult.Wait(TimeSpan.FromSeconds(5)))
                            throw new TimeoutException("The test did not release the publish result.");
                        return PublishResult(message, limits);
                    default:
                        throw new InvalidOperationException(
                            "Unexpected live-runtime operation: "
                            + message.Operation);
                }
            }

            public void Disconnect()
            {
                Interlocked.Increment(ref _disconnectCount);
                Volatile.Write(ref _connected, 0);
            }

            public void Dispose()
            {
                AllowHelloAck.Set();
                AllowSecondConnect.Set();
                AllowPreparationAck.Set();
                AllowPublishResult.Set();
                Disconnect();
                HelloEntered.Dispose();
                AllowHelloAck.Dispose();
                SecondConnectEntered.Dispose();
                AllowSecondConnect.Dispose();
                SecondPreparationObserved.Dispose();
                PreparationEntered.Dispose();
                AllowPreparationAck.Dispose();
                PublishEntered.Dispose();
                AllowPublishResult.Dispose();
            }

            private byte[] RespondToHello(
                U2R2Message request,
                U2R2ProtocolLimits limits,
                int connection)
            {
                if (!AllowHelloAck.Wait(TimeSpan.FromSeconds(5)))
                {
                    throw new TimeoutException(
                        "The test did not release hello.");
                }

                switch (_mode)
                {
                    case ScriptMode.BusyAtHello:
                        return ErrorResponse(
                            "busy",
                            "busy",
                            "data session already leased",
                            request.RequestId,
                            limits);
                    case ScriptMode.MalformedHelloResponse:
                        return new byte[] { (byte)'U' };
                    case ScriptMode.WrongHelloCorrelation:
                        return HelloAck(
                            checked(request.RequestId + 1),
                            connection,
                            request.Capabilities,
                            limits);
                    case ScriptMode.UnsupportedProtocol:
                        return ErrorResponse(
                            "fault",
                            "unsupported_protocol",
                            "protocolVersion 2 is unavailable",
                            request.RequestId,
                            limits);
                    case ScriptMode.CleanEofBeforeHelloResponse:
                        throw new Ros2BridgeV2IncompatibilityException(
                            "The peer closed before returning any v2 bytes.");
                    default:
                        return HelloAck(
                            request.RequestId,
                            connection,
                            request.Capabilities,
                            limits);
                }
            }

            private byte[] RespondToPreparation(
                U2R2Message request,
                U2R2ProtocolLimits limits,
                int connection)
            {
                var preparation = Interlocked.Increment(
                    ref _preparationCount);
                PreparationEntered.Set();
                if (!AllowPreparationAck.Wait(TimeSpan.FromSeconds(5)))
                {
                    throw new TimeoutException(
                        "The test did not release publisher preparation.");
                }
                if (_mode == ScriptMode.WrongPreparationGeneration)
                {
                    return PublisherReady(
                        request,
                        checked(request.ConnectionGeneration + 1),
                        limits);
                }
                if (_mode == ScriptMode.DisconnectDuringLeasedPreparation
                    && preparation == 2)
                {
                    Volatile.Write(ref _connected, 0);
                    throw new IOException(
                        "The scripted publisher preparation connection closed.");
                }

                var response = PublisherReady(
                    request,
                    request.ConnectionGeneration,
                    limits,
                    refused: connection == 2 && request.Topic == RefusedTopic);
                if (_mode == ScriptMode.ReconnectBeforePublish)
                {
                    if (connection == 1)
                        Volatile.Write(ref _connected, 0);
                    else if (connection == 2)
                        SecondPreparationObserved.Set();
                }
                else if (
                    _mode
                    == ScriptMode.DisconnectDuringLeasedPreparation
                    && connection == 2)
                {
                    SecondPreparationObserved.Set();
                }
                return response;
            }

            private static byte[] HelloAck(
                ulong requestId,
                int connection,
                IReadOnlyList<U2R2Capability> capabilities,
                U2R2ProtocolLimits limits)
                => U2R2ProtocolCodec.EncodeFrame(
                    new JObject
                    {
                        ["op"] = "hello_ack",
                        ["protocolVersion"] = 2,
                        ["requestId"] = requestId,
                        ["status"] = "ok",
                        ["sessionId"] =
                            "phase186-live-session-" + connection,
                        ["connectionGeneration"] =
                            checked((ulong)(6 + connection)),
                        ["capabilities"] = new JArray(
                            capabilities.Select(CapabilityWireValue)),
                    },
                    Array.Empty<byte>(),
                    limits);

            private static byte[] PublisherReady(
                U2R2Message request,
                ulong generation,
                U2R2ProtocolLimits limits,
                bool refused = false)
            {
                var header = new JObject
                {
                    ["op"] = "publisher_ready",
                    ["protocolVersion"] = 2,
                    ["requestId"] = request.RequestId,
                    ["status"] = refused ? "error" : "ok",
                    ["sessionId"] = request.SessionId,
                    ["connectionGeneration"] = generation,
                };
                if (refused)
                {
                    header["errorCode"] = "publisher_unavailable";
                    header["message"] = "The topic is not allowed.";
                    header["terminal"] = false;
                }
                return U2R2ProtocolCodec.EncodeFrame(header, Array.Empty<byte>(), limits);
            }

            private static byte[] PublishResult(
                U2R2Message request,
                U2R2ProtocolLimits limits)
                => U2R2ProtocolCodec.EncodeFrame(
                    new JObject
                    {
                        ["op"] = "publish_result",
                        ["protocolVersion"] = 2,
                        ["requestId"] = request.RequestId,
                        ["status"] = "ok",
                        ["sessionId"] = request.SessionId,
                        ["connectionGeneration"] =
                            request.ConnectionGeneration,
                        ["messageId"] = request.MessageId,
                    },
                    Array.Empty<byte>(),
                    limits);

            private static byte[] ErrorResponse(
                string operation,
                string errorCode,
                string message,
                ulong requestId,
                U2R2ProtocolLimits limits)
                => U2R2ProtocolCodec.EncodeFrame(
                    new JObject
                    {
                        ["op"] = operation,
                        ["protocolVersion"] = 2,
                        ["requestId"] = requestId,
                        ["status"] = "error",
                        ["errorCode"] = errorCode,
                        ["message"] = message,
                        ["terminal"] = true,
                    },
                    Array.Empty<byte>(),
                    limits);

            private static string CapabilityWireValue(
                U2R2Capability capability)
                => capability == U2R2Capability.Publish
                    ? "publish"
                    : capability == U2R2Capability.Subscribe
                        ? "subscribe"
                        : throw new ArgumentOutOfRangeException(
                            nameof(capability));
        }
    }
}
