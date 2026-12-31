// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Ros2Bridge
// Purpose: Bridge-local composition of the bounded U2R2 outbound authority.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using Unity2Foxglove.Ros2Bridge.Protocol;

namespace Unity2Foxglove.Ros2Bridge
{
    internal enum Ros2BridgeOutboundEnqueueDisposition
    {
        Accepted = 1,
        DroppedOldest = 2,
        ReplacedLatest = 3,
        Oversize = 4,
        BackpressureRejected = 5,
        RejectedAfterStop = 6,
        Faulted = 7,
    }

    internal readonly struct Ros2BridgeOutboundCounters
    {
        internal Ros2BridgeOutboundCounters(
            ulong accepted,
            ulong sent,
            ulong dropped,
            ulong replaced,
            ulong oversize,
            ulong backpressureRejected,
            ulong rejectedAfterStop,
            ulong faulted,
            ulong disposalFailures)
        {
            Accepted = accepted;
            Sent = sent;
            Dropped = dropped;
            Replaced = replaced;
            Oversize = oversize;
            BackpressureRejected = backpressureRejected;
            RejectedAfterStop = rejectedAfterStop;
            Faulted = faulted;
            DisposalFailures = disposalFailures;
        }

        internal ulong Accepted { get; }
        internal ulong Sent { get; }
        internal ulong Dropped { get; }
        internal ulong Replaced { get; }
        internal ulong Oversize { get; }
        internal ulong BackpressureRejected { get; }
        internal ulong RejectedAfterStop { get; }
        internal ulong Faulted { get; }
        internal ulong DisposalFailures { get; }
    }

