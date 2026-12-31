// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun/Transport
// Purpose: Bounded durable ownership for detached provider workers that outlive shutdown.

using System;
using System.Collections.Generic;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>
    /// Process-wide bounded exception to Manager-local ownership. Capacity is
    /// reserved before workers start; timeout converts an existing slot in
    /// place and therefore cannot request or allocate another slot.
    /// </summary>
    public sealed class TerunTransportRetirementOwner
    {
        public const int DefaultCapacity = 16;
        private static readonly TerunTransportRetirementOwner SharedInstance =
            new TerunTransportRetirementOwner(DefaultCapacity);

        private readonly object _gate = new object();
        private readonly Slot[] _slots;
        private readonly Queue<TerunTransportRetirementExitInfo>
            _finalExits;
        private ulong _nextReservation;

        private TerunTransportRetirementOwner(int capacity)
        {
            if (capacity <= 0)
                throw new ArgumentOutOfRangeException(nameof(capacity));
            _slots = new Slot[capacity];
            _finalExits =
                new Queue<TerunTransportRetirementExitInfo>(capacity);
        }

        public static TerunTransportRetirementOwner Shared => SharedInstance;
        public int Capacity => _slots.Length;

        public int OccupiedCount
        {
            get
            {
                lock (_gate)
                {
                    var count = 0;
                    for (var i = 0; i < _slots.Length; i++)
                        if (_slots[i].State != SlotState.Free)
                            count++;
                    return count;
                }
            }
        }

        public int RetiredCount
        {
            get
            {
                lock (_gate)
                {
                    var count = 0;
                    for (var i = 0; i < _slots.Length; i++)
                        if (_slots[i].State == SlotState.Retired
                            || _slots[i].State == SlotState.Completing)
                            count++;
                    return count;
                }
            }
        }

        public bool TryReserve(
            TerunTransportId providerId,
            TerunTransportDirection direction,
            ulong generation,
            int workerCount,
            out TerunTransportRetirementReservation reservation)
            => TryReserveCore(
                providerId,
                direction,
                generation,
                workerCount,
                exclusive: false,
                out reservation);

        /// <summary>
        /// Atomically reserves worker slots and rejects a second reservation
        /// for the same Provider direction while either reservation is active
        /// or retired. This is for transports whose detached worker may still
        /// touch exclusive process or socket state.
        /// </summary>
        public bool TryReserveExclusive(
            TerunTransportId providerId,
            TerunTransportDirection direction,
            ulong generation,
            int workerCount,
            out TerunTransportRetirementReservation reservation)
            => TryReserveCore(
                providerId,
                direction,
                generation,
                workerCount,
                exclusive: true,
                out reservation);

        private bool TryReserveCore(
            TerunTransportId providerId,
            TerunTransportDirection direction,
            ulong generation,
            int workerCount,
            bool exclusive,
            out TerunTransportRetirementReservation reservation)
        {
            if (workerCount <= 0)
                throw new ArgumentOutOfRangeException(nameof(workerCount));
            if (direction != TerunTransportDirection.Publish
                && direction != TerunTransportDirection.Subscribe)
                throw new ArgumentOutOfRangeException(nameof(direction));

            lock (_gate)
            {
                var freeCount = 0;
                for (var i = 0; i < _slots.Length; i++)
                {
                    if (_slots[i].State != SlotState.Free
                        && _slots[i].ProviderId == providerId
                        && _slots[i].Direction == direction
                        && (exclusive || _slots[i].Exclusive))
                    {
                        reservation = null;
                        return false;
                    }
                    if (_slots[i].State == SlotState.Free)
                        freeCount++;
                }
                if (freeCount < workerCount)
                {
                    reservation = null;
                    return false;
                }

                if (_nextReservation == ulong.MaxValue)
                    throw new InvalidOperationException(
                        "Terun transport retirement reservation generation is exhausted.");
                var reservationId = ++_nextReservation;
                var indexes = new int[workerCount];
                var cursor = 0;
                for (var i = 0; i < _slots.Length && cursor < indexes.Length; i++)
                {
                    if (_slots[i].State != SlotState.Free)
                        continue;
                    _slots[i] = Slot.Active(
                        reservationId,
                        providerId,
                        direction,
                        generation,
                        exclusive);
                    indexes[cursor++] = i;
                }

                reservation = new TerunTransportRetirementReservation(
                    this,
                    reservationId,
                    indexes);
                return true;
            }
        }

        public IReadOnlyList<TerunTransportRetirementInfo> CaptureRetired()
        {
            lock (_gate)
            {
                var result = new List<TerunTransportRetirementInfo>();
                var observedAtUtc = DateTime.UtcNow;
                for (var i = 0; i < _slots.Length; i++)
                {
                    ref var slot = ref _slots[i];
                    if (slot.State != SlotState.Retired
                        && slot.State != SlotState.Completing)
                        continue;
                    result.Add(new TerunTransportRetirementInfo(
                        slot.ProviderId,
                        slot.Direction,
                        slot.Generation,
                        slot.WorkerIdentity,
                        slot.RetainedBytes,
                        slot.RetainedResources,
                        slot.RetiredAtUtc,
                        observedAtUtc));
                }

                return result.AsReadOnly();
            }
        }

        /// <summary>
        /// Captures the newest bounded final worker outcomes in completion
        /// order. The history never exceeds retirement capacity.
        /// </summary>
        public IReadOnlyList<TerunTransportRetirementExitInfo>
            CaptureFinalExits()
        {
            lock (_gate)
                return Array.AsReadOnly(_finalExits.ToArray());
        }

        internal static TerunTransportRetirementOwner CreateForTests(int capacity)
            => new TerunTransportRetirementOwner(capacity);

        internal void WarmUp()
        {
            lock (_gate)
            {
                _ = _slots.Length;
            }
        }

        internal bool TryReturn(
            ulong reservationId,
            int slotIndex)
        {
            lock (_gate)
            {
                if (!Owns(slotIndex, reservationId, SlotState.Active))
                    return false;
                _slots[slotIndex] = default;
                return true;
            }
        }

        internal bool TryConvertToRetired(
            ulong reservationId,
            int slotIndex,
            ITerunDetachedRetirementLease lease,
            string workerIdentity,
            long retainedBytes,
            int retainedResources)
        {
            if (lease == null)
                throw new ArgumentNullException(nameof(lease));
            if (string.IsNullOrWhiteSpace(workerIdentity))
                throw new ArgumentException("Worker identity cannot be empty.", nameof(workerIdentity));
            if (retainedBytes < 0)
                throw new ArgumentOutOfRangeException(nameof(retainedBytes));
            if (retainedResources < 0)
                throw new ArgumentOutOfRangeException(nameof(retainedResources));

            lock (_gate)
            {
                if (!Owns(slotIndex, reservationId, SlotState.Active))
                    return false;
                ref var slot = ref _slots[slotIndex];
                slot.State = SlotState.Retired;
                slot.Lease = lease;
                slot.WorkerIdentity = workerIdentity;
                slot.RetainedBytes = retainedBytes;
                slot.RetainedResources = retainedResources;
                slot.RetiredAtUtc = DateTime.UtcNow;
                return true;
            }
        }

        internal bool TryCompleteRetired(
            ulong reservationId,
            int slotIndex)
        {
            ITerunDetachedRetirementLease lease;
            lock (_gate)
            {
                if (!Owns(slotIndex, reservationId, SlotState.Retired))
                    return false;
                lease = _slots[slotIndex].Lease;
                _slots[slotIndex].State = SlotState.Completing;
            }

            Exception failure = null;
            try
            {
                lease.Dispose();
                return true;
            }
            catch (Exception exception)
            {
                failure = exception;
                throw;
            }
            finally
            {
                lock (_gate)
                {
                    if (Owns(slotIndex, reservationId, SlotState.Completing))
                    {
                        RecordFinalExitLocked(
                            _slots[slotIndex],
                            failure,
                            DateTime.UtcNow);
                        _slots[slotIndex] = default;
                    }
                }
            }
        }

        private void RecordFinalExitLocked(
            Slot slot,
            Exception failure,
            DateTime exitedAtUtc)
        {
            if (_finalExits.Count == _slots.Length)
                _finalExits.Dequeue();
            _finalExits.Enqueue(
                new TerunTransportRetirementExitInfo(
                    slot.ProviderId,
                    slot.Direction,
                    slot.Generation,
                    slot.WorkerIdentity,
                    slot.RetainedBytes,
                    slot.RetainedResources,
                    slot.RetiredAtUtc,
                    exitedAtUtc,
                    failure));
        }

        private bool Owns(
            int slotIndex,
            ulong reservationId,
            SlotState requiredState)
            => slotIndex >= 0
               && slotIndex < _slots.Length
               && _slots[slotIndex].ReservationId == reservationId
               && _slots[slotIndex].State == requiredState;

        private enum SlotState : byte
        {
            Free = 0,
            Active = 1,
            Retired = 2,
            Completing = 3
        }

        private struct Slot
        {
            internal SlotState State;
            internal ulong ReservationId;
            internal TerunTransportId ProviderId;
            internal TerunTransportDirection Direction;
            internal ulong Generation;
            internal ITerunDetachedRetirementLease Lease;
            internal string WorkerIdentity;
            internal long RetainedBytes;
            internal int RetainedResources;
            internal DateTime RetiredAtUtc;
            internal bool Exclusive;

            internal static Slot Active(
                ulong reservationId,
                TerunTransportId providerId,
                TerunTransportDirection direction,
                ulong generation,
                bool exclusive)
                => new Slot
                {
                    State = SlotState.Active,
                    ReservationId = reservationId,
                    ProviderId = providerId,
                    Direction = direction,
                    Generation = generation,
                    Exclusive = exclusive
                };
        }
    }
}
