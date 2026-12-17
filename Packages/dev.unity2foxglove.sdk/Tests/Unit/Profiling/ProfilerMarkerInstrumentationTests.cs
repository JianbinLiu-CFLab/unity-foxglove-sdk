// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Profiling
// Purpose: Phase151B test entrypoints for profiler marker instrumentation contracts.

using Xunit;

namespace FoxgloveSdk.UnitTests.Profiling
{
    public sealed partial class ProfilerMarkerInstrumentationTests
    {
        [Fact]
        public void Phase151BMarkersUseBoundedLiteralNames()
            => VerifyPhase151BMarkersUseBoundedLiteralNames();

        [Fact]
        public void ProfilerMarkersDoNotUseDynamicNames()
            => VerifyProfilerMarkersDoNotUseDynamicNames();
    }
}
