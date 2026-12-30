// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Transport
// Purpose: ManagedWsBackend stop disposal, broadcast gating, IsRunning visibility, and fragment buffer reuse tests.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Net;
using System.Reflection.Emit;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Transport
{
    [Trait("Domain", "Transport")]
    public sealed class ManagedWsLifecycleContractTests
    {
        private static readonly System.Reflection.Emit.OpCode[] SingleByteOpCodes = BuildSingleByteOpCodeTable();
        private static readonly System.Reflection.Emit.OpCode[] MultiByteOpCodes = BuildMultiByteOpCodeTable();

        private static System.Reflection.Emit.OpCode[] BuildSingleByteOpCodeTable()
        {
            var table = new System.Reflection.Emit.OpCode[256];
            foreach (var field in typeof(System.Reflection.Emit.OpCodes).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
            {
                if (field.GetValue(null) is System.Reflection.Emit.OpCode op && op.Size == 1)
                    table[(byte)op.Value] = op;
            }
            return table;
        }

        private static System.Reflection.Emit.OpCode[] BuildMultiByteOpCodeTable()
        {
            var table = new System.Reflection.Emit.OpCode[256];
            foreach (var field in typeof(System.Reflection.Emit.OpCodes).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
            {
                if (field.GetValue(null) is System.Reflection.Emit.OpCode op && op.Size == 2)
                    table[(byte)(op.Value & 0xFF)] = op;
            }
            return table;
        }
        [Fact]
                public void ManagedWsBackendStopDisposesCancellationTokenSourceEvenAfterForcedClientClose()
                {
                    var port = ReserveEphemeralLoopbackPort();
                    var logger = new LifecycleCapturingLogger();
                    using var backend = new ManagedWsBackend(logger);
                    backend.Start("127.0.0.1", port);

                    var ctsField = typeof(ManagedWsBackend).GetField("_cts", BindingFlags.Instance | BindingFlags.NonPublic);
                    Assert.NotNull(ctsField);
                    var capturedCts = (CancellationTokenSource)ctsField.GetValue(backend);
                    Assert.NotNull(capturedCts);

                    using var silentClient = OpenHandshakeClient(port);
                    Assert.True(
                        SpinWait.SpinUntil(() => backend.GetStatsSnapshot().ActiveClientCount == 1, TimeSpan.FromSeconds(3)),
                        "Silent WebSocket client did not complete handshake.");

                    backend.Stop();

                    Assert.False(backend.IsRunning);
                    Assert.Null(ctsField.GetValue(backend));
                    Assert.True(capturedCts.IsCancellationRequested);
                    Assert.Throws<ObjectDisposedException>(() => _ = capturedCts.Token.WaitHandle);
                    Assert.DoesNotContain(
                        logger.Warnings,
                        warning => warning.Contains("deferring cancellation token disposal", StringComparison.OrdinalIgnoreCase));
                }

        [Fact]
                public void ManagedWsBackendBroadcastGatingAvoidsDirectClientsArraySnapshotAndDeliversToAnnouncedClients()
                {
                    var broadcastData = typeof(ManagedWsBackend).GetMethod(
                        nameof(ManagedWsBackend.BroadcastDataBinary),
                        BindingFlags.Instance | BindingFlags.Public);
                    var broadcastControl = typeof(ManagedWsBackend).GetMethod(
                        nameof(ManagedWsBackend.BroadcastBinary),
                        BindingFlags.Instance | BindingFlags.Public);
                    Assert.NotNull(broadcastData);
                    Assert.NotNull(broadcastControl);

                    Assert.DoesNotContain(
                        CollectIlCallTargets(broadcastData),
                        method => method.Name == "ToArray");
                    Assert.DoesNotContain(
                        CollectIlCallTargets(broadcastControl),
                        method => method.Name == "ToArray");

                    var port = ReserveEphemeralLoopbackPort();
                    using var backend = new ManagedWsBackend();
                    using var enteredConnectCallback = new ManualResetEventSlim(false);
                    using var releaseConnectCallback = new ManualResetEventSlim(false);

                    backend.OnClientConnected += _ =>
                    {
                        enteredConnectCallback.Set();
                        releaseConnectCallback.Wait(TimeSpan.FromSeconds(5));
                    };

                    backend.Start("127.0.0.1", port);
                    try
                    {
                        using var client = OpenHandshakeClient(port);
                        Assert.True(enteredConnectCallback.Wait(TimeSpan.FromSeconds(3)));

                        var controlDuringConnect = new byte[] { 0x11, 0x22, 0x33 };
                        var dataDuringConnect = new byte[] { 0x44, 0x55 };
                        backend.BroadcastBinary(controlDuringConnect);
                        backend.BroadcastDataBinary(dataDuringConnect);

                        releaseConnectCallback.Set();
                        Assert.True(
                            WaitUntilClientPublicationCallbackCompleted(backend, expectedClientCount: 1, TimeSpan.FromSeconds(3)),
                            "Client publication callback did not complete before broadcasting post-announce data.");

                        var firstReceived = ReadServerBinaryPayload(client.GetStream(), TimeSpan.FromSeconds(3));
                        Assert.Equal(controlDuringConnect, firstReceived);

                        var dataAfterAnnounce = new byte[] { 0x66, 0x77, 0x88 };
                        backend.BroadcastDataBinary(dataAfterAnnounce);
                        var secondReceived = ReadServerBinaryPayload(client.GetStream(), TimeSpan.FromSeconds(3));
                        Assert.Equal(dataAfterAnnounce, secondReceived);
                    }
                    finally
                    {
                        releaseConnectCallback.Set();
                        backend.Stop();
                    }
                }

        [Fact]
                public void ManagedWsBackendIsRunningReadsListenerThroughCompiledVolatileRead()
                {
                    var getter = typeof(ManagedWsBackend)
                        .GetProperty(nameof(ManagedWsBackend.IsRunning), BindingFlags.Instance | BindingFlags.Public)
                        ?.GetGetMethod();
                    Assert.NotNull(getter);

                    var called = CollectIlCallTargets(getter);
                    Assert.Contains(
                        called,
                        method => method.DeclaringType == typeof(Volatile)
                                  && method.Name == nameof(Volatile.Read));
                }

        [Fact]
                public void ManagedWsBackendReceiveLoopReusesSingleFragmentStreamAcrossConsecutiveFragmentedMessages()
                {
                    var receiveLoop = typeof(ManagedWsBackend).GetMethod(
                        "ReceiveLoop",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    Assert.NotNull(receiveLoop);

                    var receiveCalls = CollectIlCallTargets(receiveLoop);
                    var memoryStreamCtors = receiveCalls
                        .Count(method => method.DeclaringType == typeof(MemoryStream) && method.IsConstructor);
                    Assert.Equal(1, memoryStreamCtors);
                    Assert.Contains(
                        receiveCalls,
                        method => method.Name == nameof(Stream.SetLength) && typeof(Stream).IsAssignableFrom(method.DeclaringType));

                    var port = ReserveEphemeralLoopbackPort();
                    using var backend = new ManagedWsBackend();
                    var receivedTexts = new List<string>();
                    var receivedBinaries = new List<byte[]>();
                    var gate = new object();

                    backend.OnTextReceived += (_, text) =>
                    {
                        lock (gate)
                            receivedTexts.Add(text);
                    };
                    backend.OnBinaryReceived += (_, payload) =>
                    {
                        lock (gate)
                            receivedBinaries.Add(payload);
                    };

                    backend.Start("127.0.0.1", port);
                    try
                    {
                        using var client = OpenHandshakeClient(port);
                        Assert.True(
                            SpinWait.SpinUntil(() => backend.GetStatsSnapshot().ActiveClientCount == 1, TimeSpan.FromSeconds(3)));

                        var stream = client.GetStream();
                        SendMaskedClientFrame(stream, opcode: 0x01, fin: false, Encoding.UTF8.GetBytes("alpha-"));
                        SendMaskedClientFrame(stream, opcode: 0x00, fin: true, Encoding.UTF8.GetBytes("beta"));

                        SendMaskedClientFrame(stream, opcode: 0x02, fin: false, new byte[] { 1, 2, 3 });
                        SendMaskedClientFrame(stream, opcode: 0x00, fin: true, new byte[] { 4, 5 });

                        SendMaskedClientFrame(stream, opcode: 0x01, fin: false, Encoding.UTF8.GetBytes("gamma-"));
                        SendMaskedClientFrame(stream, opcode: 0x00, fin: true, Encoding.UTF8.GetBytes("delta"));

                        Assert.True(
                            SpinWait.SpinUntil(() =>
                            {
                                lock (gate)
                                    return receivedTexts.Count == 2 && receivedBinaries.Count == 1;
                            }, TimeSpan.FromSeconds(3)),
                            "Fragmented messages were not reassembled cleanly across reuse cycles.");

                        lock (gate)
                        {
                            Assert.Equal(new[] { "alpha-beta", "gamma-delta" }, receivedTexts);
                            Assert.Equal(new byte[] { 1, 2, 3, 4, 5 }, receivedBinaries[0]);
                        }
                    }
                    finally
                    {
                        backend.Stop();
                    }
                }

        private static List<MethodBase> CollectIlCallTargets(MethodBase method)
                {
                    var body = method.GetMethodBody();
                    Assert.NotNull(body);
                    var il = body.GetILAsByteArray();
                    Assert.NotNull(il);

                    var module = method.Module;
                    var genericTypeArgs = method.DeclaringType != null && method.DeclaringType.IsGenericType
                        ? method.DeclaringType.GetGenericArguments()
                        : Type.EmptyTypes;
                    var genericMethodArgs = method.IsGenericMethod
                        ? method.GetGenericArguments()
                        : Type.EmptyTypes;

                    var result = new List<MethodBase>();
                    var offset = 0;
                    while (offset < il.Length)
                    {
                        OpCode opcode;
                        var code = il[offset++];
                        if (code == 0xFE)
                            opcode = MultiByteOpCodes[il[offset++]];
                        else
                            opcode = SingleByteOpCodes[code];

                        switch (opcode.OperandType)
                        {
                            case OperandType.InlineNone:
                                break;
                            case OperandType.ShortInlineBrTarget:
                            case OperandType.ShortInlineI:
                            case OperandType.ShortInlineVar:
                                offset += 1;
                                break;
                            case OperandType.InlineVar:
                                offset += 2;
                                break;
                            case OperandType.InlineMethod:
                            {
                                var token = BitConverter.ToInt32(il, offset);
                                offset += 4;
                                var resolved = module.ResolveMethod(token, genericTypeArgs, genericMethodArgs);
                                if (resolved != null)
                                    result.Add(resolved);
                                break;
                            }
                            case OperandType.InlineBrTarget:
                            case OperandType.InlineField:
                            case OperandType.InlineI:
                            case OperandType.InlineSig:
                            case OperandType.InlineString:
                            case OperandType.InlineTok:
                            case OperandType.InlineType:
                            case OperandType.ShortInlineR:
                                offset += 4;
                                break;
                            case OperandType.InlineI8:
                            case OperandType.InlineR:
                                offset += 8;
                                break;
                            case OperandType.InlineSwitch:
                            {
                                var count = BitConverter.ToInt32(il, offset);
                                offset += 4 + (count * 4);
                                break;
                            }
                            default:
                                throw new InvalidOperationException("Unsupported IL operand type: " + opcode.OperandType);
                        }
                    }

                    return result;
                }

        private static int ReserveEphemeralLoopbackPort()
                {
                    var listener = new TcpListener(IPAddress.Loopback, 0);
                    listener.Start();
                    try
                    {
                        return ((IPEndPoint)listener.LocalEndpoint).Port;
                    }
                    finally
                    {
                        listener.Stop();
                    }
                }

        private static TcpClient OpenHandshakeClient(int port)
                {
                    var client = new TcpClient();
                    client.Connect(IPAddress.Loopback, port);
                    var stream = client.GetStream();
                    stream.ReadTimeout = 3000;
                    stream.WriteTimeout = 3000;

                    var key = Convert.ToBase64String(Encoding.ASCII.GetBytes("u2f-229b-ws-key!"));
                    var request =
                        "GET / HTTP/1.1\r\n" +
                        $"Host: 127.0.0.1:{port}\r\n" +
                        "Upgrade: websocket\r\n" +
                        "Connection: Upgrade\r\n" +
                        $"Sec-WebSocket-Key: {key}\r\n" +
                        "Sec-WebSocket-Version: 13\r\n" +
                        "Sec-WebSocket-Protocol: foxglove.sdk.v1\r\n\r\n";
                    var bytes = Encoding.ASCII.GetBytes(request);
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush();

                    var response = ReadHttpHeaderBlock(stream);
                    Assert.StartsWith("HTTP/1.1 101", response, StringComparison.Ordinal);
                    return client;
                }

        private static string ReadHttpHeaderBlock(NetworkStream stream)
                {
                    var buffer = new MemoryStream();
                    var single = new byte[1];
                    while (buffer.Length < 4096)
                    {
                        var read = stream.Read(single, 0, 1);
                        if (read <= 0)
                            break;
                        buffer.WriteByte(single[0]);
                        if (buffer.Length >= 4)
                        {
                            var data = buffer.GetBuffer();
                            var len = (int)buffer.Length;
                            if (data[len - 4] == '\r' && data[len - 3] == '\n'
                                && data[len - 2] == '\r' && data[len - 1] == '\n')
                                break;
                        }
                    }
                    return Encoding.ASCII.GetString(buffer.ToArray());
                }

        private static void SendMaskedClientFrame(NetworkStream stream, byte opcode, bool fin, byte[] payload)
                {
                    var mask = new byte[] { 0x37, 0xFA, 0x21, 0x3D };
                    var first = (byte)((fin ? 0x80 : 0x00) | (opcode & 0x0F));
                    var length = payload.Length;
                    using var frame = new MemoryStream();
                    frame.WriteByte(first);
                    if (length < 126)
                    {
                        frame.WriteByte((byte)(0x80 | length));
                    }
                    else
                    {
                        frame.WriteByte(0x80 | 126);
                        frame.WriteByte((byte)((length >> 8) & 0xFF));
                        frame.WriteByte((byte)(length & 0xFF));
                    }
                    frame.Write(mask, 0, 4);
                    for (var i = 0; i < length; i++)
                        frame.WriteByte((byte)(payload[i] ^ mask[i & 3]));

                    var wire = frame.ToArray();
                    stream.Write(wire, 0, wire.Length);
                    stream.Flush();
                }

        private static byte[] ReadServerBinaryPayload(NetworkStream stream, TimeSpan timeout)
                {
                    stream.ReadTimeout = (int)timeout.TotalMilliseconds;
                    var header = ReadExactBytes(stream, 2);
                    var opcode = header[0] & 0x0F;
                    Assert.Equal(0x02, opcode);
                    var payloadLen = header[1] & 0x7F;
                    if (payloadLen == 126)
                    {
                        var ext = ReadExactBytes(stream, 2);
                        payloadLen = (ext[0] << 8) | ext[1];
                    }
                    return ReadExactBytes(stream, payloadLen);
                }

        private static bool WaitUntilClientPublicationCallbackCompleted(
                    ManagedWsBackend backend,
                    int expectedClientCount,
                    TimeSpan timeout)
                {
                    var admissionLockField = typeof(ManagedWsBackend).GetField(
                        "_clientAdmissionLock",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    var publicationsField = typeof(ManagedWsBackend).GetField(
                        "_clientPublications",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    Assert.NotNull(admissionLockField);
                    Assert.NotNull(publicationsField);

                    var admissionLock = admissionLockField.GetValue(backend);
                    var publications = publicationsField.GetValue(backend) as System.Collections.IDictionary;
                    Assert.NotNull(admissionLock);
                    Assert.NotNull(publications);

                    return SpinWait.SpinUntil(() =>
                    {
                        if (backend.GetStatsSnapshot().ActiveClientCount != expectedClientCount)
                            return false;

                        lock (admissionLock)
                        {
                            if (publications.Count != expectedClientCount)
                                return false;

                            foreach (System.Collections.DictionaryEntry entry in publications)
                            {
                                var publication = entry.Value;
                                if (publication == null)
                                    return false;
                                var completedField = publication.GetType().GetField(
                                    "CallbackCompleted",
                                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                                if (completedField == null || !(bool)completedField.GetValue(publication))
                                    return false;
                            }

                            return true;
                        }
                    }, timeout);
                }

        private static byte[] ReadExactBytes(Stream stream, int count)
                {
                    var result = new byte[count];
                    var offset = 0;
                    while (offset < count)
                    {
                        var read = stream.Read(result, offset, count - offset);
                        if (read <= 0)
                            throw new EndOfStreamException("Unexpected EOF while reading WebSocket frame.");
                        offset += read;
                    }
                    return result;
                }

        private sealed class LifecycleCapturingLogger : IFoxgloveLogger
                {
                    public List<string> Warnings { get; } = new List<string>();
                    public List<string> Errors { get; } = new List<string>();

                    void IFoxgloveLogger.LogWarning(string message) => Warnings.Add(message ?? string.Empty);
                    void IFoxgloveLogger.LogError(string message) => Errors.Add(message ?? string.Empty);
                }
    }
}
