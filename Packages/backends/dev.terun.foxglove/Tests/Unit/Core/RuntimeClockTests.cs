// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    [Trait("Domain", "Core")]
    public sealed class RuntimeClockTests
    {
        /// <summary>
        /// Two consecutive calls to <c>NowUnixTimeNs</c> must return
        /// monotonically non-decreasing values.
        /// </summary>
        [Fact]
        public void NowUnixTimeNsMonotonic()
        {
            var t1 = FoxgloveTimeUtil.NowUnixTimeNs();
            var t2 = FoxgloveTimeUtil.NowUnixTimeNs();
            Assert.True(t2 >= t1, "NowUnixTimeNs is monotonic (non-decreasing)");
        }

        /// <summary>
        /// <c>NowUnixTimeNs</c> must be within 1 second of the system
        /// UTC time converted to nanoseconds.
        /// </summary>
        [Fact]
        public void NowUnixTimeNsInWindow()
        {
            var ns = FoxgloveTimeUtil.NowUnixTimeNs();
            var msNs = (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000UL;
            var diff = msNs > ns ? msNs - ns : ns - msNs;
            // Allow up to 1 second drift between Stopwatch and system time
            Assert.True(diff < 1_000_000_000UL, $"NowUnixTimeNs within 1s of system time (diff={diff}ns)");
        }

        [Fact]
        public void UnixAnchorPreservesSubMillisecondTicks()
        {
            var wallClock = new DateTimeOffset(1970, 1, 1, 1, 0, 1, TimeSpan.FromHours(1)).AddTicks(1234);

            Assert.Equal(1_000_123_400L, FoxgloveTimeUtil.ComputeUnixAnchorNanoseconds(wallClock));
        }

        /// <summary>
        /// <c>SystemClock.NowNs</c> must agree with
        /// <c>FoxgloveTimeUtil.NowUnixTimeNs</c> within 1 second.
        /// </summary>
        [Fact]
        public void SystemClockMatchesFoxgloveTimeUtil()
        {
            var clock = new SystemClock();
            var clockNs = clock.NowNs;
            var utilNs = FoxgloveTimeUtil.NowUnixTimeNs();
            var diff = clockNs > utilNs ? clockNs - utilNs : utilNs - clockNs;
            Assert.True(diff < 1_000_000_000UL, $"SystemClock matches FoxgloveTimeUtil (diff={diff}ns)");
        }
    }
}
