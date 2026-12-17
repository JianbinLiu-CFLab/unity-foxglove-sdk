// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.IO;
using System.Linq;
using System.Numerics;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.Imu;
using Xunit;
using Msg = global::Foxglove;

namespace Unity.FoxgloveSDK.Rerun.UnitTests
{
    public sealed class RerunMappingTopicTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TopicSlashesDoNotMergeSensorHistories(bool imu)
        {
            var output = new RerunTransportSession(7, "topics", Path.Combine(Path.GetTempPath(), "topics.rrd"), 32, 4, 5000);
            try
            {
                using (output)
                {
                    object value = imu
                        ? (object)new ImuNativeFrame(101, "eye", Vector3.Zero, Vector3.Zero,
                            Quaternion.Identity, true, false, false)
                        : new Msg.LaserScan { FrameId = "eye", Ranges = { 1d } };
                    ulong tick = 0;
                    foreach (var topic in new[] { "/front", "front", "/front/", "//front", "/_Rfront", "/front_2F" })
                    {
                        tick++;
                        var request = new FoxRunOrdinaryPayloadRequest("sensor", topic, value.GetType().FullName,
                            value, 100 + tick, tick, FoxRunDeliveryPolicy.ProviderDefault);
                        Assert.True(output.TryPublishOrdinaryValue(in request, out var result));
                        Assert.Equal(FoxRunTransportRouteResultState.Accepted, result.State);
                    }
                }
                var rows = RerunIngressRecording.Decode(output.RecordingPath);
                Assert.Equal(6, rows.Count);
                Assert.Equal(imu ? "sensors/imu/eye/front/orientation" : "frames/eye/scan/front", rows[0].Entity);
                Assert.Equal(6, rows.Select(row => row.Entity).Distinct().Count());
            }
            finally { File.Delete(output.RecordingPath); }
        }
    }
}
