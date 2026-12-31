// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.Reflection;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    [Trait("Domain", "Replay")]
    public sealed class ReplayScanObservationTests
    {
        [Fact]
        public void ReplayEngineExposesPerTickScanObservation()
        {
            var property = typeof(McapReplayEngine).GetProperty(
                "LastTickScannedRecordCount", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.NotNull(property);
        }
    }
}