    internal readonly struct Ros2BridgeOutboundCloseResult :
        IEquatable<Ros2BridgeOutboundCloseResult>
    {
        internal Ros2BridgeOutboundCloseResult(
            ulong clearedDataDepth,
            ulong clearedDataBytes)
        {
            ClearedDataDepth = clearedDataDepth;
            ClearedDataBytes = clearedDataBytes;
        }

        internal ulong ClearedDataDepth { get; }
        internal ulong ClearedDataBytes { get; }

        public bool Equals(Ros2BridgeOutboundCloseResult other)
            => ClearedDataDepth == other.ClearedDataDepth
               && ClearedDataBytes == other.ClearedDataBytes;

        public override bool Equals(object obj)
            => obj is Ros2BridgeOutboundCloseResult other
               && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                return ((int)ClearedDataDepth * 397)
                       ^ (int)ClearedDataBytes;
            }
        }
    }

    /// <remarks>Phase192 source sections: AdmissionAndWrites.cs, LifecycleAndAccounting.cs, StateAndConstruction.cs</remarks>
    internal sealed class Ros2BridgeOutboundWriteLease : IDisposable
    {
        private readonly Ros2BridgeOutboundScheduler _owner;
        private readonly Ros2BridgeOutboundScheduler.QueueEntry _entry;
        private U2R2WriteLease _inner;
        private int _settled;

        internal Ros2BridgeOutboundWriteLease(
            Ros2BridgeOutboundScheduler owner,
            U2R2WriteLease inner,
            Ros2BridgeOutboundScheduler.QueueEntry entry)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _entry = entry;
        }

        internal string Token => _inner?.Frame.Token
            ?? _entry?.Token
            ?? string.Empty;

        internal bool IsControl => _entry == null;

        internal U2R2ContractKey ContractKey =>
            _entry == null ? default : _entry.Contract.Key;

        /// <summary>
        /// Encodes a control frame, or what precedes the payload of a data frame in protocol version 1.
        /// The queue already counts the header and the payload, so sending needs no other budget.
        /// </summary>
        internal ReadOnlyMemory<byte> EncodeV1WithoutPayload()
            => _entry == null
                ? _inner?.Frame.Bytes ?? ReadOnlyMemory<byte>.Empty
                : Ros2BridgeFrameWriter.EncodeHeader(_entry.Frame);

        internal ReadOnlyMemory<byte> Payload =>
            _entry?.Frame.PayloadMemory ?? ReadOnlyMemory<byte>.Empty;

        internal Ros2BridgeFrame SourceFrame => _entry?.Frame;

        internal bool RequiresPreparation =>
            _entry != null && _entry.RequiresPreparation;

        internal long EnqueueConnectionGeneration =>
            _entry?.EnqueueConnectionGeneration ?? 0;

        internal bool IsSettled => Volatile.Read(ref _settled) != 0;

        internal bool TryReserveTransient(
            ulong bytes,
            out U2R2ByteLease lease)
        {
            if (Volatile.Read(ref _settled) != 0)
            {
                lease = null;
                return false;
            }
            return _owner.TryReserveTransient(this, bytes, out lease);
        }

        internal bool IsActiveFor(Ros2BridgeOutboundScheduler owner)
            => ReferenceEquals(_owner, owner)
               && Volatile.Read(ref _settled) == 0
               && Volatile.Read(ref _inner) != null;

        internal void Complete()
        {
            var inner = TakeForSettlement();
            _owner.SettleWrite(
                _entry,
                inner,
                sent: true,
                error: null);
        }

        internal void Fault(Exception error)
        {
            if (error == null)
                throw new ArgumentNullException(nameof(error));
            var inner = TakeForSettlement();
            _owner.SettleWrite(
                _entry,
                inner,
                sent: false,
                error);
        }

        internal void Drop()
        {
            if (_entry == null)
            {
                throw new InvalidOperationException(
                    "A ROS 2 Bridge control frame cannot be dropped as publish data.");
            }
            var inner = TakeForSettlement();
            _owner.DropWrite(_entry, inner);
        }

        public void Dispose()
        {
            if (Interlocked.CompareExchange(ref _settled, 1, 0) != 0)
                return;
            var inner = Interlocked.Exchange(ref _inner, null);
            if (inner != null)
                _owner.ReleaseUnsettled(_entry, inner);
        }

        private U2R2WriteLease TakeForSettlement()
        {
            if (Interlocked.CompareExchange(ref _settled, 1, 0) != 0)
            {
                throw new InvalidOperationException(
                    "The ROS 2 Bridge outbound write lease is already settled.");
            }
            return Interlocked.Exchange(ref _inner, null)
                   ?? throw new InvalidOperationException(
                       "The ROS 2 Bridge outbound write lease has no inner lease.");
        }
    }

    internal sealed class Ros2BridgePreparedOutboundEnqueue : IDisposable
    {
        private readonly Ros2BridgeOutboundScheduler _owner;
        private U2R2ByteLease _transientLease;
        private int _settled;

        internal Ros2BridgePreparedOutboundEnqueue(
            Ros2BridgeOutboundScheduler owner,
            Ros2BridgeFrame frame,
            Ros2BridgeFrameMeasurement measurement,
            U2R2ByteLease transientLease)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            Frame = frame ?? throw new ArgumentNullException(nameof(frame));
            Measurement = measurement;
            _transientLease = transientLease
                              ?? throw new ArgumentNullException(nameof(transientLease));
        }

        internal Ros2BridgeFrame Frame { get; }
        internal Ros2BridgeFrameMeasurement Measurement { get; }

        internal U2R2ByteLease TakeForCommit(
            Ros2BridgeOutboundScheduler owner)
        {
            if (!ReferenceEquals(_owner, owner))
            {
                throw new InvalidOperationException(
                    "The prepared ROS 2 Bridge frame belongs to another scheduler.");
            }
            if (Interlocked.CompareExchange(ref _settled, 1, 0) != 0)
            {
                throw new InvalidOperationException(
                    "The prepared ROS 2 Bridge frame is already settled.");
            }
            return Interlocked.Exchange(ref _transientLease, null)
                   ?? throw new InvalidOperationException(
                       "The prepared ROS 2 Bridge frame has no transient lease.");
        }

        public void Dispose()
        {
            if (Interlocked.CompareExchange(ref _settled, 1, 0) != 0)
                return;
            var transientLease =
                Interlocked.Exchange(ref _transientLease, null);
            if (transientLease != null)
                _owner.CancelPrepared(transientLease);
        }
    }

    internal sealed partial class Ros2BridgeOutboundScheduler : IDisposable
    {
        internal sealed class QueueEntry
        {
            internal QueueEntry(
                string token,
                ContractState contract,
                Ros2BridgeFrame frame,
                ulong wireBytes,
                bool requiresPreparation,
                long enqueueConnectionGeneration)
            {
                Token = token;
                Contract = contract;
                Frame = frame;
                WireBytes = wireBytes;
                RequiresPreparation = requiresPreparation;
                EnqueueConnectionGeneration =
                    enqueueConnectionGeneration;
            }

            internal string Token { get; }
            internal ContractState Contract { get; }
            internal Ros2BridgeFrame Frame { get; }
            internal ulong WireBytes { get; }
            internal bool RequiresPreparation { get; }
            internal long EnqueueConnectionGeneration { get; }
        }

        internal sealed class ContractState
        {
            internal ContractState(
                ContractIdentity identity,
                U2R2ContractKey key)
            {
                Identity = identity;
                Key = key;
            }

            internal ContractIdentity Identity { get; }
            internal U2R2ContractKey Key { get; }
            internal LinkedList<QueueEntry> Queue { get; } =
                new LinkedList<QueueEntry>();
            internal CounterState Counters { get; } = new CounterState();
            internal ulong Sequence { get; set; }
        }

        internal sealed class CounterState
        {
            internal ulong Accepted;
            internal ulong Sent;
            internal ulong Dropped;
            internal ulong Replaced;
            internal ulong Oversize;
            internal ulong BackpressureRejected;
            internal ulong RejectedAfterStop;
            internal ulong Faulted;
            internal ulong DisposalFailures;

            internal Ros2BridgeOutboundCounters Snapshot()
                => new Ros2BridgeOutboundCounters(
                    Accepted,
                    Sent,
                    Dropped,
                    Replaced,
                    Oversize,
                    BackpressureRejected,
                    RejectedAfterStop,
                    Faulted,
                    DisposalFailures);
        }

        internal readonly struct ContractIdentity :
            IEquatable<ContractIdentity>
        {
            internal ContractIdentity(Ros2BridgeFrame frame)
            {
                Topic = frame.Topic;
                SchemaName = frame.SchemaName;
                HasQos = frame.Qos.HasValue;
                Qos = frame.Qos.GetValueOrDefault();
            }

            private string Topic { get; }
            private string SchemaName { get; }
            private bool HasQos { get; }
            private TerunResolvedQos Qos { get; }

            public bool Equals(ContractIdentity other)
                => string.Equals(
                       Topic,
                       other.Topic,
                       StringComparison.Ordinal)
                   && string.Equals(
                       SchemaName,
                       other.SchemaName,
                       StringComparison.Ordinal)
                   && HasQos == other.HasQos
                   && (!HasQos || Qos.Equals(other.Qos));

            public override bool Equals(object obj)
                => obj is ContractIdentity other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    var hash = StringComparer.Ordinal.GetHashCode(
                        Topic ?? string.Empty);
                    hash = (hash * 397)
                           ^ StringComparer.Ordinal.GetHashCode(
                               SchemaName ?? string.Empty);
                    hash = (hash * 397) ^ HasQos.GetHashCode();
                    return HasQos
                        ? (hash * 397) ^ Qos.GetHashCode()
                        : hash;
                }
            }
        }

        private readonly object _gate = new object();
        private readonly U2R2ProtocolLimits _limits;
        private readonly U2R2BoundedOutboundScheduler _inner;
        private readonly ulong _sessionGeneration;
        private readonly Dictionary<ContractIdentity, ContractState>
            _contracts =
                new Dictionary<ContractIdentity, ContractState>();
        private readonly Dictionary<string, QueueEntry> _queuedByToken =
            new Dictionary<string, QueueEntry>(StringComparer.Ordinal);
        private readonly CounterState _counters = new CounterState();
        private ulong _lastContractId;
        private ulong _lastToken;
        private bool _closed;
        private Exception _terminalFault;
        private Ros2BridgeOutboundCloseResult _lastCloseResult;

        internal Ros2BridgeOutboundScheduler(
            U2R2ProtocolLimits limits,
            ulong sessionGeneration)
        {
            _limits = limits ?? throw new ArgumentNullException(nameof(limits));
            if (sessionGeneration == 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(sessionGeneration),
                    "The ROS 2 Bridge outbound session generation must be nonzero.");
            }
            if (_limits.FixedFrameBytes != 16)
            {
                throw new ArgumentException(
                    "The ROS 2 Bridge wire format requires a 16-byte fixed header.",
                    nameof(limits));
            }

            _sessionGeneration = sessionGeneration;
            _inner = new U2R2BoundedOutboundScheduler(_limits);
        }

        internal Ros2BridgeOutboundCounters Counters
        {
            get
            {
                lock (_gate)
                    return _counters.Snapshot();
            }
        }

        internal ulong QueuedBytes => _inner.QueuedBytes;
        internal ulong TotalQueuedDepth => _inner.TotalQueuedDepth;
        internal ulong DataQueuedDepth => _inner.DataQueuedDepth;
        internal ulong TransientBytes => _inner.TransientBytes;
        internal ulong InFlightBytes => _inner.InFlightBytes;

        internal bool IsClosed
        {
            get
            {
                lock (_gate)
                    return _closed;
            }
        }

        internal bool IsFaulted
        {
            get
            {
                lock (_gate)
                    return _terminalFault != null;
            }
        }

        internal Exception TerminalFault
        {
            get
            {
                lock (_gate)
                    return _terminalFault;
            }
        }

        internal bool TryGetTerminalState(
            out Exception terminalFault)
        {
            lock (_gate)
            {
                terminalFault = _terminalFault;
                return _closed;
            }
        }

        internal Ros2BridgeOutboundCloseResult LastCloseResult
        {
            get
            {
                lock (_gate)
                    return _lastCloseResult;
            }
        }
    }
}
