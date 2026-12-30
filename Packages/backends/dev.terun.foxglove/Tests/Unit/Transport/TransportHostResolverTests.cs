// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Transport
// Purpose: Shared TransportHostResolver bind normalization tests across ManagedWsBackend and certificate distributor.

using System.IO;
using System.Net.Sockets;
using System.Net;
using System.Text;
using System.Threading;
using System;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;

namespace Unity.FoxgloveSDK.UnitTests.Transport
{
    [Trait("Domain", "Transport")]
    public sealed class TransportHostResolverTests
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
                public void ManagedWebSocketAcceptsLocalhostAliasAndResolvesViaSharedHostResolver()
                {
                    var resolved = TransportHostResolver.ResolveBindAddress("localhost");
                    Assert.True(IPAddress.IsLoopback(resolved));

                    var port = ReserveLoopbackPort();
                    using var backend = new ManagedWsBackend();
                    backend.Start("localhost", port);
                    try
                    {
                        Assert.True(backend.IsRunning);
                        using var client = OpenRawWebSocketConnection(port);
                        Assert.True(
                            SpinWait.SpinUntil(() => backend.GetStatsSnapshot().ActiveClientCount == 1, TimeSpan.FromSeconds(3)));
                    }
                    finally
                    {
                        backend.Stop();
                    }
                }

        private static int ReserveLoopbackPort()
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

        private static TcpClient OpenRawWebSocketConnection(int port)
                {
                    var client = new TcpClient { SendTimeout = 2000, ReceiveTimeout = 2000 };
                    client.Connect("127.0.0.1", port);
                    var stream = client.GetStream();
                    WriteWebSocketUpgradeRequest(stream, port);
                    var response = ReadHttpStatusAndHeaders(stream);
                    Assert.StartsWith("HTTP/1.1 101", response, StringComparison.Ordinal);
                    return client;
                }

        private static void WriteWebSocketUpgradeRequest(NetworkStream stream, int port)
                {
                    var key = Convert.ToBase64String(Guid.NewGuid().ToByteArray());
                    var request =
                        "GET / HTTP/1.1\r\n" +
                        "Host: 127.0.0.1:" + port + "\r\n" +
                        "Upgrade: websocket\r\n" +
                        "Connection: Upgrade\r\n" +
                        "Sec-WebSocket-Key: " + key + "\r\n" +
                        "Sec-WebSocket-Version: 13\r\n" +
                        "Sec-WebSocket-Protocol: " + Subprotocol.SdkV1 + "\r\n\r\n";
                    var bytes = Encoding.ASCII.GetBytes(request);
                    stream.Write(bytes, 0, bytes.Length);
                }

        private static string ReadHttpStatusAndHeaders(NetworkStream stream)
                {
                    var buffer = new byte[4096];
                    var offset = 0;
                    while (offset < buffer.Length)
                    {
                        var next = stream.ReadByte();
                        if (next < 0)
                            break;
                        buffer[offset++] = (byte)next;
                        if (offset >= 4
                            && buffer[offset - 4] == '\r'
                            && buffer[offset - 3] == '\n'
                            && buffer[offset - 2] == '\r'
                            && buffer[offset - 1] == '\n')
                            break;
                    }

                    return Encoding.ASCII.GetString(buffer, 0, offset);
                }

        [Fact]
                public void ManagedWsBackendAndCertificateDistributorShareTransportHostResolverBindNormalization()
                {
                    Assert.Equal(IPAddress.Loopback, TransportHostResolver.ResolveBindAddress("localhost"));
                    Assert.Equal(IPAddress.Loopback, TransportHostResolver.ResolveBindAddress("127.0.0.1"));
                    Assert.Equal(IPAddress.IPv6Loopback, TransportHostResolver.ResolveBindAddress("::1"));
                    Assert.Equal(IPAddress.Any, TransportHostResolver.ResolveBindAddress("0.0.0.0"));

                    var wsStart = typeof(ManagedWsBackend).GetMethod(
                        nameof(ManagedWsBackend.Start),
                        BindingFlags.Instance | BindingFlags.Public);
                    var certStart = typeof(FoxgloveCertificateDistributor).GetMethod(
                        nameof(FoxgloveCertificateDistributor.Start),
                        BindingFlags.Instance | BindingFlags.Public);
                    Assert.NotNull(wsStart);
                    Assert.NotNull(certStart);

                    Assert.Contains(
                        CollectIlCallTargets(wsStart),
                        method => method.DeclaringType == typeof(TransportHostResolver)
                                  && method.Name == nameof(TransportHostResolver.ResolveBindAddress));
                    Assert.Contains(
                        CollectIlCallTargets(certStart),
                        method => method.DeclaringType == typeof(TransportHostResolver)
                                  && method.Name == nameof(TransportHostResolver.ResolveBindAddress));

                    var tempCaPath = Path.Combine(
                        Path.GetTempPath(),
                        "u2f-cert-host-resolver-" + Guid.NewGuid().ToString("N") + ".cer");
                    File.WriteAllBytes(tempCaPath, new byte[] { 0x30, 0x82, 0x01, 0x0A });
                    try
                    {
                        var certPort = ReserveEphemeralLoopbackPort();
                        using var distributor = new FoxgloveCertificateDistributor(tempCaPath);
                        distributor.Start("localhost", certPort);
                        Assert.True(distributor.IsRunning);
                        distributor.Stop();
                        Assert.False(distributor.IsRunning);
                    }
                    finally
                    {
                        if (File.Exists(tempCaPath))
                            File.Delete(tempCaPath);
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
}
}
