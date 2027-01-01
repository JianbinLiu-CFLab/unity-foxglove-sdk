// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Protocol
// Purpose: Monotonic counter, session identity, and session state machine extracted from U2R2ProtocolModel.cs.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Unity2Foxglove.Ros2Bridge.Protocol
{
    public sealed class U2R2MonotonicCounter
    {
        private ulong _current;

        public U2R2MonotonicCounter(ulong current = 0)
        {
            _current = current;
        }

        public bool IsFaulted { get; private set; }

        public ulong Next()
        {
            if (IsFaulted || _current == ulong.MaxValue)
            {
                IsFaulted = true;
                throw new U2R2ProtocolException(
                    "counter_exhausted",
                    "The U2R2 uint64 identifier counter is exhausted.");
            }

            _current++;
            return _current;
        }
    }

    public sealed class U2R2SessionIdentity
    {
        internal U2R2SessionIdentity(string sessionId, ulong connectionGeneration)
        {
            SessionId = sessionId;
            ConnectionGeneration = connectionGeneration;
        }

        public string SessionId { get; }

        public ulong ConnectionGeneration { get; }
    }

    internal sealed class U2R2SidecarSessionIdentityAllocator
    {
        private readonly U2R2MonotonicCounter _generation;

        public U2R2SidecarSessionIdentityAllocator(ulong currentGeneration = 0)
        {
            _generation = new U2R2MonotonicCounter(currentGeneration);
        }

        public U2R2SessionIdentity Allocate()
        {
            var generation = _generation.Next();
            return new U2R2SessionIdentity(
                Guid.NewGuid().ToString("D"),
                generation);
        }
    }

    public sealed class U2R2SessionStateMachine
    {
        public U2R2Dialect Dialect { get; private set; }

        public U2R2ConnectionState State { get; private set; }
            = U2R2ConnectionState.AwaitingFirstFrame;

        public bool AcquiresDataLease { get; private set; }

        public void AcceptV2(
            U2R2Message hello,
            IEnumerable<U2R2Capability> requiredCapabilities)
        {
            if (hello == null)
                throw new ArgumentNullException(nameof(hello));

            if (State != U2R2ConnectionState.AwaitingFirstFrame)
                ThrowTerminal("dialect_downgrade", "A socket cannot change U2R2 dialect.");

            if (hello.Operation != U2R2Operation.Hello || !hello.IsRequest)
                ThrowTerminal("invalid_frame", "The first U2R2 v2 frame must be hello.");

            var offered = new HashSet<U2R2Capability>(hello.Capabilities);
            var required = requiredCapabilities ?? Array.Empty<U2R2Capability>();
            if (required.Any(capability => !offered.Contains(capability)))
                ThrowTerminal("missing_capability", "A required U2R2 capability was not offered.");

            Dialect = U2R2Dialect.V2;
            State = U2R2ConnectionState.V2Active;
            AcquiresDataLease = true;
        }

        public void AcceptLegacy(U2R2LegacyV1Message firstFrame)
        {
            if (firstFrame == null)
                throw new ArgumentNullException(nameof(firstFrame));

            if (State != U2R2ConnectionState.AwaitingFirstFrame)
                ThrowTerminal("dialect_downgrade", "A socket cannot change U2R2 dialect.");

            Dialect = U2R2Dialect.V1;
            AcquiresDataLease = firstFrame.AcquiresDataLease;
            State = firstFrame.AcquiresDataLease
                ? U2R2ConnectionState.V1Data
                : U2R2ConnectionState.V1Probe;
        }

        public void Fault(string errorCode, string message)
            => ThrowTerminal(errorCode, message);

        private void ThrowTerminal(string errorCode, string message)
        {
            State = U2R2ConnectionState.Terminal;
            AcquiresDataLease = false;
            throw new U2R2ProtocolException(errorCode, message);
        }
    }
}
