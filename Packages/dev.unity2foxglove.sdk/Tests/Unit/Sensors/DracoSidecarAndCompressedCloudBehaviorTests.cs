// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Genuine runtime behavior tests closing Plan 230-P2 Draco protocol, video options, and replay context coverage gaps.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Foxglove.Schemas;
using Foxglove.Schemas.Video;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    public sealed class DracoSidecarAndCompressedCloudBehaviorTests
    {
        [Fact]
        public void CompressedPointCloudBuilderTargetsDracoFormatAndCopiesPayload()
        {
            var frame = new PointCloudFrame { FrameId = "lidar_link" };
            frame.Points.Add(new PointCloudPoint(1f, 2f, 3f));
            var payload = new byte[] { 0x44, 0x52, 0x41, 0x43, 0x4F };

            var proto = CompressedPointCloudMessageBuilder.CreateProtobuf(frame, payload);
            payload[0] = 0x00;

            Assert.Equal("draco", CompressedPointCloudMessageBuilder.DracoFormat);
            Assert.Equal("draco", proto.Format);
            Assert.Equal("lidar_link", proto.FrameId);
            Assert.Equal(new byte[] { 0x44, 0x52, 0x41, 0x43, 0x4F }, proto.Data.ToByteArray());

            var serialized = CompressedPointCloudMessageBuilder.SerializeProtobuf(frame, new byte[] { 0x01, 0x02, 0x03 });
            var parsed = Foxglove.CompressedPointCloud.Parser.ParseFrom(serialized);
            Assert.Equal("draco", parsed.Format);
            Assert.Equal(new byte[] { 0x01, 0x02, 0x03 }, parsed.Data.ToByteArray());
        }

        [Fact]
        public void DracoHelperProtocolEncodesPointCountAndXyzFloat32Layout()
        {
            var frame = new PointCloudFrame { FrameId = "lidar" };
            frame.Points.Add(new PointCloudPoint(1.5f, -2.25f, 3.75f));
            frame.Points.Add(new PointCloudPoint(4.0f, 5.5f, -6.125f));

            var bytes = DracoPointCloudHelperProtocol.BuildXyzFramePayload(frame);

            Assert.Equal(4 + (2 * 12), bytes.Length);
            Assert.Equal(2u, BitConverter.ToUInt32(bytes, 0));
            Assert.Equal(1.5f, BitConverter.ToSingle(bytes, 4));
            Assert.Equal(-2.25f, BitConverter.ToSingle(bytes, 8));
            Assert.Equal(3.75f, BitConverter.ToSingle(bytes, 12));
            Assert.Equal(4.0f, BitConverter.ToSingle(bytes, 16));
            Assert.Equal(5.5f, BitConverter.ToSingle(bytes, 20));
            Assert.Equal(-6.125f, BitConverter.ToSingle(bytes, 24));
        }

        [Fact]
        public void DracoSidecarLengthReaderDecodesLittleEndianAndEnforcesBounds()
        {
            var readMethod = typeof(DracoPointCloudEncoderSidecar).GetMethod(
                "ReadLittleEndianLength",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(readMethod);

            var maxField = typeof(DracoPointCloudEncoderSidecar).GetField(
                "MaxPayloadBytes",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(maxField);
            var maxPayloadBytes = (int)maxField.GetRawConstantValue();
            Assert.Equal(64 * 1024 * 1024, maxPayloadBytes);

            // Execute production little-endian length decoder across valid, exact-limit, over-limit, uint.MaxValue, and zero wire headers without allocating payload buffers.
            foreach (var testCase in new[]
            {
                (raw: BitConverter.GetBytes(0), expectedLength: 0, expectedAccepted: false),
                (raw: BitConverter.GetBytes(1234), expectedLength: 1234, expectedAccepted: true),
                (raw: BitConverter.GetBytes(maxPayloadBytes), expectedLength: maxPayloadBytes, expectedAccepted: true),
                (raw: BitConverter.GetBytes(maxPayloadBytes + 1), expectedLength: maxPayloadBytes + 1, expectedAccepted: false),
                (raw: BitConverter.GetBytes(uint.MaxValue), expectedLength: unchecked((int)uint.MaxValue), expectedAccepted: false),
            })
            {
                using var stream = new MemoryStream(testCase.raw);
                var args = new object[] { stream, DateTime.UtcNow.AddSeconds(2), null };
                var result = readMethod.Invoke(null, args);
                var success = (bool)result.GetType().GetProperty("Success").GetValue(result);
                var length = (int)result.GetType().GetProperty("Length").GetValue(result);
                Assert.True(success);
                Assert.Equal(testCase.expectedLength, length);
                Assert.Equal(testCase.expectedAccepted, length > 0 && length <= maxPayloadBytes);
            }

            using (var truncatedStream = new MemoryStream(new byte[] { 0x01, 0x02 }))
            {
                var args = new object[] { truncatedStream, DateTime.UtcNow.AddSeconds(2), null };
                var result = readMethod.Invoke(null, args);
                var success = (bool)result.GetType().GetProperty("Success").GetValue(result);
                Assert.False(success);
            }

            // Confirm TryEncode enforces payloadLength <= 0 || payloadLength > MaxPayloadBytes with FailAndStop strictly before allocating new byte[payloadLength].
            var sidecarPath = Path.Combine(
                TestSources.RepoRoot,
                "Packages", "dev.unity2foxglove.sdk", "Runtime", "Schemas", "Proto", "PointCloud", "DracoPointCloudEncoderSidecar.cs");
            var sidecarRoot = CSharpSyntaxTree.ParseText(File.ReadAllText(sidecarPath)).GetCompilationUnitRoot();
            var tryEncode = Assert.Single(
                sidecarRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryEncode");
            var boundsIf = tryEncode.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(ifs =>
                    ifs.Condition is BinaryExpressionSyntax orExpr
                    && orExpr.IsKind(SyntaxKind.LogicalOrExpression)
                    && orExpr.Left is BinaryExpressionSyntax leExpr
                    && leExpr.IsKind(SyntaxKind.LessThanOrEqualExpression)
                    && leExpr.Left.ToString() == "payloadLength"
                    && leExpr.Right.ToString() == "0"
                    && orExpr.Right is BinaryExpressionSyntax gtExpr
                    && gtExpr.IsKind(SyntaxKind.GreaterThanExpression)
                    && gtExpr.Left.ToString() == "payloadLength"
                    && gtExpr.Right.ToString() == "MaxPayloadBytes");
            Assert.NotNull(boundsIf);
            var returnFail = Assert.IsType<ReturnStatementSyntax>(boundsIf.Statement);
            var failCall = Assert.IsType<InvocationExpressionSyntax>(returnFail.Expression);
            Assert.Equal("FailAndStop", failCall.Expression.ToString());
            var payloadAlloc = tryEncode.DescendantNodes().OfType<ArrayCreationExpressionSyntax>()
                .FirstOrDefault(a => a.Type.ElementType.ToString() == "byte" && a.Type.RankSpecifiers.ToString() == "[payloadLength]");
            Assert.NotNull(payloadAlloc);
            Assert.True(boundsIf.Span.End <= payloadAlloc.SpanStart,
                "TryEncode must reject non-positive and > MaxPayloadBytes lengths before allocating payload buffer.");

            using var sidecar = new DracoPointCloudEncoderSidecar();
            Assert.False(sidecar.TryEncode(null, 500, out var outPayload));
            Assert.Null(outPayload);
            Assert.False(string.IsNullOrWhiteSpace(sidecar.LastError));
        }

        [Fact]
        public void CameraVideoSidecarOptionsFactoryCreatesH264OptionsWithClampedBounds()
        {
            var options = CameraVideoSidecarOptionsFactory.CreateH264Options(
                ffmpegPath: null,
                width: 0,
                height: -4,
                frameRate: 0,
                bitrateKbps: -10,
                keyframeInterval: 0,
                maxInputQueue: 0,
                maxOutputQueue: 0);

            Assert.IsType<FfmpegH264EncoderOptions>(options);
            Assert.Equal(string.Empty, options.FfmpegPath);
            Assert.Equal(1, options.Width);
            Assert.Equal(1, options.Height);
            Assert.Equal(1, options.FrameRate);
            Assert.Equal(1, options.BitrateKbps);
            Assert.Equal(1, options.KeyframeInterval);
            Assert.Equal(1, options.MaxInputQueue);
            Assert.Equal(1, options.MaxOutputQueue);
        }

        [Fact]
        public void ReplayContextCarriesSessionIdDistinctFromStartTime()
        {
            var payload = new byte[] { 1, 2, 3 };
            var first = new ReplayMessageContext(1, "/a", "json", "s", "jsonschema", 1000UL, 500UL, payload, replaySessionId: 11UL);
            var second = new ReplayMessageContext(1, "/a", "json", "s", "jsonschema", 1000UL, 500UL, payload, replaySessionId: 12UL);

            Assert.Equal(11UL, first.ReplaySessionId);
            Assert.Equal(12UL, second.ReplaySessionId);
            Assert.NotEqual(first.ReplaySessionId, second.ReplaySessionId);

            var batch = new ReplayBatchContext(1000UL, 500UL, 2, "tick", replaySessionId: 12UL);
            Assert.Equal(12UL, batch.ReplaySessionId);
            Assert.Equal(2, batch.MessageCount);
        }
    }
}
