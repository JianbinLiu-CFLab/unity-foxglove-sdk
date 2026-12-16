// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using System.IO;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Xunit;

namespace Unity.FoxgloveSDK.Rerun.UnitTests
{
    public sealed class RerunMappingIngressByteBudgetTests
    {
        [Fact]
        public void DefaultBurstAndRefillBoundWideFramesBeforeReadingFields()
        {
            const int frameBytes = 4 * 1024 * 1024;
            long now = 0;
            var output = new RerunTransportSession(12, "burst", Path.Combine(Path.GetTempPath(), "burst.rrd"),
                16, 16 * 1024 * 1024L, 5000, ingressPointBudget: new RerunIngressPointBudget(clock: () => now));
            try
            {
                var sessions = new IFoxRunTransportSession[] { output };
                using var snapshot = new FoxRunTransportSessionSnapshot(12, sessions, null, sessions);
                var router = ByteBudgetRouter();
                using var full = WideReturn(frameBytes);
                using var probe = new PackedPointCloudFrame(101, "laser", 1, 1, new UnreadableLayout(),
                    frameBytes, full.Data, true, "/points");
                Assert.True(router.Publish(snapshot, full, frameBytes).AllAccepted);
                Assert.True(router.Publish(snapshot, full, frameBytes).AllAccepted);
                Assert.Equal(1, router.Publish(snapshot, probe, frameBytes).Rejected);
                now = Stopwatch.Frequency / 8;
                Assert.Equal(1, router.Publish(snapshot, probe, frameBytes).Rejected);
                now = Stopwatch.Frequency / 4;
                Assert.True(router.Publish(snapshot, full, frameBytes).AllAccepted);
                Assert.Equal(1, router.Publish(snapshot, probe, frameBytes).Rejected);
                snapshot.Dispose();
                Assert.Equal(new long[] { 0, 1, 2 },
                    RerunIngressRecording.Decode(output.RecordingPath).ConvertAll(row => row.Tick));
            }
            finally
            {
                output.Dispose();
                File.Delete(output.RecordingPath);
            }
        }

        private sealed class UnreadableLayout : System.Collections.Generic.IReadOnlyList<PointCloudPackedField>
        {
            public int Count => throw new InvalidOperationException("Unexpected field copy.");
            public PointCloudPackedField this[int index] => throw new InvalidOperationException();
            public System.Collections.Generic.IEnumerator<PointCloudPackedField> GetEnumerator()
                => throw new InvalidOperationException();
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }

        [Fact]
        public void SharedAdmissionAccountsForAllBytesBeforeCopyingWideReturns()
        {
            long now = 0;
            var output = new RerunTransportSession(12, "wide", Path.Combine(Path.GetTempPath(), "wide.rrd"),
                16, 1048576L, 5000, ingressPointBudget: new RerunIngressPointBudget(4, 8, () => now));
            try
            {
                var sessions = new IFoxRunTransportSession[] { output };
                using var snapshot = new FoxRunTransportSessionSnapshot(12, sessions, null, sessions);
                var first = ByteBudgetRouter();
                var second = ByteBudgetRouter();
                using var oversized = WideReturn(129);
                using var full = WideReturn(128);
                using var half = WideReturn(64);
                using var rounded = WideReturn(65);

                Assert.Equal(1, first.Publish(snapshot, oversized, 256).Rejected);
                Assert.True(first.Publish(snapshot, full, 256).AllAccepted);
                Assert.Equal(1, second.Publish(snapshot, half, 256).Rejected);
                now = (Stopwatch.Frequency + 3) / 4;
                Assert.Equal(1, second.Publish(snapshot, rounded, 256).Rejected);
                Assert.True(second.Publish(snapshot, half, 256).AllAccepted);
                Assert.Equal(1, first.Publish(snapshot, half, 256).Rejected);
                snapshot.Dispose();
                var rows = RerunIngressRecording.Decode(output.RecordingPath);
                Assert.Equal(2, rows.Count);
                Assert.All(rows, row => Assert.Equal(0, row.Tick));
            }
            finally
            {
                output.Dispose();
                File.Delete(output.RecordingPath);
            }
        }

        private static FoxRunIngressRouter ByteBudgetRouter()
            => new FoxRunIngressRouter(new FoxRunTransportId("ros2.native"),
                new FoxRunTransportId("unity2foxglove.r2fu"));

        private static PackedPointCloudFrame WideReturn(int stride)
            => new PackedPointCloudFrame(101, "laser", 1, 1, new[]
            {
                new PointCloudPackedField("x", 0, PointCloudPackedNumericType.Uint8),
                new PointCloudPackedField("y", 1, PointCloudPackedNumericType.Uint8),
                new PointCloudPackedField("z", 2, PointCloudPackedNumericType.Uint8)
            }, (uint)stride, new byte[stride], true, "/points");
    }
}
