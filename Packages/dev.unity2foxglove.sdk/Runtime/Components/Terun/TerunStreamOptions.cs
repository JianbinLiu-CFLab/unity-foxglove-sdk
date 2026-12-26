// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: Immutable finite bounds for one Terun input stream.

using System;
using Terun;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>Immutable finite bounds captured by a <see cref="TerunStream{T}"/>.</summary>
    public sealed class TerunStreamOptions
    {
        public const int DefaultCapacity = 1024;
        public const double DefaultMaxInputHz = 1000d;
        public const int DefaultMaxBatch = 128;

        public TerunStreamOptions(
            int capacity = DefaultCapacity,
            double maxInputHz = DefaultMaxInputHz,
            int maxBatch = DefaultMaxBatch,
            TerunStreamOverflowPolicy overflow = TerunStreamOverflowPolicy.DropOldest)
        {
            if (capacity <= 0)
                throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be positive.");
            if (double.IsNaN(maxInputHz)
                || double.IsInfinity(maxInputHz)
                || maxInputHz <= 0d)
                throw new ArgumentOutOfRangeException(
                    nameof(maxInputHz),
                    "Maximum input rate must be positive and finite.");
            if (maxBatch <= 0)
                throw new ArgumentOutOfRangeException(nameof(maxBatch), "Maximum batch must be positive.");
            if (overflow != TerunStreamOverflowPolicy.DropOldest
                && overflow != TerunStreamOverflowPolicy.DropNewest)
                throw new ArgumentOutOfRangeException(
                    nameof(overflow),
                    "Only DropOldest and DropNewest are supported.");

            Capacity = capacity;
            MaxInputHz = maxInputHz;
            MaxBatch = maxBatch;
            Overflow = overflow;
        }

        public int Capacity { get; }
        public double MaxInputHz { get; }
        public int MaxBatch { get; }
        public TerunStreamOverflowPolicy Overflow { get; }
    }
}
