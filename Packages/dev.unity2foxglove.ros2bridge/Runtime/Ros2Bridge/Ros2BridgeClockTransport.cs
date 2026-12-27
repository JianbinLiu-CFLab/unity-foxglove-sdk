// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Ros2Bridge
// Purpose: TCP connection for the clock session of the sidecar.

using System;
using System.IO;
using Unity2Foxglove.Ros2Bridge.Protocol;

namespace Unity2Foxglove.Ros2Bridge
{
    /// <summary>A connection that offers the <c>clock</c> capability and notices if the sidecar does not know it.</summary>
    internal sealed class Ros2BridgeClockTransport :
        IRos2BridgeSink,
        IRos2BridgeV2SessionTransport,
        IRos2BridgeSessionTransport
    {
        private readonly Ros2BridgeTcpClient _client = new Ros2BridgeTcpClient();
        private volatile bool _isRefused;
        private volatile bool _hasAnswer;
        private volatile bool _isClosed;

        /// <summary>True after the sidecar closed a connection instead of answering its <c>hello</c>.</summary>
        internal bool IsRefused => _isRefused;

        public bool IsConnected => _client.IsConnected;

        public void Connect(string host, int port, int timeoutMs)
        {
            // The runtime would now go on with protocol version 1, which has no clock session.
            if (_isRefused)
                throw new IOException("The ROS2 Bridge sidecar does not support a separate /clock connection.");

            _hasAnswer = false;
            _isClosed = false;
            _client.Connect(host, port, timeoutMs);
        }

        public void Send(Ros2BridgeFrame frame, int timeoutMs) => throw new NotSupportedException();

        public void Disconnect()
        {
            _isClosed = true;
            _client.Disconnect();
        }

        public void Dispose()
        {
            _isClosed = true;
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
                _hasAnswer = true;
                return frame;
            }
            catch (Exception exception) when (
                !_hasAnswer && !_isClosed && !(exception is U2R2ProtocolException))
            {
                _isRefused = true;
                throw;
            }
        }
    }
}
