// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Ros2Bridge
// Purpose: Keep /clock messages of a stopped Clock Publisher from being sent.

namespace Unity2Foxglove.Ros2Bridge
{
    /// <summary>
    /// Belongs to all messages that a Clock Publisher queues until it stops. After that, another transport can
    /// continue <c>/clock</c>. Nodes would see the time jump back if an older message were still sent.
    /// </summary>
    internal sealed class Ros2BridgeClockClaim
    {
        private readonly object _gate = new object();
        private Ros2BridgeOutboundWriteLease _lastSend;
        private bool _released;

        internal Ros2BridgeClockClaim(Ros2BridgeRuntime runtime = null)
        {
            Runtime = runtime;
        }

        /// <summary>The connection that has the messages.</summary>
        internal Ros2BridgeRuntime Runtime { get; }

        internal bool IsReleased
        {
            get
            {
                lock (_gate)
                    return _released;
            }
        }

        /// <returns>False if the message must be dropped because the claim is released.</returns>
        internal bool TryBeginSend(Ros2BridgeOutboundWriteLease message)
        {
            lock (_gate)
            {
                if (_released)
                    return false;
                _lastSend = message;
                return true;
            }
        }

        /// <summary>Keeps the queued messages from being sent.</summary>
        /// <returns>False while a message is on its way to the sidecar. Call this again later.</returns>
        internal bool TryRelease()
        {
            lock (_gate)
            {
                _released = true;
                return _lastSend == null || _lastSend.IsSettled;
            }
        }
    }
}
