// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/Terun
// Purpose: Extracted from TerunRos2SubscriptionHub.cs (TerunRos2ApplyIsolation, TerunRos2ApplyRateGate, TerunRos2BoundedRetryGate).

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Collections.Concurrent;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.Profiling;
using UnityEngine;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    internal static class TerunRos2ApplyIsolation
    {
        internal static bool TryRun(
            ITerunRos2HostBinding binding,
            long generation,
            out Exception failure)
            => TryRun(
                binding,
                generation,
                (double)System.Diagnostics.Stopwatch.GetTimestamp()
                / System.Diagnostics.Stopwatch.Frequency,
                out failure);

        internal static bool TryRun(
            ITerunRos2HostBinding binding,
            long generation,
            double nowSeconds,
            out Exception failure)
        {
            if (binding == null)
                throw new ArgumentNullException(nameof(binding));
            failure = null;
            try
            {
                return binding is ITerunRos2TimedHostBinding timed
                    ? timed.TryApplyLatest(generation, nowSeconds)
                    : binding.TryApplyLatest(generation);
            }
            catch (Exception exception) when (
                TerunRos2NativeExceptionPolicy.IsRecoverable(exception))
            {
                binding.RecordApplyFailure(exception);
                failure = exception;
                return false;
            }
        }
    }

    internal sealed class TerunRos2ApplyRateGate
    {
        private readonly double _periodSeconds;
        private double _nextAllowedAt = double.NegativeInfinity;

        internal TerunRos2ApplyRateGate(double rateLimitHz)
        {
            if (double.IsNaN(rateLimitHz)
                || double.IsInfinity(rateLimitHz)
                || rateLimitHz <= 0d)
                throw new ArgumentOutOfRangeException(nameof(rateLimitHz));
            _periodSeconds = 1.0 / rateLimitHz;
        }

        internal bool TryAcquire(double nowSeconds)
        {
            if (double.IsNaN(nowSeconds) || double.IsInfinity(nowSeconds))
                return false;
            if (nowSeconds + 1e-12 < _nextAllowedAt)
                return false;
            _nextAllowedAt = nowSeconds + _periodSeconds;
            return true;
        }

        internal bool TryExecute(double nowSeconds, Func<bool> apply)
        {
            if (apply == null)
                throw new ArgumentNullException(nameof(apply));
            if (double.IsNaN(nowSeconds) || double.IsInfinity(nowSeconds)
                || nowSeconds + 1e-12 < _nextAllowedAt)
                return false;
            if (!apply())
                return false;
            _nextAllowedAt = nowSeconds + _periodSeconds;
            return true;
        }

        internal bool IsAllowed(double nowSeconds)
            => !double.IsNaN(nowSeconds)
               && !double.IsInfinity(nowSeconds)
               && nowSeconds + 1e-12 >= _nextAllowedAt;

        internal void MarkApplied(double nowSeconds)
        {
            if (!IsAllowed(nowSeconds))
                throw new InvalidOperationException("Apply-rate permit is not currently available.");
            _nextAllowedAt = nowSeconds + _periodSeconds;
        }
    }

    internal sealed class TerunRos2BoundedRetryGate
    {
        private readonly int _maximumBurstAttempts;
        private readonly double _cooldownSeconds;
        private int _failuresInBurst;
        private double _retryAt = double.NegativeInfinity;

        internal TerunRos2BoundedRetryGate(int maximumBurstAttempts, double cooldownSeconds)
        {
            if (maximumBurstAttempts < 1)
                throw new ArgumentOutOfRangeException(nameof(maximumBurstAttempts));
            if (cooldownSeconds < 0 || double.IsNaN(cooldownSeconds) || double.IsInfinity(cooldownSeconds))
                throw new ArgumentOutOfRangeException(nameof(cooldownSeconds));
            _maximumBurstAttempts = maximumBurstAttempts;
            _cooldownSeconds = cooldownSeconds;
        }

        internal bool TryBegin(double nowSeconds)
            => !double.IsNaN(nowSeconds)
               && !double.IsInfinity(nowSeconds)
               && nowSeconds >= _retryAt;

        internal void RecordFailure(double nowSeconds)
        {
            _failuresInBurst++;
            if (_failuresInBurst < _maximumBurstAttempts)
                return;
            _failuresInBurst = 0;
            _retryAt = nowSeconds + _cooldownSeconds;
        }

        internal void RecordSuccess()
        {
            _failuresInBurst = 0;
            _retryAt = double.NegativeInfinity;
        }
    }
}
#endif
