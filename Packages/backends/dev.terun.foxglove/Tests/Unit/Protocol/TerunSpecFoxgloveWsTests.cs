// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Text.Json;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    /// <summary>Verifies Foxglove WS v1 binary frame encoding, decoding, and rejections against spec vectors.</summary>
    public sealed class TerunSpecFoxgloveWsTests
    {
        [Fact]
        public void AllDeclaredFoxgloveWsVectorsPass()
        {
            var vectors = TerunSpecVectorLoader.LoadActiveVectors("foxglove.ws");
            Assert.NotEmpty(vectors);

            var executed = 0;
            foreach (var vector in vectors)
            {
                var frameType = vector.Input.GetProperty("frameType").GetString();
                switch (vector.Level)
                {
                    case "bytes":
                        AssertServerBytesVector(vector.Id, frameType, vector.Input, vector.Expected);
                        break;
                    case "decoded":
                        AssertClientDecodedVector(vector.Id, frameType, vector.Input, vector.Expected);
                        break;
                    case "reject":
                        AssertRejectVector(vector.Id, frameType, vector.Input);
                        break;
                    default:
                        throw new InvalidOperationException($"Unsupported foxglove.ws level '{vector.Level}' on vector '{vector.Id}'.");
                }

                executed++;
            }

            Assert.Equal(vectors.Count, executed);
            Assert.True(executed > 0);
        }

        private static void AssertServerBytesVector(string id, string frameType, JsonElement input, JsonElement expected)
        {
            byte[] actual;
            switch (frameType)
            {
                case "server.message-data":
                    actual = BinaryEncoding.EncodeServerMessageData(
                        input.GetProperty("subscriptionId").GetUInt32(),
                        TerunSpecVectorLoader.ParseU64String(input, "logTimeNs"),
                        TerunSpecVectorLoader.ParseHex(input.GetProperty("payloadHex").GetString()));
                    break;
                case "server.time":
                    actual = BinaryEncoding.EncodeTime(
                        TerunSpecVectorLoader.ParseU64String(input, "timestampNs"));
                    break;
                case "server.service-call-response":
                    actual = BinaryEncoding.EncodeServerServiceCallResponse(
                        input.GetProperty("serviceId").GetUInt32(),
                        input.GetProperty("callId").GetUInt32(),
                        input.GetProperty("encoding").GetString(),
                        TerunSpecVectorLoader.ParseHex(input.GetProperty("payloadHex").GetString()));
                    break;
                case "server.fetch-asset-response":
                    var requestId = input.GetProperty("requestId").GetUInt32();
                    var status = input.GetProperty("status").GetString();
                    if (string.Equals(status, "success", StringComparison.Ordinal))
                        actual = BinaryEncoding.EncodeFetchAssetResponseSuccess(
                            requestId,
                            TerunSpecVectorLoader.ParseHex(input.GetProperty("payloadHex").GetString()));
                    else if (string.Equals(status, "error", StringComparison.Ordinal))
                        actual = BinaryEncoding.EncodeFetchAssetResponseError(
                            requestId,
                            input.GetProperty("errorMessage").GetString());
                    else
                        throw new InvalidOperationException($"Unsupported fetch-asset-response status '{status}' on vector '{id}'.");
                    break;
                case "server.playback-state":
                    var reqEl = input.GetProperty("requestId");
                    var reqId = reqEl.ValueKind == JsonValueKind.Null ? null : reqEl.GetString();
                    actual = BinaryEncoding.EncodePlaybackState(
                        input.GetProperty("status").GetByte(),
                        TerunSpecVectorLoader.ParseU64String(input, "currentTimeNs"),
                        input.GetProperty("playbackSpeed").GetSingle(),
                        input.GetProperty("didSeek").GetBoolean(),
                        reqId);
                    break;
                default:
                    throw new InvalidOperationException($"Unrecognized server frameType '{frameType}' on vector '{id}'.");
            }

            var expectedHex = expected.GetProperty("hex").GetString();
            var actualHex = Convert.ToHexString(actual).ToLowerInvariant();
            Assert.True(string.Equals(expectedHex, actualHex, StringComparison.Ordinal), $"{id}: expected={expectedHex}, actual={actualHex}");
        }

        private static void AssertClientDecodedVector(string id, string frameType, JsonElement input, JsonElement expected)
        {
            var frame = TerunSpecVectorLoader.ParseHex(input.GetProperty("hex").GetString());
            switch (frameType)
            {
                case "client.message-data":
                    Assert.True(BinaryEncoding.TryDecodeClientMessageData(frame, out var channelId, out var payload), id);
                    Assert.Equal(expected.GetProperty("channelId").GetUInt32(), channelId);
                    Assert.Equal(expected.GetProperty("payloadHex").GetString(), Convert.ToHexString(payload).ToLowerInvariant());
                    break;
                case "client.service-call-request":
                    Assert.True(BinaryEncoding.TryDecodeClientServiceCallRequest(frame, out var serviceId, out var callId, out var encoding, out var reqPayload), id);
                    Assert.Equal(expected.GetProperty("serviceId").GetUInt32(), serviceId);
                    Assert.Equal(expected.GetProperty("callId").GetUInt32(), callId);
                    Assert.Equal(expected.GetProperty("encoding").GetString(), encoding);
                    Assert.Equal(expected.GetProperty("payloadHex").GetString(), Convert.ToHexString(reqPayload).ToLowerInvariant());
                    break;
                case "client.playback-control-request":
                    Assert.True(BinaryEncoding.TryDecodePlaybackControlRequest(frame, out var command, out var speed, out var hasSeek, out var seekTimeNs, out var requestId), id);
                    Assert.Equal(expected.GetProperty("command").GetByte(), command);
                    Assert.Equal(expected.GetProperty("playbackSpeed").GetSingle(), speed);
                    Assert.Equal(expected.GetProperty("hasSeek").GetBoolean(), hasSeek);
                    Assert.Equal(TerunSpecVectorLoader.ParseU64String(expected, "seekTimeNs"), seekTimeNs);
                    Assert.Equal(expected.GetProperty("requestId").GetString(), requestId);
                    break;
                default:
                    throw new InvalidOperationException($"Unrecognized client frameType '{frameType}' on vector '{id}'.");
            }
        }

        private static void AssertRejectVector(string id, string frameType, JsonElement input)
        {
            var frame = TerunSpecVectorLoader.ParseHex(input.GetProperty("hex").GetString());
            switch (frameType)
            {
                case "client.message-data":
                    Assert.False(BinaryEncoding.TryDecodeClientMessageData(frame, out _, out _), id);
                    break;
                case "client.service-call-request":
                    Assert.False(BinaryEncoding.TryDecodeClientServiceCallRequest(frame, out _, out _, out _, out _), id);
                    break;
                case "client.playback-control-request":
                    Assert.False(BinaryEncoding.TryDecodePlaybackControlRequest(frame, out _, out _, out _, out _, out _), id);
                    break;
                default:
                    throw new InvalidOperationException($"Unrecognized reject frameType '{frameType}' on vector '{id}'.");
            }
        }
    }
}
