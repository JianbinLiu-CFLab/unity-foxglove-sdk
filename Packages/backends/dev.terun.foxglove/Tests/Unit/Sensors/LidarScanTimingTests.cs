// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Numerics;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Sensors.Lidar;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Lidar")]
    public class LidarScanTimingTests
    {
        /// <summary>LiDAR timing, extrinsic composition, scan clock non-finite guards, and diagnostics invalidation separation hold.</summary>
        [Fact]
        public void LidarTimingExtrinsicsScanClockAndDiagnosticsContractsHold()
        {
            Assert.Equal(0.05f, LidarScanTiming.NormalizedOffsetToSeconds(0.5f, 10.0), 6);

            var a = new LidarTIlExtrinsic(new Vector3(1.0f, 2.0f, -0.5f), Quaternion.CreateFromYawPitchRoll(0.2f, -0.1f, 0.3f));
            var b = new LidarTIlExtrinsic(new Vector3(-0.2f, 0.7f, 0.4f), Quaternion.CreateFromYawPitchRoll(-0.4f, 0.05f, 0.15f));
            var c = new LidarTIlExtrinsic(new Vector3(0.6f, -0.3f, 1.1f), Quaternion.CreateFromYawPitchRoll(0.1f, 0.25f, -0.2f));
            var id = LidarExtrinsicMath.Compose(a, LidarExtrinsicMath.Invert(a));
            Assert.True(id.TranslationMeters.Length() < 1e-4f);
            Assert.True(Math.Abs(Math.Abs(Quaternion.Dot(id.Rotation, Quaternion.Identity)) - 1f) < 1e-4f);

            var sample = new Vector3(0.25f, -1.5f, 0.75f);
            var leftPt = LidarExtrinsicMath.TransformPoint(LidarExtrinsicMath.Compose(LidarExtrinsicMath.Compose(a, b), c), sample);
            var rightPt = LidarExtrinsicMath.TransformPoint(LidarExtrinsicMath.Compose(a, LidarExtrinsicMath.Compose(b, c)), sample);
            Assert.True(Vector3.Distance(leftPt, rightPt) < 1e-4f);

            var clock = new VirtualLidarScanClock();
            Assert.True(clock.EnsureInitialized(10.0, _ => 1_000_000_000UL));
            Assert.Equal(1_000_000_000UL, clock.GetScanStartUnixNs(double.NaN));
            Assert.Equal(1_000_000_000UL, clock.GetScanStartUnixNs(double.PositiveInfinity));
            Assert.Equal(1_250_000_000UL, clock.GetScanStartUnixNs(10.25));

            var diagnostics = new LidarScanDiagnostics();
            LidarScanDiagnosticSnapshot snapshot = default;
            for (var i = 0; i < 59; i++)
                Assert.False(diagnostics.Record(true, i, 1, 1, 0.1, 0.0, 0.0, false, false, 1.0f, out snapshot));
            Assert.True(diagnostics.Record(true, 60, 1, 0, 0.1, 0.0, 0.0, false, true, 1.0f, out snapshot));
            Assert.Equal(0, snapshot.TimingOverruns);
            Assert.Equal(1, snapshot.ProfileInvalidations);
        }
    }
}
