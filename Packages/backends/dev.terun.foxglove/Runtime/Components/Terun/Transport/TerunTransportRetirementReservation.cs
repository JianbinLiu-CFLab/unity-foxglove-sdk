// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun/Transport
// Purpose: Extracted from TerunTransportRetirementOwner.cs (TerunTransportRetirementReservation).

using System;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>Preallocated group of atomic worker-retirement reservations.</summary>
    public sealed class TerunTransportRetirementReservation : IDisposable
    {
        private readonly TerunTransportRetirementOwner _owner;
        private readonly ulong _reservationId;
        private readonly int[] _slotIndexes;

        internal TerunTransportRetirementReservation(
            TerunTransportRetirementOwner owner,
            ulong reservationId,
            int[] slotIndexes)
        {
            _owner = owner;
            _reservationId = reservationId;
            _slotIndexes = slotIndexes;
        }

        public int WorkerCount => _slotIndexes.Length;

        public bool TryReturn(int workerIndex)
            => _owner.TryReturn(_reservationId, Slot(workerIndex));

        public bool TryConvertToRetired(
            int workerIndex,
            ITerunDetachedRetirementLease lease,
            string workerIdentity,
            long retainedBytes,
            int retainedResources)
            => _owner.TryConvertToRetired(
                _reservationId,
                Slot(workerIndex),
                lease,
                workerIdentity,
                retainedBytes,
                retainedResources);

        public bool TryCompleteRetired(int workerIndex)
            => _owner.TryCompleteRetired(_reservationId, Slot(workerIndex));

        /// <summary>
        /// Primes thread-local monitor infrastructure before an allocation
        /// assertion; it never changes reservation state.
        /// </summary>
        public void WarmUpTimeoutConversionForCurrentThread() => _owner.WarmUp();

        public void Dispose()
        {
            for (var i = 0; i < _slotIndexes.Length; i++)
                _owner.TryReturn(_reservationId, _slotIndexes[i]);
        }

        private int Slot(int workerIndex)
        {
            if ((uint)workerIndex >= (uint)_slotIndexes.Length)
                throw new ArgumentOutOfRangeException(nameof(workerIndex));
            return _slotIndexes[workerIndex];
        }
    }
}
