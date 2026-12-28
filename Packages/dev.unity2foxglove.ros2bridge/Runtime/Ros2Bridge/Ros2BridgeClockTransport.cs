// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Ros2Bridge
// Purpose: TCP connection for the clock session of the sidecar.

using System;
using System.Threading;
using Unity2Foxglove.Ros2Bridge.Protocol;

namespace Unity2Foxglove.Ros2Bridge
{
    /// <summary>A connection that offers the <c>clock</c> capability and notices if the sidecar does not know it.</summary>
    internal sealed class Ros2BridgeClockTransport :
        IRos2BridgeSink,
        IRos2BridgeV2SessionTransport,
        IRos2BridgeSessionTransport,
        IRos2BridgeV2OnlyTransport
    {
        private readonly Ros2BridgeTcpClient _client = new Ros2BridgeTcpClient();
        private volatile bool _isRefused;
        private volatile bool _isBusy;
        private volatile bool _hasAnswer;
        private volatile bool _isClosed;
        private volatile bool _hasClockSession;

        /// <summary>When the main connection was established, in Unix time.</summary>
        private long _currentMainSession;

        /// <summary>When the sidecar was last known to support clock sessions, in Unix time.</summary>
        private long _lastSupportUnixMs;

        /// <summary>True after the sidecar closed a connection instead of answering its <c>hello</c>.</summary>
        internal bool IsRefused => _isRefused;

        /// <summary>True while the sidecar explicitly answered <c>hello</c> with <c>busy</c>.</summary>
        internal bool IsBusy => _isBusy;

        public bool IsConnected => _client.IsConnected;

        /// <summary>Associates handshake observations with the active main connection session.</summary>
        internal void SetMainSession(long mainSession)
        {
            var previous = Interlocked.Exchange(ref _currentMainSession, mainSession);
            if (previous != 0 && previous != mainSession)
            {
                _isBusy = false;
                _isRefused = false;
            }
        }

        public void Connect(string host, int port, int timeoutMs)
        {
            _hasAnswer = false;
            _isClosed = false;
            _client.Connect(host, port, timeoutMs);
        }

        public void Send(Ros2BridgeFrame frame, int timeoutMs) => throw new NotSupportedException();

        public void Disconnect()
        {
            _isClosed = true;
            EndClockSession();
            _client.Disconnect();
        }

        public void Dispose()
        {
            _isClosed = true;
            EndClockSession();
            _client.Dispose();
        }

        /// <remarks>The runtime prepares a publisher before it sends a message only for a transport with this method.</remarks>
        byte[] IRos2BridgeV2SessionTransport.ExchangeV2(
            ReadOnlyMemory<byte> request,
            U2R2ProtocolLimits limits,
            int timeoutMs)
            => ((IRos2BridgeV2SessionTransport)_client).ExchangeV2(request, limits, timeoutMs);

        void IRos2BridgeSessionTransport.Close() => Disconnect();

        void IRos2BridgeSessionTransport.BeginV2(U2R2ProtocolLimits limits, int timeoutMs)
            => ((IRos2BridgeSessionTransport)_client).BeginV2(limits, timeoutMs);

        void IRos2BridgeSessionTransport.WriteV2(
            ReadOnlyMemory<byte> wireBytes,
            ReadOnlyMemory<byte> payload,
            U2R2ProtocolLimits limits,
            int timeoutMs)
            => ((IRos2BridgeSessionTransport)_client).WriteV2(wireBytes, payload, limits, timeoutMs);

        byte[] IRos2BridgeSessionTransport.ReadV2(U2R2ProtocolLimits limits, int timeoutMs)
        {
            try
            {
                var frame = ((IRos2BridgeSessionTransport)_client).ReadV2(limits, timeoutMs);
                if (!_hasAnswer)
                {
                    ObserveHelloAnswer(frame, limits);
                    _hasAnswer = true;
                }
                return frame;
            }
            catch (Exception exception) when (!_hasAnswer)
            {
                // A clock session that outlived the start of the main connection belongs to the same sidecar.
                var currentSession = Interlocked.Read(ref _currentMainSession);
                var supportedInCurrentSession =
                    currentSession != 0
                    && Interlocked.Read(ref _lastSupportUnixMs) >= currentSession;
                if (!_isClosed
                    && !(exception is U2R2ProtocolException)
                    && !_isBusy
                    && !supportedInCurrentSession)
                {
                    _isRefused = true;
                }
                throw;
            }
        }

        private void ObserveHelloAnswer(byte[] frame, U2R2ProtocolLimits limits)
        {
            try
            {
                var message = U2R2ProtocolCodec.ParseV2(
                    U2R2ProtocolCodec.DecodeFrame(frame, limits));
                if (message.Operation == U2R2Operation.Busy
                    || string.Equals(message.ErrorCode, "busy", StringComparison.Ordinal))
                {
                    _isBusy = true;
                    _isRefused = false;
                    RecordSupport();
                    return;
                }

                if (message.Operation == U2R2Operation.HelloAck
                    && string.Equals(message.Status, "ok", StringComparison.Ordinal)
                    && HasClockCapability(message))
                {
                    _isBusy = false;
                    _isRefused = false;
                    _hasClockSession = true;
                }
            }
            catch (Exception)
            {
                // Malformed frames are rejected by the v2 session reader without clearing a known busy lease.
            }
        }

        private void EndClockSession()
        {
            if (!_hasClockSession)
                return;

            _hasClockSession = false;
            RecordSupport();
        }

        private void RecordSupport()
            => Interlocked.Exchange(ref _lastSupportUnixMs, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

        private static bool HasClockCapability(U2R2Message message)
        {
            for (var index = 0; index < message.Capabilities.Count; index++)
            {
                if (message.Capabilities[index] == U2R2Capability.Clock)
                    return true;
            }

            return false;
        }
    }
}
