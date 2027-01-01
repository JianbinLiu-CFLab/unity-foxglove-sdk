// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Protocol
// Purpose: Control reservations and byte/write leases extracted from U2R2OutboundAuthority.cs.

using System;
using System.Threading;

namespace Unity2Foxglove.Ros2Bridge.Protocol
{
    public sealed class U2R2ControlReservation : IDisposable
    {
        private readonly object _gate = new();
        private U2R2BoundedOutboundScheduler _owner;
        private readonly ulong _reservedBytes;
        private bool _settled;

        internal U2R2ControlReservation(
            U2R2BoundedOutboundScheduler owner,
            ulong reservedBytes)
        {
            _owner = owner;
            _reservedBytes = reservedBytes;
        }

        public void Commit(U2R2OutboundFrame frame)
        {
            if (!TryCommitCore(frame, fenceContract: null))
                throw new InvalidOperationException("The control reservation is settled.");
        }

        internal void CommitFenced(
            U2R2OutboundFrame frame,
            U2R2ContractKey fenceContract)
        {
            if (!TryCommitCore(frame, fenceContract))
                throw new InvalidOperationException("The control reservation is settled.");
        }

        public bool TryCommit(U2R2OutboundFrame frame)
            => TryCommitCore(frame, fenceContract: null);

        private bool TryCommitCore(
            U2R2OutboundFrame frame,
            U2R2ContractKey? fenceContract)
        {
            lock (_gate)
            {
                if (_settled || _owner == null)
                    return false;
                _owner.CommitControl(
                    this,
                    frame,
                    _reservedBytes,
                    fenceContract);
                _settled = true;
                _owner = null;
                return true;
            }
        }

        public void Dispose()
            => TryCancel();

        public bool TryCancel()
        {
            lock (_gate)
            {
                if (_settled || _owner == null)
                    return false;
                var owner = _owner;
                owner.CancelControl(_reservedBytes);
                _owner = null;
                _settled = true;
                return true;
            }
        }
    }

    public sealed class U2R2ByteLease : IDisposable
    {
        private Action _release;

        internal U2R2ByteLease(Action release)
        {
            _release = release;
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref _release, null)?.Invoke();
        }
    }

    public sealed class U2R2WriteLease : IDisposable
    {
        private Action _release;

        internal U2R2WriteLease(
            U2R2OutboundFrame frame,
            Action release)
        {
            Frame = frame ?? throw new ArgumentNullException(nameof(frame));
            _release = release;
        }

        public U2R2OutboundFrame Frame { get; }

        public void Dispose()
        {
            Interlocked.Exchange(ref _release, null)?.Invoke();
        }
    }
}
