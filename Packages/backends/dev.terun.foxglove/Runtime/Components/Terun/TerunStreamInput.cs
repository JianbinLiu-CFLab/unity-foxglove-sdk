// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: The input side of a TerunStream that generated code uses.

using System;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>
    /// Opaque generated-code token for one bounded stream input reservation.
    /// User code cannot manufacture a valid token.
    /// </summary>
    public readonly struct TerunStreamInputReservation
    {
        internal TerunStreamInputReservation(object owner, long identity)
        {
            Owner = owner;
            Identity = identity;
        }

        internal object Owner { get; }
        internal long Identity { get; }
    }

    /// <summary>
    /// Narrow generated-code infrastructure for reserving decode work before
    /// materializing an owned stream sample.
    /// </summary>
    public interface ITerunStreamInputIngress<T>
    {
        bool TryReserveInput(out TerunStreamInputReservation reservation);
        void CancelInput(TerunStreamInputReservation reservation);
        bool CommitOwnedInput(
            TerunStreamInputReservation reservation,
            T value,
            Action<T> disposer);
    }
}
