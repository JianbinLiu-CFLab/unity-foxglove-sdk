// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Ros2Bridge
// Purpose: Keep /clock on a connection of its own, away from large messages.

using System;
using System.Diagnostics;

namespace Unity2Foxglove.Ros2Bridge
{
    /// <summary>Finite state of the dedicated <c>/clock</c> session relative to the main connection.</summary>
    internal enum Ros2BridgeClockConnectionState
    {
        Ready,
        Retrying,
        Busy,
        Unsupported,
    }

    /// <summary>
    /// Chooses the connection for <c>/clock</c>. A large message occupies the main connection until the sidecar has
    /// published it, so <c>/clock</c> has a second one. The main one has <c>/clock</c> while the second one cannot be
    /// established, for example by a sidecar without clock sessions.
    /// </summary>
    internal sealed class Ros2BridgeClockConnection : IDisposable
    {
        private readonly Ros2BridgeRuntime _main;
        private readonly Func<Ros2BridgeClockTransport, Ros2BridgeRuntime> _createRuntime;
        private readonly Action<string> _warn;
        private Ros2BridgeClockTransport _transport;
        private Ros2BridgeRuntime _own;

        /// <summary>Time since the own connection was up.</summary>
        private readonly Stopwatch _wait = new Stopwatch();
        private long _waitSession;
        private long? _mainOnlySession;
        private string _mainReason;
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

        /// <summary>How long <c>/clock</c> waits for its own connection before it uses the main one.</summary>
        internal int MaximumWaitMs { get; set; } = 2000;

        /// <summary>Current connection state evaluated by the most recent selection.</summary>
        internal Ros2BridgeClockConnectionState State { get; private set; } = Ros2BridgeClockConnectionState.Retrying;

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
                _warn("Large messages can delay /clock because it has no connection of its own. " + _mainReason);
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
            _transport = null;
        }

        private Ros2BridgeRuntime Select()
        {
            // The main connection may have reached a newer sidecar since the last refusal.
            var mainSession = _main.GetStatsSnapshot().LastConnectedUnixMs;
            if (_mainOnlySession == mainSession)
            {
                State = Ros2BridgeClockConnectionState.Unsupported;
                return _main;
            }

            var reason = "Build the sidecar again to get one.";
            if (_own == null)
            {
                _transport = new Ros2BridgeClockTransport();
                _transport.SetMainSession(mainSession);
                _own = _createRuntime(_transport);
                if (_own.TryStart(enabled: true, autoConnect: true, out reason))
                {
                    _waitSession = mainSession;
                    _wait.Restart();
                    State = Ros2BridgeClockConnectionState.Retrying;
                    return _own;
                }
            }
            else
            {
                _transport.SetMainSession(mainSession);
                if (!_transport.IsRefused)
                {
                    if (_own.IsConnected)
                    {
                        _waitSession = mainSession;
                        _wait.Restart();
                        State = Ros2BridgeClockConnectionState.Ready;
                        return _own;
                    }

                    if (_transport.IsBusy)
                    {
                        _waitSession = mainSession;
                        _wait.Restart();
                        State = Ros2BridgeClockConnectionState.Busy;
                        return _own;
                    }

                    // Both connections end if the sidecar stops. The main one can come back first.
                    if (_waitSession != mainSession)
                    {
                        _waitSession = mainSession;
                        _wait.Restart();
                    }

                    State = Ros2BridgeClockConnectionState.Retrying;
                    if (_wait.ElapsedMilliseconds < MaximumWaitMs)
                        return _own;

                    _mainReason = "Unity keeps trying to get one. " + _own.GetStatsSnapshot().LastError;
                    if (_transport.IsUnanswered)
                        _mainReason += " Build the sidecar again if it is older than this package.";
                    return _main;
                }
            }

            Dispose();
            _mainOnlySession = mainSession;
            _mainReason = reason;
            State = Ros2BridgeClockConnectionState.Unsupported;
            return _main;
        }
    }
}
