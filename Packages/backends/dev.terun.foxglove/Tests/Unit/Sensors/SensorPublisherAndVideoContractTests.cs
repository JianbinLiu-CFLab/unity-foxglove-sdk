// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Behavioral and compiled-IL contracts for sensor publish demand, camera readback policy, and FFmpeg MPEG-TS PTS pairing.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Foxglove.Schemas.Video;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    public sealed class SensorPublisherAndVideoContractTests
    {
        private static readonly OpCode[] SensorSingleByteOpCodes = BuildSensorSingleByteOpCodes();
        private static readonly OpCode[] SensorMultiByteOpCodes = BuildSensorMultiByteOpCodes();

        [Fact]
        public void PointCloudPublishStateCachesPreparedDemandAndResetsCleanly()
        {
            var state = new PointCloudPublishState();

            Assert.False(state.TryGetPreparedDemand(out var initialWs, out var initialProvider));
            Assert.False(initialWs);
            Assert.False(initialProvider);

            state.SetPreparedDemand(publishWebSocket: true, publishProvider: false);
            Assert.True(state.TryGetPreparedDemand(out var ws1, out var provider1));
            Assert.True(ws1);
            Assert.False(provider1);

            state.SetPreparedDemand(publishWebSocket: false, publishProvider: true);
            Assert.True(state.TryGetPreparedDemand(out var ws2, out var provider2));
            Assert.False(ws2);
            Assert.True(provider2);

            state.ClearPreparedDemand();
            Assert.False(state.TryGetPreparedDemand(out var clearedWs, out var clearedProvider));
            Assert.False(clearedWs);
            Assert.False(clearedProvider);

            // Source-driven ownership suppression and one-shot warning gate.
            Assert.False(state.ShouldSuppressTransformFallback(suppressAfterSourceFrames: true));
            state.MarkSourceDriven();
            Assert.True(state.ShouldSuppressTransformFallback(suppressAfterSourceFrames: true));
            Assert.False(state.ShouldSuppressTransformFallback(suppressAfterSourceFrames: false));
            Assert.True(state.ShouldLogTransformFallbackSuppressedWarning());
            Assert.False(state.ShouldLogTransformFallbackSuppressedWarning());

            state.ResetSourceDriven();
            Assert.False(state.ShouldSuppressTransformFallback(suppressAfterSourceFrames: true));
            Assert.True(state.ShouldLogTransformFallbackSuppressedWarning());
        }

        [Fact]
        public void CameraCaptureGenerationPolicyRejectsDestroyedInactiveAndStaleGenerationCallbacks()
        {
            Assert.True(CameraCaptureGenerationPolicy.Accepts(destroyed: false, active: true, callbackGeneration: 5, currentGeneration: 5));
            Assert.False(CameraCaptureGenerationPolicy.Accepts(destroyed: true, active: true, callbackGeneration: 5, currentGeneration: 5));
            Assert.False(CameraCaptureGenerationPolicy.Accepts(destroyed: false, active: false, callbackGeneration: 5, currentGeneration: 5));
            Assert.False(CameraCaptureGenerationPolicy.Accepts(destroyed: false, active: true, callbackGeneration: 4, currentGeneration: 5));
            Assert.False(CameraCaptureGenerationPolicy.Accepts(destroyed: false, active: true, callbackGeneration: 6, currentGeneration: 5));
        }

        [Fact]
        public void CameraAndPointCloudPublisherSourcesExposeProtectedSignatureReadbackBoundsAndGenerationTracking()
        {
            var repoRoot = LocateSensorsRepoRoot();
            var publishersDir = Path.Combine(
                repoRoot, "Packages", "backends", "dev.terun.foxglove", "Runtime", "Schemas", "Proto", "Publishers");

            // 100B-1/2/3: PointCloud publisher keeps PointCloudPublishState demand caching and protected virtual PublishPreparedFrame.
            var pcFiles = Directory.GetFiles(publishersDir, "FoxglovePointCloudPublisher*.cs", SearchOption.TopDirectoryOnly);
            Assert.NotEmpty(pcFiles);
            var pcRoots = pcFiles.Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f)).GetRoot()).ToList();

            Assert.Contains(
                pcRoots.SelectMany(r => r.DescendantNodes().OfType<FieldDeclarationSyntax>()),
                f => string.Equals(f.Declaration.Type.ToString(), "PointCloudPublishState", StringComparison.Ordinal)
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_publishState"));

            var publishPrepared = pcRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Single(m => m.Identifier.ValueText == "PublishPreparedFrame"
                             && m.ParameterList.Parameters.Count == 2);
            var modTexts = publishPrepared.Modifiers.Select(t => t.ValueText).ToHashSet(StringComparer.Ordinal);
            Assert.True(modTexts.Contains("protected") && modTexts.Contains("virtual"));
            Assert.Equal("void", publishPrepared.ReturnType.ToString());
            Assert.Equal(2, publishPrepared.ParameterList.Parameters.Count);
            Assert.Equal("PointCloudFrame", publishPrepared.ParameterList.Parameters[0].Type?.ToString());
            Assert.Equal("ulong", publishPrepared.ParameterList.Parameters[1].Type?.ToString());

            var pcInvocations = pcRoots
                .SelectMany(r => r.DescendantNodes().OfType<InvocationExpressionSyntax>())
                .Select(inv => ExtractSensorInvocationName(inv))
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("SetPreparedPublishDemand", pcInvocations);
            Assert.Contains("ClearPreparedPublishDemand", pcInvocations);
            Assert.Contains("TryGetPreparedPublishDemand", pcInvocations);

            // 57D-1/2/3 + 100C-1..3: Main camera publisher has [SerializeField, Min(1)] _maxPendingReadbacks, clamp >= 1, and generation drain tracking.
            var camFiles = Directory.GetFiles(publishersDir, "FoxgloveCameraPublisher*.cs", SearchOption.TopDirectoryOnly);
            Assert.NotEmpty(camFiles);
            var camRoots = camFiles.Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f)).GetRoot()).ToList();

            var maxReadbacksField = camRoots
                .SelectMany(r => r.DescendantNodes().OfType<FieldDeclarationSyntax>())
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_maxPendingReadbacks"));
            var attrNames = maxReadbacksField.AttributeLists
                .SelectMany(a => a.Attributes)
                .Select(a => a.Name.ToString())
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("SerializeField", attrNames);
            Assert.Contains("Min", attrNames);

            var clampCalls = camRoots
                .SelectMany(r => r.DescendantNodes().OfType<InvocationExpressionSyntax>())
                .Where(inv => ExtractSensorInvocationName(inv) == "Max"
                              && inv.ArgumentList.Arguments.Count == 2
                              && inv.ArgumentList.Arguments[0].ToString() == "1"
                              && inv.ArgumentList.Arguments[1].ToString() == "_maxPendingReadbacks")
                .ToList();
            Assert.NotEmpty(clampCalls);

            AssertCameraGenerationWiring(camRoots, legacy: false);

            var legacyRoot = CSharpSyntaxTree.ParseText(
                File.ReadAllText(Path.Combine(publishersDir, "FoxgloveCompressedVideoCameraPublisher.cs"))).GetRoot();
            AssertCameraGenerationWiring(new[] { legacyRoot }, legacy: true);
        }

        [Fact]
        public void FfmpegH264AndH265SidecarsPairAccessUnitTimestampsViaPtsBearingMpegTs()
        {
            VerifyFfmpegSidecarPtsPairing(
                typeof(FfmpegH264EncoderSidecar),
                streamType: 0x1B,
                decodableAccessUnitA: new byte[] { 0, 0, 0, 1, 0x67, 0x42, 0, 0, 0, 1, 0x68, 0xCE, 0, 0, 0, 1, 0x65, 0x88, 0x01 },
                decodableAccessUnitB: new byte[] { 0, 0, 0, 1, 0x41, 0x9A, 0x02 });

            VerifyFfmpegSidecarPtsPairing(
                typeof(FfmpegH265EncoderSidecar),
                streamType: 0x24,
                decodableAccessUnitA: new byte[] { 0, 0, 0, 1, 0x40, 0x01, 0x01, 0, 0, 0, 1, 0x42, 0x01, 0x01, 0, 0, 0, 1, 0x44, 0x01, 0x01, 0, 0, 0, 1, 0x26, 0x01, 0xAA },
                decodableAccessUnitB: new byte[] { 0, 0, 0, 1, 0x02, 0x01, 0xBB });
        }

        private static void VerifyFfmpegSidecarPtsPairing(
            Type sidecarType,
            byte streamType,
            byte[] decodableAccessUnitA,
            byte[] decodableAccessUnitB)
        {
            var demuxerField = sidecarType.GetField("_mpegTsDemuxer", BindingFlags.Instance | BindingFlags.NonPublic);
            var matcherField = sidecarType.GetField("_timestampMatcher", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(demuxerField);
            Assert.NotNull(matcherField);
            Assert.Equal(typeof(MpegTsVideoDemuxer), demuxerField.FieldType);
            Assert.Equal(typeof(FfmpegTimestampMatcher), matcherField.FieldType);

            // Compiled-IL verification: DrainMpegTs pulls from MpegTsVideoDemuxer and forwards Pts90k to EnqueueAccessUnit(byte[], long),
            // which resolves timestamps via FfmpegTimestampMatcher.TryResolve.
            var drainMethod = sidecarType.GetMethod("DrainMpegTs", BindingFlags.Instance | BindingFlags.NonPublic);
            var enqueuePtsMethod = sidecarType.GetMethod(
                "EnqueueAccessUnit",
                BindingFlags.Instance | BindingFlags.NonPublic,
                null,
                new[] { typeof(byte[]), typeof(long) },
                null);
            Assert.NotNull(drainMethod);
            Assert.NotNull(enqueuePtsMethod);

            var drainCalls = CollectSensorIlCallTargets(drainMethod);
            Assert.Contains(drainCalls, m => m.DeclaringType == typeof(MpegTsVideoDemuxer) && m.Name == nameof(MpegTsVideoDemuxer.TryDequeue));
            Assert.Contains(drainCalls, m => m == enqueuePtsMethod);

            var enqueueCalls = CollectSensorIlCallTargets(enqueuePtsMethod);
            Assert.Contains(enqueueCalls, m => m.DeclaringType == typeof(FfmpegTimestampMatcher) && m.Name == nameof(FfmpegTimestampMatcher.TryResolve));

            // End-to-end behavioral execution on synthetic PTS-bearing MPEG-TS packets.
            using var sidecar = (IDisposable)Activator.CreateInstance(sidecarType);
            var demuxer = new MpegTsVideoDemuxer();
            var matcher = new FfmpegTimestampMatcher();
            matcher.Reset(frameRate: 30);

            const ulong captureNs0 = 1_000_000_000UL;
            const ulong captureNs1 = 1_033_333_333UL;
            matcher.Track(captureNs0);
            matcher.Track(captureNs1);

            demuxerField.SetValue(sidecar, demuxer);
            matcherField.SetValue(sidecar, matcher);

            var tsStream = AssembleSyntheticMpegTs(streamType, new[]
            {
                (pts90k: 0L, payload: decodableAccessUnitA),
                (pts90k: 3000L, payload: decodableAccessUnitB)
            });
            demuxer.Append(tsStream, 0, tsStream.Length);
            demuxer.Flush();

            drainMethod.Invoke(sidecar, null);

            var timestamped = Assert.IsAssignableFrom<ITimestampedCameraVideoEncoderSidecar>(sidecar);
            Assert.True(timestamped.TryDequeueEncodedAccessUnit(out var unit0));
            Assert.Equal(captureNs0, unit0.TimestampNs);
            Assert.Equal(decodableAccessUnitA, unit0.Data);

            Assert.True(timestamped.TryDequeueEncodedAccessUnit(out var unit1));
            Assert.Equal(captureNs1, unit1.TimestampNs);
            Assert.Equal(decodableAccessUnitB, unit1.Data);
            Assert.False(timestamped.TryDequeueEncodedAccessUnit(out _));
        }

        private static void AssertCameraGenerationWiring(
            IReadOnlyList<Microsoft.CodeAnalysis.SyntaxNode> roots,
            bool legacy)
        {
            var fieldNames = roots
                .SelectMany(r => r.DescendantNodes().OfType<FieldDeclarationSyntax>())
                .SelectMany(f => f.Declaration.Variables)
                .Select(v => v.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("_captureGeneration", fieldNames);
            Assert.Contains("_cleanupWhenReadbacksDrain", fieldNames);

            var methods = roots.SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>()).ToList();
            var schedule = methods.Single(m => m.Identifier.ValueText == "LateUpdate");
            var snapshot = schedule.Body.Statements.OfType<LocalDeclarationStatementSyntax>()
                .SelectMany(statement => statement.Declaration.Variables)
                .Single(v => v.Identifier.ValueText == (legacy ? "generation" : "captureIdentity"));
            var generation = legacy
                ? snapshot.Initializer.Value
                : Assert.IsType<ObjectCreationExpressionSyntax>(snapshot.Initializer.Value)
                    .ArgumentList.Arguments[0].Expression;
            Assert.True(SyntaxFactory.AreEquivalent(
                SyntaxFactory.ParseExpression(legacy ? "_captureGeneration" : "Volatile.Read(ref _captureGeneration)"),
                generation));

            var request = schedule.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => SyntaxFactory.AreEquivalent(
                    inv.Expression, SyntaxFactory.ParseExpression("AsyncGPUReadback.Request")));
            Assert.True(snapshot.Span.End < request.SpanStart);
            var callback = Assert.IsType<SimpleLambdaExpressionSyntax>(request.ArgumentList.Arguments.Last().Expression);
            var parameter = callback.Parameter.Identifier.Text;
            var expectedCall = legacy
                ? $"OnReadbackComplete({parameter}, generation, renderUnixNs)"
                : $"OnReadbackComplete({parameter}, captureIdentity)";
            Assert.True(SyntaxFactory.AreEquivalent(SyntaxFactory.ParseExpression(expectedCall), callback.Body));

            var handler = methods.Single(m => m.Identifier.ValueText == "OnReadbackComplete");
            var completion = handler.Body.Statements.OfType<TryStatementSyntax>().Single(t => t.Finally != null);
            AssertReadbackCompletion(completion.Finally.Block, legacy
                ? "CompletePendingReadback()"
                : "CompletePendingReadback(identity.Generation)");
            if (!legacy)
            {
                var scheduling = request.Ancestors().OfType<TryStatementSyntax>().First();
                AssertReadbackCompletion(Assert.Single(scheduling.Catches).Block,
                    "CompletePendingReadback(captureIdentity.Generation)");
            }
        }

        private static void AssertReadbackCompletion(BlockSyntax block, string expectedCall)
        {
            var call = block.Statements.OfType<ExpressionStatementSyntax>()
                .Select(statement => statement.Expression).OfType<InvocationExpressionSyntax>()
                .Single(inv => ExtractSensorInvocationName(inv) == "CompletePendingReadback");
            Assert.True(SyntaxFactory.AreEquivalent(SyntaxFactory.ParseExpression(expectedCall), call));
        }

        private static string ExtractSensorInvocationName(InvocationExpressionSyntax inv)
        {
            if (inv.Expression is IdentifierNameSyntax id)
                return id.Identifier.ValueText;
            if (inv.Expression is MemberAccessExpressionSyntax member)
                return member.Name.Identifier.ValueText;
            return inv.Expression.ToString();
        }

        private static byte[] AssembleSyntheticMpegTs(byte streamType, IReadOnlyList<(long pts90k, byte[] payload)> frames)
        {
            var packets = new List<byte[]>
            {
                BuildSyntheticPsiPacket(0, new byte[] { 0x00, 0xB0, 0x0D, 0x00, 0x01, 0xC1, 0x00, 0x00, 0x00, 0x01, 0xE1, 0x00, 0, 0, 0, 0 }),
                BuildSyntheticPsiPacket(0x0100, new byte[] { 0x02, 0xB0, 0x12, 0x00, 0x01, 0xC1, 0x00, 0x00, 0xE1, 0x01, 0xF0, 0x00, streamType, 0xE1, 0x01, 0xF0, 0x00, 0, 0, 0, 0 })
            };
            foreach (var (pts90k, payload) in frames)
                packets.AddRange(BuildSyntheticPesPackets(0x0101, pts90k, payload));

            var total = new byte[packets.Count * 188];
            for (var i = 0; i < packets.Count; i++)
                Buffer.BlockCopy(packets[i], 0, total, i * 188, 188);
            return total;
        }

        private static byte[] BuildSyntheticPsiPacket(int pid, byte[] section)
        {
            var packet = CreateTsPacketFrame(pid, payloadStart: true);
            packet[4] = 0;
            Buffer.BlockCopy(section, 0, packet, 5, section.Length);
            return packet;
        }

        private static IEnumerable<byte[]> BuildSyntheticPesPackets(int pid, long pts, byte[] payload)
        {
            var header = new byte[14];
            header[2] = 1;
            header[3] = 0xE0;
            var pesLen = 8 + payload.Length;
            header[4] = (byte)(pesLen >> 8);
            header[5] = (byte)pesLen;
            header[6] = 0x80;
            header[7] = 0x80;
            header[8] = 5;
            var masked = pts & ((1L << 33) - 1);
            header[9] = (byte)(0x21 | ((masked >> 29) & 0x0E));
            header[10] = (byte)(masked >> 22);
            header[11] = (byte)(0x01 | ((masked >> 14) & 0xFE));
            header[12] = (byte)(masked >> 7);
            header[13] = (byte)(0x01 | (masked << 1));

            var bytes = new byte[header.Length + payload.Length];
            Buffer.BlockCopy(header, 0, bytes, 0, header.Length);
            Buffer.BlockCopy(payload, 0, bytes, header.Length, payload.Length);

            var offset = 0;
            var first = true;
            while (offset < bytes.Length)
            {
                var packet = CreateTsPacketFrame(pid, payloadStart: first);
                var count = Math.Min(bytes.Length - offset, 184);
                Buffer.BlockCopy(bytes, offset, packet, 4, count);
                offset += count;
                first = false;
                yield return packet;
            }
        }

        private static byte[] CreateTsPacketFrame(int pid, bool payloadStart)
        {
            var packet = new byte[188];
            Array.Fill(packet, (byte)0xFF);
            packet[0] = 0x47;
            packet[1] = (byte)((payloadStart ? 0x40 : 0) | ((pid >> 8) & 0x1F));
            packet[2] = (byte)pid;
            packet[3] = 0x10;
            return packet;
        }

        private static List<MethodBase> CollectSensorIlCallTargets(MethodBase method)
        {
            var body = method.GetMethodBody();
            Assert.NotNull(body);
            var il = body.GetILAsByteArray();
            Assert.NotNull(il);
            var module = method.Module;
            var declaringGenericArgs = method.DeclaringType?.IsGenericType == true ? method.DeclaringType.GetGenericArguments() : Type.EmptyTypes;
            var methodGenericArgs = method is MethodInfo mi && mi.IsGenericMethod ? mi.GetGenericArguments() : Type.EmptyTypes;
            var calls = new List<MethodBase>();
            var offset = 0;
            while (offset < il.Length)
            {
                var code = il[offset++];
                var op = code == 0xFE ? SensorMultiByteOpCodes[il[offset++]] : SensorSingleByteOpCodes[code];
                switch (op.OperandType)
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
                    case OperandType.InlineMethod:
                    {
                        var token = BitConverter.ToInt32(il, offset);
                        offset += 4;
                        if (op == OpCodes.Call || op == OpCodes.Callvirt || op == OpCodes.Newobj || op == OpCodes.Ldftn)
                            calls.Add(module.ResolveMethod(token, declaringGenericArgs, methodGenericArgs));
                        break;
                    }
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
                        throw new InvalidOperationException("Unsupported IL operand type: " + op.OperandType);
                }
            }
            return calls;
        }

        private static OpCode[] BuildSensorSingleByteOpCodes()
        {
            var table = new OpCode[256];
            foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (field.GetValue(null) is OpCode op && op.Size == 1)
                    table[(byte)op.Value] = op;
            }
            return table;
        }

        private static OpCode[] BuildSensorMultiByteOpCodes()
        {
            var table = new OpCode[256];
            foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (field.GetValue(null) is OpCode op && op.Size == 2)
                    table[(byte)(op.Value & 0xFF)] = op;
            }
            return table;
        }

        private static string LocateSensorsRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
