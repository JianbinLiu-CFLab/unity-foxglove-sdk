// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using UnityEngine;
using Xunit;

namespace Unity.FoxgloveSDK.Rerun.UnitTests
{
    public sealed class RerunMappingCustomTests
    {
        private readonly struct Distance
        {
            public readonly int Millimeters;
            public Distance(int millimeters) => Millimeters = millimeters;
        }

        [Fact]
        public void CustomMapperIsFrozenAtSessionCaptureAndCannotReplaceBuiltIns()
        {
            var host = new GameObject("custom");
            var provider = host.AddComponent<RerunTransportProvider>();
            provider.ConfigureFileOnly("registration", Path.Combine(Path.GetTempPath(), "custom.rrd"), 32, 4, 5000);
            string before = null, after = null;
            try
            {
                Assert.True(provider.TryCaptureSession(7, out var first, out var reason), reason);
                var length = new Distance(1250);
                using (first)
                {
                    var output = Assert.IsType<RerunTransportSession>(first);
                    before = output.RecordingPath;
                    Assert.Throws<ArgumentException>(() => provider.Mappings.RegisterScalar<int>(v => 2));
                    provider.Mappings.RegisterScalar<Distance>(d => d.Millimeters * 0.001);
                    Assert.Throws<ArgumentException>(() => provider.Mappings.RegisterText<Distance>(d => "changed"));
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, length, 1).Rejected);
                }
                Assert.True(provider.TryCaptureSession(8, out var second, out reason), reason);
                using (second)
                {
                    var output = Assert.IsType<RerunTransportSession>(second);
                    after = output.RecordingPath;
                    Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(output, length, 2).Accepted);
                }
                Assert.Empty(RerunIngressRecording.Decode(before));
                var row = Assert.Single(RerunIngressRecording.Decode(after));
                Assert.Equal("telemetry/front", row.Entity);
                Assert.Equal((102L, 2L, 1.25d), (row.Time, row.Tick, row.Scalar));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                if (before != null) File.Delete(before);
                if (after != null) File.Delete(after);
            }
        }
    }
}
