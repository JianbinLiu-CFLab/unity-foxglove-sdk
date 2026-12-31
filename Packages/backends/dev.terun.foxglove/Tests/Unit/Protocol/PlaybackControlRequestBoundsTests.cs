// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Protocol
// Purpose: PlaybackControl request id cap on decode and before frames reach the runtime queue.

using System.Collections.Generic;
using System.Linq;
using System.Text;
using System;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    /// <summary>PlaybackControl request id length limits on the decode and runtime ingress paths.</summary>
    [Trait("Domain", "Protocol")]
    public sealed class PlaybackControlRequestBoundsTests
    {
        private const uint ClientId = 7;

        private const int ExpectedMaxPlaybackRequestIdBytes = 256;

        [Fact]
        public void PlaybackControlRequestIdAtAndBelowCapDecodes()
        {
            CheckDecodeAccepted(ExpectedMaxPlaybackRequestIdBytes - 1, "134-7A-1: request id below cap decodes");
            CheckDecodeAccepted(ExpectedMaxPlaybackRequestIdBytes, "134-7A-2: request id at cap decodes");
        }

        [Fact]
        public void PlaybackControlRequestIdAboveCapIsRejected()
        {
            var oversized = BuildPlaybackControlFrame(new string('x', ExpectedMaxPlaybackRequestIdBytes + 1));
            var ok = BinaryEncoding.TryDecodePlaybackControlRequest(
                oversized, out _, out _, out _, out _, out var requestId);

            Assert.True(!ok, "134-7B-1: request id above cap is rejected by decoder");
            Assert.True(requestId == null, "134-7B-2: rejected request does not allocate decoded id");
        }

        [Fact]
        public void OversizedPlaybackControlFrameDoesNotReachRuntimeQueue()
        {
            var transport = new Phase134_7FakeTransport();
            var session = CreatePlaybackSession(transport, out var runtime);

            transport.Connect(ClientId);
            transport.ClearBinary();

            transport.Binary(ClientId, BuildPlaybackControlFrame(new string('x', ExpectedMaxPlaybackRequestIdBytes + 1)));
            session.DrainPlaybackControls();

            Assert.True(runtime.AppliedPlaybackControls == 0,
                "134-7C-1: oversized request id is not applied by runtime");
            Assert.True(transport.BinariesFor(ClientId).Count == 0,
                "134-7C-2: oversized request id receives no PlaybackState response");

            transport.Binary(ClientId, BuildPlaybackControlFrame(new string('y', ExpectedMaxPlaybackRequestIdBytes)));
            session.DrainPlaybackControls();

            Assert.True(runtime.AppliedPlaybackControls == 1,
                "134-7C-3: capped request id still reaches runtime");
            Assert.True(DecodePlaybackStateRequestId(transport.BinariesFor(ClientId).Single()).Length
                  == ExpectedMaxPlaybackRequestIdBytes,
                "134-7C-4: capped request id is echoed in PlaybackState");
        }

        private static FoxgloveSession CreatePlaybackSession(
            Phase134_7FakeTransport transport,
            out Phase134_7RuntimeContext runtime)
        {
            var session = new FoxgloveSession("phase134-7", transport);
            runtime = new Phase134_7RuntimeContext();
            runtime.EnablePlayback();
            session.SetRuntimeContext(runtime);
            return session;
        }

        private static void CheckDecodeAccepted(int requestIdLength, string label)
        {
            var frame = BuildPlaybackControlFrame(new string('a', requestIdLength));
            var ok = BinaryEncoding.TryDecodePlaybackControlRequest(
                frame, out var command, out var speed, out var hasSeek, out var seekTimeNs, out var requestId);

            Assert.True(ok, label);
            Assert.True(command == 1, label + " command");
            Assert.True(Math.Abs(speed - 1f) < 0.0001f, label + " speed");
            Assert.True(hasSeek, label + " seek flag");
            Assert.True(seekTimeNs == 1_000_000UL, label + " seek time");
            Assert.True(requestId.Length == requestIdLength, label + " length");
        }

        private static byte[] BuildPlaybackControlFrame(string requestId)
        {
            var id = Encoding.UTF8.GetBytes(requestId ?? string.Empty);
            var frame = new byte[19 + id.Length];
            frame[0] = ClientOpcode.PlaybackControlRequest;
            frame[1] = 1;
            BinaryEncoding.WriteF32LE(frame, 2, 1f);
            frame[6] = 1;
            BinaryEncoding.WriteU64LE(frame, 7, 1_000_000UL);
            BinaryEncoding.WriteU32LE(frame, 15, (uint)id.Length);
            Buffer.BlockCopy(id, 0, frame, 19, id.Length);
            return frame;
        }

        private static string DecodePlaybackStateRequestId(byte[] frame)
        {
            if (frame == null || frame.Length < 19 || frame[0] != ServerOpcode.PlaybackState)
                throw new InvalidOperationException("Not a PlaybackState frame.");

            var idLength = BinaryEncoding.ReadU32LE(frame, 15);
            if (idLength > int.MaxValue || idLength > frame.Length - 19)
                throw new InvalidOperationException("Malformed PlaybackState requestId length.");

            return idLength == 0
                ? string.Empty
                : Encoding.UTF8.GetString(frame, 19, (int)idLength);
        }

        private sealed class Phase134_7RuntimeContext : IRuntimeContext
        {
            public bool PlaybackEnabled { get; private set; }
            public FoxgloveAssetRegistry Assets { get; } = new();
            public int AppliedPlaybackControls { get; private set; }

            /// <summary>
            /// Validation method for EnablePlayback.
            /// </summary>
            public void EnablePlayback() => PlaybackEnabled = true;
            /// <summary>
            /// Validation method for GetPlaybackStartNs.
            /// </summary>
            /// <returns>The value produced by the validation helper.</returns>
            public ulong GetPlaybackStartNs() => 0UL;
            /// <summary>
            /// Validation method for GetPlaybackEndNs.
            /// </summary>
            /// <returns>The value produced by the validation helper.</returns>
            public ulong GetPlaybackEndNs() => 10_000_000UL;
            /// <summary>
            /// Validation method for ApplyPlaybackCommand.
            /// </summary>
            /// <param name="cmd">Playback command requested by the validation case.</param>
            /// <param name="speed">Replay speed multiplier requested by the command.</param>
            /// <param name="hasSeek">Whether the command carries an explicit seek target.</param>
            /// <param name="seekNs">Requested seek timestamp in nanoseconds.</param>
            public void ApplyPlaybackCommand(byte cmd, float speed, bool hasSeek, ulong seekNs) { }
            /// <summary>
            /// Validation method for ReplaySeek.
            /// </summary>
            /// <param name="timeNs">Timestamp in nanoseconds carried by the replay event.</param>
            public void ReplaySeek(ulong timeNs) { }
            /// <summary>
            /// Validation method for ReplayPlay.
            /// </summary>
            public void ReplayPlay() { }
            /// <summary>
            /// Validation method for ReplayPause.
            /// </summary>
            public void ReplayPause() { }
            /// <summary>
            /// Validation method for RequestReplaySubscriberBackfill.
            /// </summary>
            public void RequestReplaySubscriberBackfill() { }

            /// <summary>
            /// Validation method for GetPlaybackState.
            /// </summary>
            /// <param name="didSeek">Whether the replay operation performed a seek.</param>
            /// <param name="requestId">Request identifier associated with the replay response.</param>
            /// <returns>The value produced by the validation helper.</returns>
            public PlaybackClock.PlaybackStateSnapshot GetPlaybackState(bool didSeek, string requestId)
                => State(didSeek, requestId);

            public PlaybackClock.PlaybackStateSnapshot ApplyPlaybackControl(
                byte cmd, float speed, bool hasSeek, ulong seekNs, string requestId)
            {
                AppliedPlaybackControls++;
                return State(hasSeek, requestId);
            }

            private static PlaybackClock.PlaybackStateSnapshot State(bool didSeek, string requestId)
            {
                return new PlaybackClock.PlaybackStateSnapshot
                {
                    Status = 1,
                    CurrentTimeNs = 1_000_000UL,
                    Speed = 1f,
                    DidSeek = didSeek,
                    RequestId = requestId
                };
            }
        }

        private sealed class Phase134_7FakeTransport : IFoxgloveTransport
        {
            private readonly Dictionary<uint, List<byte[]>> _sentBinaries = new();
            private readonly HashSet<uint> _connectedClients = new();

            public bool IsRunning { get; private set; }
            public event Action<uint> OnClientConnected;
            public event Action<uint> OnClientDisconnected { add { } remove { } }
            public event Action<uint, string> OnTextReceived { add { } remove { } }
            public event Action<uint, byte[]> OnBinaryReceived;

            /// <summary>
            /// Validation method for Start.
            /// </summary>
            /// <param name="host">Host address used by the validation client or listener.</param>
            /// <param name="port">TCP port used by the validation client or listener.</param>
            public void Start(string host, int port) => IsRunning = true;
            /// <summary>
            /// Validation method for Stop.
            /// </summary>
            public void Stop() => IsRunning = false;
            /// <summary>
            /// Validation method for Dispose.
            /// </summary>
            public void Dispose() => Stop();
            /// <summary>
            /// Validation method for BroadcastText.
            /// </summary>
            /// <param name="json">JSON payload used by the transport stub.</param>
            public void BroadcastText(string json) { }
            /// <summary>
            /// Validation method for SendText.
            /// </summary>
            /// <param name="clientId">Foxglove client identifier used by the transport stub.</param>
            /// <param name="json">JSON payload used by the transport stub.</param>
            public void SendText(uint clientId, string json) { }

            /// <summary>
            /// Validation method for BroadcastBinary.
            /// </summary>
            /// <param name="data">Binary payload used by the transport stub.</param>
            public void BroadcastBinary(byte[] data)
            {
                foreach (var clientId in _connectedClients)
                    SendBinary(clientId, data);
            }

            /// <summary>
            /// Validation method for SendBinary.
            /// </summary>
            /// <param name="clientId">Foxglove client identifier used by the transport stub.</param>
            /// <param name="data">Binary payload used by the transport stub.</param>
            public void SendBinary(uint clientId, byte[] data)
            {
                if (!_sentBinaries.TryGetValue(clientId, out var frames))
                {
                    frames = new List<byte[]>();
                    _sentBinaries[clientId] = frames;
                }

                frames.Add(data);
            }

            /// <summary>
            /// Validation method for BinariesFor.
            /// </summary>
            /// <param name="clientId">Foxglove client identifier used by the transport stub.</param>
            /// <returns>The value produced by the validation helper.</returns>
            public IReadOnlyList<byte[]> BinariesFor(uint clientId)
                => _sentBinaries.TryGetValue(clientId, out var frames)
                    ? frames
                    : Array.Empty<byte[]>();

            /// <summary>
            /// Validation method for ClearBinary.
            /// </summary>
            public void ClearBinary() => _sentBinaries.Clear();

            /// <summary>
            /// Validation method for Connect.
            /// </summary>
            /// <param name="clientId">Foxglove client identifier used by the transport stub.</param>
            public void Connect(uint clientId)
            {
                _connectedClients.Add(clientId);
                OnClientConnected?.Invoke(clientId);
            }

            /// <summary>
            /// Validation method for Binary.
            /// </summary>
            /// <param name="clientId">Foxglove client identifier used by the transport stub.</param>
            /// <param name="data">Binary payload used by the transport stub.</param>
            public void Binary(uint clientId, byte[] data)
                => OnBinaryReceived?.Invoke(clientId, data);
        }
    }
}
