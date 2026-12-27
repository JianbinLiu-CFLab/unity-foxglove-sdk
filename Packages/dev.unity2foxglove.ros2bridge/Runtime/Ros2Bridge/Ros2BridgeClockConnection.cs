// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Ros2Bridge
// Purpose: Keep /clock on a connection of its own, away from large messages.

using System;

namespace Unity2Foxglove.Ros2Bridge
{
    /// <summary>
    /// Chooses the connection for <c>/clock</c>. A large message occupies the main connection until the sidecar has
    /// published it, so <c>/clock</c> has a second one. A sidecar without clock sessions gets it on the main one.
    /// </summary>
    internal sealed class Ros2BridgeClockConnection : IDisposable
    {
        private readonly Ros2BridgeRuntime _main;
        private readonly Func<Ros2BridgeClockTransport, Ros2BridgeRuntime> _createRuntime;
        private readonly Action<string> _warn;
        private Ros2BridgeClockTransport _transport;
        private Ros2BridgeRuntime _own;
        private long? _mainOnlySession;
        private string _mainOnlyReason;
        private bool _hasWarned;

        internal Ros2BridgeClockConnection(
            Ros2BridgeRuntime main,
            Func<Ros2BridgeClockTransport, Ros2BridgeRuntime> createRuntime,
            Action<string> warn)
        {
            _main = main;
            _createRuntime = createRuntime;
            _warn = warn;
        }

        /// <summary>True while a connection can take <c>/clock</c>.</summary>
        internal bool IsConnected => _main.IsConnected || _own?.IsConnected == true;

        /// <summary>Gets the connection for the next message.</summary>
        /// <param name="claim">
        /// The claim of the messages so far. It is replaced when the connection changes, but only after the last
        /// message on the old connection has arrived. Otherwise nodes could see the time jump back.
        /// </param>
        /// <returns>False while no connection can take a message. Call this again later.</returns>
        internal bool TrySelect(ref Ros2BridgeClockClaim claim, out Ros2BridgeRuntime runtime)
        {
            runtime = Select();
            if (!runtime.IsConnected)
                return false;
            if (ReferenceEquals(runtime, _main) && !_hasWarned)
            {
                _hasWarned = true;
                _warn("Large messages can delay /clock because it has no connection of its own. " + _mainOnlyReason);
            }
            if (claim != null && !claim.IsReleased && ReferenceEquals(claim.Runtime, runtime))
                return true;
            if (claim?.TryRelease() == false)
                return false;

            claim = new Ros2BridgeClockClaim(runtime);
            return true;
        }

        public void Dispose()
        {
            _own?.Dispose();
            _own = null;
        }

        private Ros2BridgeRuntime Select()
        {
            // The main connection may have reached a newer sidecar since the last refusal.
            var mainSession = _main.GetStatsSnapshot().LastConnectedUnixMs;
            if (_mainOnlySession == mainSession)
                return _main;

            var reason = "Build the sidecar again to get one.";
            if (_own == null)
            {
                _transport = new Ros2BridgeClockTransport();
                _own = _createRuntime(_transport);
                if (_own.TryStart(enabled: true, autoConnect: true, out reason))
                    return _own;
            }
            else if (!_transport.IsRefused)
            {
                return _own;
            }

            Dispose();
            _mainOnlySession = mainSession;
            _mainOnlyReason = reason;
            return _main;
        }
    }
}
