// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using Unity.FoxgloveSDK.Components;

namespace Unity.FoxgloveSDK.Rerun
{
    internal sealed class RerunIngressPointBudget
    {
        internal const int BytesPerPoint = 32;
        internal const int DefaultFrameLimit = 262144;
        internal const int DefaultRate = 1000000;

        private readonly int _capacity;
        private readonly int _pointsPerSecond;
        private readonly Func<long> _clock;
        private long _last;
        private double _available;

        internal RerunIngressPointBudget(int capacity = DefaultFrameLimit, int pointsPerSecond = DefaultRate,
            Func<long> clock = null)
        {
            if (capacity <= 0 || pointsPerSecond <= 0)
                throw new ArgumentException("Rerun ingress point limits must be positive.");
            _capacity = capacity;
            _pointsPerSecond = pointsPerSecond;
            _clock = clock ?? Stopwatch.GetTimestamp;
            _available = capacity;
            _last = _clock();
        }

        internal int Capacity => _capacity;
        internal int PointsPerSecond => _pointsPerSecond;

        internal FoxRunTransportPublishResult TryConsume(int pointCount, int byteCount)
        {
            var cost = Math.Max(pointCount, ((long)byteCount + BytesPerPoint - 1) / BytesPerPoint);
            if (pointCount <= 0 || byteCount <= 0 || cost > _capacity)
                return FoxRunTransportPublishResult.Rejected("Point cloud exceeds the ingress frame limit.");
            var now = _clock();
            var elapsed = now - _last;
            if (elapsed > 0)
            {
                _available = Math.Min(_capacity, _available + (double)elapsed * _pointsPerSecond / Stopwatch.Frequency);
                _last = now;
            }
            if (cost > _available)
                return FoxRunTransportPublishResult.Rejected("Point cloud exceeds the ingress rate limit.");
            _available -= cost;
            return FoxRunTransportPublishResult.Accepted();
        }
    }
}
