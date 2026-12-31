// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Unity.FoxgloveSDK.Core;

namespace Unity.FoxgloveSDK.Transport
{
    public partial class ManagedWsBackend : IFoxgloveTransport, IPrioritizedFoxgloveTransport, IReplayResettableFoxgloveTransport, IClientDataQueueResettableFoxgloveTransport, IFoxgloveTransportStatsProvider, IOriginGuardedFoxgloveTransport, IFoxgloveTransportCapacityProvider, IDisposable
    {
        /// <summary>Continuously read frames, dispatch text/binary/close/ping, until the stream ends or is canceled.</summary>
        private void ReceiveLoop(uint clientId, WsConnection conn, CancellationToken ct)
        {
            var fragmentedPayload = new MemoryStream();
            var hasFragmentedPayload = false;
            byte fragmentedOpcode = 0;
            var fragmentedBytes = 0;
            var fragmentedFrames = 0;
            var maxFragmentedMessageFrames = ManagedWebSocketOptions.NormalizeMaxFragmentedMessageFrames(
                _options.MaxFragmentedMessageFrames);

            try
            {
                while (!ct.IsCancellationRequested)
                {
                    var frame = conn.ReadFrame(
                        out var readResult,
                        ManagedWebSocketOptions.NormalizeEstablishedIdleTimeoutMs(_options.EstablishedIdleTimeoutMs));
                    if (frame == null)
                    {
                        if (readResult == WsFrameReadResult.ProtocolError)
                            CloseProtocolError(clientId, conn, ProtocolErrorCloseCode);
                        else if (readResult == WsFrameReadResult.InvalidPayloadData)
                            CloseProtocolError(clientId, conn, InvalidPayloadDataCloseCode);
                        else if (readResult == WsFrameReadResult.MessageTooBig)
                            CloseProtocolError(clientId, conn, MessageTooBigCloseCode);
                        break;
                    }

                    if (conn.IsClosing
                        && frame.Opcode != WsOpcode.Close
                        && frame.Opcode != WsOpcode.Ping)
                    {
                        continue;
                    }

                    conn.TouchInboundActivity();
                    switch (frame.Opcode)
                    {
                        case WsOpcode.Text:
                        case WsOpcode.Binary:
                            if (hasFragmentedPayload)
                            {
                                CloseProtocolError(clientId, conn);
                                return;
                            }

                            if (frame.Fin)
                            {
                                if (frame.Opcode == WsOpcode.Text)
                                {
                                    if (!TryDispatchText(clientId, conn, frame.Payload))
                                        return;
                                }
                                else
                                    InvokeBinaryObservers(clientId, frame.Payload);
                                break;
                            }

                            fragmentedOpcode = frame.Opcode;
                            fragmentedPayload.SetLength(0);
                            hasFragmentedPayload = true;
                            fragmentedFrames = 1;
                            if (!TryAppendFragment(fragmentedPayload, frame.Payload, ref fragmentedBytes))
                            {
                                CloseProtocolError(clientId, conn, MessageTooBigCloseCode);
                                return;
                            }
                            break;

                        case WsOpcode.Continuation:
                            if (!hasFragmentedPayload)
                            {
                                CloseProtocolError(clientId, conn);
                                return;
                            }

                            fragmentedFrames++;
                            if (fragmentedFrames > maxFragmentedMessageFrames)
                            {
                                CloseProtocolError(clientId, conn, MessageTooBigCloseCode);
                                return;
                            }

                            if (!TryAppendFragment(fragmentedPayload, frame.Payload, ref fragmentedBytes))
                            {
                                CloseProtocolError(clientId, conn, MessageTooBigCloseCode);
                                return;
                            }

                            if (frame.Fin)
                            {
                                var payload = fragmentedPayload.ToArray();
                                fragmentedPayload.SetLength(0);
                                hasFragmentedPayload = false;
                                fragmentedBytes = 0;
                                fragmentedFrames = 0;

                                if (fragmentedOpcode == WsOpcode.Text)
                                {
                                    if (!TryDispatchText(clientId, conn, payload))
                                        return;
                                }
                                else
                                    InvokeBinaryObservers(clientId, payload);
                                fragmentedOpcode = 0;
                            }
                            break;

                        case WsOpcode.Close:
                            conn.BeginClosing();
                            conn.MarkCloseReceived();
                            if (!conn.CloseFrameSent)
                            {
                                HandleEnqueueResult(clientId, conn, conn.SendClose(), "SendClose");
                                conn.WaitForPendingSends(TimeSpan.FromMilliseconds(CloseDrainTimeoutMs));
                            }
                            return;
                        case WsOpcode.Ping:
                            HandleEnqueueResult(clientId, conn, conn.SendPong(frame.Payload), "SendPong");
                            break;
                    }
                }
            }
            catch (IOException) { }
            catch (Exception ex)
            {
                _logger.LogError($"Receive error client {clientId}: {ex.Message}");
            }
            finally
            {
                fragmentedPayload.Dispose();
                DisconnectClient(clientId, conn);
            }
        }

        private static bool TryAppendFragment(MemoryStream stream, byte[] payload, ref int totalBytes)
        {
            var length = payload?.Length ?? 0;
            if (length > MaxFragmentedMessageBytes - totalBytes)
                return false;

            if (length > 0)
                stream.Write(payload, 0, length);
            totalBytes += length;
            return true;
        }

        private bool TryDispatchText(uint clientId, WsConnection conn, byte[] payload)
        {
            if (!WsFrameCodec.TryDecodeUtf8(payload, 0, payload?.Length ?? 0, out var text))
            {
                CloseProtocolError(clientId, conn, InvalidPayloadDataCloseCode);
                return false;
            }

            InvokeTextObservers(clientId, text);
            return true;
        }

        private void CloseProtocolError(
            uint clientId,
            WsConnection conn,
            ushort statusCode = ProtocolErrorCloseCode)
        {
            conn.BeginClosing();
            HandleEnqueueResult(clientId, conn, conn.SendClose(statusCode), "SendClose");
            conn.WaitForPendingSends(TimeSpan.FromMilliseconds(CloseDrainTimeoutMs));
        }

    }
}
