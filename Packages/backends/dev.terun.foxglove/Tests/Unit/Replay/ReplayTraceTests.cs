// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Replay
// Purpose: FoxgloveReplayTrace 512-line budget enforcement test.

using System;
using Unity.FoxgloveSDK.Core;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    [Trait("Domain", "Replay")]
    public sealed class ReplayTraceTests
    {
        [Fact]
        public void ReplayTraceEnforcesBudgetAndMarksLimitReached()
        {
            var previous = FoxgloveReplayTrace.Enabled;
            try
            {
                FoxgloveReplayTrace.Enabled = true;
                FoxgloveReplayTrace.ResetBudget();
                var emitted = 0;
                string last = null;
                for (var i = 0; i < 600; i++)
                {
                    if (FoxgloveReplayTrace.TryEvent("trace", i.ToString(), out var msg))
                    {
                        emitted++;
                        last = msg;
                    }
                }
                Assert.Equal(512, emitted);
                Assert.Contains("trace limit reached", last, StringComparison.Ordinal);
            }
            finally
            {
                FoxgloveReplayTrace.Enabled = previous;
                FoxgloveReplayTrace.ResetBudget();
            }
        }
    }
}
