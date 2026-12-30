// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Transport
// Purpose: FoxgloveRuntime protobuf CreateDelegate registration test.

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
    public sealed class RuntimeProtobufRegistrationTests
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
                public void FoxgloveRuntimeProtobufRegistrationUsesCreateDelegateWithoutMethodInfoInvoke()
                {
                    var registerMethod = typeof(FoxgloveRuntime).GetMethod(
                        "TryRegisterProtobufSchemas",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    Assert.NotNull(registerMethod);

                    var targets = CollectIlCallTargets(registerMethod);
                    Assert.Contains(
                        targets,
                        method => method.DeclaringType == typeof(Delegate) && method.Name == nameof(Delegate.CreateDelegate));
                    Assert.DoesNotContain(
                        targets,
                        method => typeof(MethodBase).IsAssignableFrom(method.DeclaringType) && method.Name == nameof(MethodBase.Invoke));

                    // Full Unity.FoxgloveSDK.Proto throwing-registration warning behavior is verified unconditionally in
                    // ManagerTransportSecurityEditModeTests.FoxgloveRuntimeLogsNonFatalWarningWhenProtobufSchemaRegistrationThrows.
                    var logger = new LifecycleCapturingLogger();
                    using var transport = new PassiveLifecycleTransport();
                    var throwingRegistry = new ThrowingProtobufSchemaRegistry();

                    using var runtime = new FoxgloveRuntime(transport, new SystemClock(), throwingRegistry, logger);
                    Assert.NotNull(runtime);
                    Assert.Empty(logger.Errors);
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

        private sealed class LifecycleCapturingLogger : IFoxgloveLogger
                {
                    public List<string> Warnings { get; } = new List<string>();
                    public List<string> Errors { get; } = new List<string>();

                    void IFoxgloveLogger.LogWarning(string message) => Warnings.Add(message ?? string.Empty);
                    void IFoxgloveLogger.LogError(string message) => Errors.Add(message ?? string.Empty);
                }

        private sealed class PassiveLifecycleTransport : IFoxgloveTransport
                {
                    private bool _isRunning;
                    bool IFoxgloveTransport.IsRunning => _isRunning;
                    event Action<uint> IFoxgloveTransport.OnClientConnected { add { } remove { } }
                    event Action<uint> IFoxgloveTransport.OnClientDisconnected { add { } remove { } }
                    event Action<uint, string> IFoxgloveTransport.OnTextReceived { add { } remove { } }
                    event Action<uint, byte[]> IFoxgloveTransport.OnBinaryReceived { add { } remove { } }

                    void IFoxgloveTransport.Start(string host, int port) => _isRunning = true;
                    void IFoxgloveTransport.Stop() => _isRunning = false;
                    void IDisposable.Dispose() { }
                    void IFoxgloveTransport.BroadcastText(string json) { }
                    void IFoxgloveTransport.BroadcastBinary(byte[] data) { }
                    void IFoxgloveTransport.SendText(uint clientId, string json) { }
                    void IFoxgloveTransport.SendBinary(uint clientId, byte[] data) { }
                }

        private sealed class ThrowingProtobufSchemaRegistry : ISchemaRegistry
                {
                    void ISchemaRegistry.Register(SchemaEntry entry)
                    {
                        if (string.Equals(entry.Encoding, "protobuf", StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException("injected-schema-failure");
                    }

                    bool ISchemaRegistry.TryGetSchema(string schemaName, out SchemaEntry entry)
                    {
                        entry = default;
                        return false;
                    }
                }
    }
}
