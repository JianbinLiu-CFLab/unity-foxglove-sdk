// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.Camera;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Xunit;

namespace Unity.FoxgloveSDK.Rerun.UnitTests
{
    public sealed class RerunMappingPointCloudBudgetTests
    {
        [Fact]
        public void DefaultPointLimitRejectsBeforeCopyAndPreservesTheNextTick()
        {
            var router = BudgetRouter();
            var host = new UnityEngine.GameObject();
            RerunTransportSession output = null;
            try
            {
                var provider = host.AddComponent<RerunTransportProvider>();
                provider.ConfigureFileOnly("budget", BudgetPath());
                Assert.True(provider.TryCaptureSession(8, out var captured, out var failure), failure);
                output = Assert.IsType<RerunTransportSession>(captured);
                var sessions = new[] { captured };
                using var snapshot = new FoxRunTransportSessionSnapshot(8, sessions, null, sessions);
                var fields = new CountedFields { ForbidRead = true };
                using var large = BudgetCloud(262145, fields);
                var result = router.Publish(snapshot, large, large.Data.Length);
                Assert.Equal(0, fields.Reads);
                Assert.Equal(1, result.Rejected);
                Assert.NotEmpty(router.LastError);
                using var small = BudgetCloud(1, fields);
                provider.enabled = false;
                Assert.Equal(1, router.Publish(snapshot, small, small.Data.Length).Unavailable);
                Assert.Equal(0, fields.Reads);
                provider.enabled = true;
                fields.ForbidRead = false;
                Assert.True(router.Publish(snapshot, small, small.Data.Length).AllAccepted);
                Assert.True(fields.Reads > 0);
                snapshot.Dispose();
                var row = Assert.Single(RerunIngressRecording.Decode(output.RecordingPath));
                Assert.Equal(0, row.Tick);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                output?.Dispose();
                if (output != null)
                    File.Delete(output.RecordingPath);
            }
        }

        [Fact]
        public void RoutersShareRateAndRecoverOnElapsedTimeOnly()
        {
            long now = 0;
            var budget = new RerunIngressPointBudget(4, 8, () => now);
            var output = new RerunTransportSession(8, "budget", BudgetPath(), 16, 1048576L, 5000,
                ingressPointBudget: budget);
            try
            {
                var sessions = new IFoxRunTransportSession[] { output };
                using var snapshot = new FoxRunTransportSessionSnapshot(8, sessions, null, sessions);
                var first = BudgetRouter();
                var second = BudgetRouter();
                var fields = new CountedFields();
                using var full = BudgetCloud(4, fields);
                Assert.True(first.Publish(snapshot, full, 12).AllAccepted);
                var untouched = new CountedFields { ForbidRead = true };
                using var early = BudgetCloud(2, untouched, 1700000000000000123);
                Assert.Equal(1, second.Publish(snapshot, early, 6).Rejected);
                Assert.Equal(0, untouched.Reads);
                var image = new SensorCompressedImageFrame(
                    2, "camera", RerunIngressRecording.Png, "png");
                Assert.True(first.Publish(snapshot, "/camera", image, 256).AllAccepted);
                now = (System.Diagnostics.Stopwatch.Frequency + 3) / 4;
                using var next = BudgetCloud(2, fields, 3);
                Assert.True(second.Publish(snapshot, next, 6).AllAccepted);
                Assert.Equal(1, first.Publish(snapshot, full, 12).Rejected);
                now += System.Diagnostics.Stopwatch.Frequency * 50;
                Assert.True(first.Publish(snapshot, full, 12).AllAccepted);
                Assert.Equal(1, second.Publish(snapshot, next, 6).Rejected);
                snapshot.Dispose();
                var rows = RerunIngressRecording.Decode(output.RecordingPath);
                Assert.Equal(4, rows.Count);
                Assert.Equal("image/png", rows[1].Mime);
                Assert.Equal(6, rows[2].Values.Length);
            }
            finally
            {
                output.Dispose();
                File.Delete(output.RecordingPath);
            }
        }

