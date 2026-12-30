// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: McapDataLoader schema-map reuse and concurrent McapRecorder SHA-256 registration tests.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Emit;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using System;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    [Trait("Domain", "Mcap")]
    public sealed class McapDataLoaderSchemaMapTests
    {
        private static readonly System.Reflection.Emit.OpCode[] ReplaySingleByteOpCodes = BuildReplaySingleByteTable();
        private static readonly System.Reflection.Emit.OpCode[] ReplayMultiByteOpCodes = BuildReplayMultiByteTable();

        private static System.Reflection.Emit.OpCode[] BuildReplaySingleByteTable()
        {
            var table = new System.Reflection.Emit.OpCode[256];
            foreach (var field in typeof(System.Reflection.Emit.OpCodes).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
            {
                if (field.GetValue(null) is System.Reflection.Emit.OpCode op && op.Size == 1)
                    table[(byte)op.Value] = op;
            }
            return table;
        }

        private static System.Reflection.Emit.OpCode[] BuildReplayMultiByteTable()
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
                public void McapDataLoaderSchemaReferenceValidationReusesSchemaMapWithZeroExtraHashSetAllocation()
                {
                    var mcapStream = BuildMcapWithMissingAndPresentSchemas();
                    using var loader = new McapDataLoader(mcapStream);
                    var init = loader.Initialize();

                    var unknownProblem = Assert.Single(
                        init.Problems,
                        p => string.Equals(p.Code, "UnknownSchemaId", StringComparison.Ordinal));
                    Assert.Equal(McapDataLoaderProblemSeverity.Warning, unknownProblem.Severity);

                    var addSchemaMethod = typeof(McapDataLoader).GetMethod(
                        "AddSchemaReferenceProblems",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    Assert.NotNull(addSchemaMethod);

                    // Compiled-IL verification: no HashSet<ushort> instantiation inside AddSchemaReferenceProblems.
                    Assert.DoesNotContain(
                        CollectReplayIlCallTargets(addSchemaMethod),
                        m => m.IsConstructor && m.DeclaringType == typeof(HashSet<ushort>));

                    // Synchronous single-threaded zero-allocation check using a bound delegate (no reflection boxing).
                    var addSchemaDelegate = (Action<McapDataLoaderInitialization>)Delegate.CreateDelegate(
                        typeof(Action<McapDataLoaderInitialization>),
                        loader,
                        addSchemaMethod);
                    var cleanInit = new McapDataLoaderInitialization();
                    cleanInit.Channels.Add(init.Channels.Single(c => c.SchemaId == 1));

                    addSchemaDelegate(cleanInit);
                    var beforeBytes = GC.GetAllocatedBytesForCurrentThread();
                    for (var i = 0; i < 100; i++)
                        addSchemaDelegate(cleanInit);
                    var afterBytes = GC.GetAllocatedBytesForCurrentThread();

                    Assert.Equal(0L, afterBytes - beforeBytes);
                }

        [Fact]
                public void McapRecorderUsesSharedNonThreadStaticSha256SafelyUnderConcurrentSchemaRegistration()
                {
                    var shaField = typeof(McapRecorder).GetField(
                        "SharedSha256",
                        BindingFlags.Static | BindingFlags.NonPublic);
                    var gateField = typeof(McapRecorder).GetField(
                        "Sha256Gate",
                        BindingFlags.Static | BindingFlags.NonPublic);
                    Assert.NotNull(shaField);
                    Assert.NotNull(gateField);
                    Assert.Equal(typeof(SHA256), shaField.FieldType);
                    Assert.False(Attribute.IsDefined(shaField, typeof(ThreadStaticAttribute)));

                    var allShaFields = typeof(McapRecorder)
                        .GetFields(BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                        .Where(f => typeof(SHA256).IsAssignableFrom(f.FieldType))
                        .ToArray();
                    Assert.Single(allShaFields);
                    Assert.All(allShaFields, f => Assert.False(Attribute.IsDefined(f, typeof(ThreadStaticAttribute))));

                    // Concurrent multi-thread schema registration exercises SharedSha256 under Sha256Gate without corruption.
                    var exceptions = new List<Exception>();
                    var exGate = new object();
                    Parallel.For(0, 16, worker =>
                    {
                        try
                        {
                            using var stream = new MemoryStream();
                            using var recorder = new McapRecorder(stream);
                            for (var i = 0; i < 8; i++)
                            {
                                var schemaText = "{\"type\":\"object\",\"id\":" + i + ",\"worker\":" + worker + "}";
                                recorder.AddChannel((uint)(i + 1), "/concurrent/" + i, "json", "schema." + i, "jsonschema", schemaText);
                                recorder.WriteMessage((uint)(i + 1), (ulong)(i + 1) * 1000UL, Encoding.UTF8.GetBytes("{}"));
                            }
                            recorder.Close();
                            Assert.True(stream.Length > 0);
                        }
                        catch (Exception ex)
                        {
                            lock (exGate)
                                exceptions.Add(ex);
                        }
                    });
                    Assert.Empty(exceptions);
                }

        private static MemoryStream BuildMcapWithMissingAndPresentSchemas()
                {
                    var stream = new MemoryStream();
                    var writer = new McapWriter(stream);
                    writer.WriteMagic();
                    writer.WriteHeader("unity", "plan229b-test");
                    writer.WriteSchema(1, "valid.Schema", "jsonschema", Encoding.UTF8.GetBytes("{\"type\":\"object\"}"));
                    writer.WriteChannel(1, 1, "/valid", "json", null);
                    writer.WriteChannel(2, 99, "/missing-schema", "json", null);
                    writer.WriteMessage(1, 1, 1000UL, 1000UL, Encoding.UTF8.GetBytes("{}"));
                    writer.WriteDataEnd(0);
                    var summaryStart = (ulong)stream.Position;
                    writer.WriteSchema(1, "valid.Schema", "jsonschema", Encoding.UTF8.GetBytes("{\"type\":\"object\"}"));
                    writer.WriteChannel(1, 1, "/valid", "json", null);
                    writer.WriteChannel(2, 99, "/missing-schema", "json", null);
                    writer.WriteStatistics(1, 1, 2, 0, 0, 0, 1000UL, 1000UL, new Dictionary<ushort, ulong> { [1] = 1 });
                    writer.WriteFooter(summaryStart, 0, 0);
                    writer.WriteMagic();
                    stream.Position = 0;
                    return stream;
                }

        private static List<MethodBase> CollectReplayIlCallTargets(MethodBase method)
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
                        var code = il[offset++];
                        var opcode = code == 0xFE ? ReplayMultiByteOpCodes[il[offset++]] : ReplaySingleByteOpCodes[code];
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
    }
}