        [Fact]
        public void QueueRejectionDoesNotBlockOtherReceivers()
        {
            var output = new RerunTransportSession(8, "small", BudgetPath(), 16, 1024L, 5000);
            try
            {
                var router = BudgetRouter();
                var fields = new CountedFields { ForbidRead = true };
                using var cloud = BudgetCloud(33, fields);
                var single = new IFoxRunTransportSession[] { output };
                using var only = new FoxRunTransportSessionSnapshot(8, single, null, single);
                Assert.Equal(1, router.Publish(only, cloud, 99).Rejected);
                Assert.Equal(0, fields.Reads);

                fields.ForbidRead = false;
                var observer = new BudgetObserver();
                var sessions = new IFoxRunTransportSession[] { output, observer };
                using var snapshot = new FoxRunTransportSessionSnapshot(8, sessions, null, sessions);
                var result = router.Publish(snapshot, cloud, 99);
                Assert.Equal(1, result.Rejected);
                Assert.Equal(1, result.Accepted);
                Assert.Equal(3, fields.Reads);
                Assert.Equal(33, observer.Sample.ValidCount);
                Assert.NotSame(cloud.Data, observer.Sample.Data);
                snapshot.Dispose();
                Assert.Empty(RerunIngressRecording.Decode(output.RecordingPath));
            }
            finally
            {
                output.Dispose();
                File.Delete(output.RecordingPath);
            }
        }

        private sealed class BudgetObserver : IFoxRunIngressSession
        {
            public FoxRunTransportId Id => new FoxRunTransportId("test.observer");
            public ulong Generation => 8;
            public FoxRunTransportCapabilities Capabilities => FoxRunTransportCapabilities.Publish;
            public PackedPointCloudFrame Sample { get; private set; }

            public FoxRunTransportPublishResult PublishIngress(in FoxRunIngressFrame frame)
            {
                Sample = frame.Cloud;
                return FoxRunTransportPublishResult.Accepted();
            }

            public FoxRunTransportPublishResult Publish(in FoxRunTransportPublishRoute route)
                => throw new NotSupportedException();
            public FoxRunTransportSubscribeResult Subscribe(in FoxRunTransportSubscribeRoute route)
                => throw new NotSupportedException();
            void IDisposable.Dispose() { }
        }

        private static FoxRunIngressRouter BudgetRouter()
            => new FoxRunIngressRouter(new FoxRunTransportId("ros2.native"),
                new FoxRunTransportId("unity2foxglove.r2fu"));

        private static string BudgetPath() => Path.Combine(Path.GetTempPath(), "point-budget.rrd");

        private static PackedPointCloudFrame BudgetCloud(int count, CountedFields fields, ulong time = 1)
            => new PackedPointCloudFrame(time, "laser", 1, (uint)count, fields, 3, new byte[count * 3], true, "/points");

        private sealed class CountedFields : IReadOnlyList<PointCloudPackedField>
        {
            private readonly PointCloudPackedField[] _fields =
            {
                new PointCloudPackedField("x", 0, PointCloudPackedNumericType.Uint8),
                new PointCloudPackedField("y", 1, PointCloudPackedNumericType.Uint8),
                new PointCloudPackedField("z", 2, PointCloudPackedNumericType.Uint8)
            };

            public bool ForbidRead { get; set; }
            public int Reads { get; private set; }
            public int Count => _fields.Length;
            public PointCloudPackedField this[int index]
            {
                get
                {
                    Reads++;
                    if (ForbidRead) throw new InvalidOperationException("Unexpected field copy.");
                    return _fields[index];
                }
            }
            public IEnumerator<PointCloudPackedField> GetEnumerator()
                => ((IEnumerable<PointCloudPackedField>)_fields).GetEnumerator();
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }
}
