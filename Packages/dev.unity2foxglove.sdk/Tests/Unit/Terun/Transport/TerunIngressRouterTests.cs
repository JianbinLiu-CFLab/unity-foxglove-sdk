// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun/Transport
// Purpose: Verifies which outputs receive inbound frames and who owns the forwarded bytes.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Numerics;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas.Camera;
using Unity.FoxgloveSDK.Schemas.Imu;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed class TerunIngressRouterTests
    {
        private static readonly TerunTransportId Source = new TerunTransportId("ros2.native");
        private static readonly TerunTransportId Origin = new TerunTransportId("unity2foxglove.r2fu");

        [Fact]
        public void OnlySelectedOutputsOfTheCurrentSessionReceiveFramesAndTheOriginHearsNoEcho()
        {
            var router = new TerunIngressRouter(Source, Origin);
            var source = new IngressOutput(Source.Value);
            var origin = new IngressOutput(Origin.Value);
            var unselected = new IngressOutput("test.unselected");
            var stale = new IngressOutput("test.stale", generation: 8);
            var faulty = new IngressOutput("test.faulty") { Fail = true };
            var observer = new IngressOutput("test.observer");
            using var snapshot = Freeze(9, source, origin, unselected, stale, faulty, observer);
            new TerunTransportCoordinator().SetSession(
                snapshot, new[] { source.Id, origin.Id, stale.Id, faulty.Id, observer.Id });
            var image = new SensorCompressedImageFrame(42, "camera", new byte[] { 12, 13 }, "jpeg");

            var result = router.Publish(snapshot, "/camera", image, 2);

            Assert.Equal(1, result.Accepted);
            Assert.Equal(1, result.Failed);
            Assert.Equal(2, result.Matched);
            Assert.Equal("Endpoint offline.", router.LastError);
            var frame = Assert.Single(observer.Frames);
            Assert.Equal(Source, frame.SourceTransportId);
            Assert.Equal(Origin, frame.OriginProviderId);
            Assert.Equal(9UL, frame.Generation);
            Assert.Equal("/camera", frame.Topic);
            Assert.Equal("camera", frame.FrameId);
            Assert.Equal(42UL, frame.SourceTimeNs);
            Assert.Equal(TerunIngressTimeDomain.RosHeader, frame.TimeDomain);
            Assert.Empty(source.Frames);
            Assert.Empty(origin.Frames);
            Assert.Empty(unselected.Frames);
            Assert.Empty(stale.Frames);

            snapshot.Dispose();
            Assert.Equal(0, router.Publish(snapshot, "/camera", image, 2).Matched);
            Assert.Equal(0, router.Publish(null, "/camera", image, 2).Matched);
            Assert.Single(observer.Frames);
        }

        [Fact]
        public void ForwardedPointsAreCopiesOfAReusedBuffer()
        {
            var router = new TerunIngressRouter(Source, Origin);
            var first = new IngressOutput("test.first");
            var second = new IngressOutput("test.second");
            using var snapshot = Freeze(9, first, second);
            for (var i = 0; i < 48; i++)
            {
                var bytes = PointCloudPackedByteBufferPool.Rent(12);
                BitConverter.GetBytes((float)i).CopyTo(bytes, 0);
                BitConverter.GetBytes(2f).CopyTo(bytes, 4);
                BitConverter.GetBytes(3f).CopyTo(bytes, 8);
                using (var cloud = new PackedPointCloudFrame(100UL + (ulong)i, "laser", 1, 1,
                           FloatFields(), 12, bytes, true, "/lidar", ownsPooledData: true))
                    Assert.Equal(2, router.Publish(snapshot, cloud, 12).Accepted);
                var reused = PointCloudPackedByteBufferPool.Rent(12);
                Assert.Same(bytes, reused);
                Array.Fill(reused, (byte)0xff);
                PointCloudPackedByteBufferPool.Return(reused);
            }

            foreach (var output in new[] { first, second })
            {
                Assert.Equal(48, output.Frames.Count);
                for (var i = 0; i < 48; i++)
                {
                    var frame = output.Frames[i];
                    Assert.Equal((ulong)i, frame.Sequence);
                    Assert.Equal(100UL + (ulong)i, frame.SourceTimeNs);
                    Assert.Equal("/lidar", frame.Topic);
                    Assert.Equal((float)i, BitConverter.ToSingle(frame.Cloud.Data, 0));
                    Assert.Equal(new[] { "x", "y", "z" }, new[]
                        { frame.Cloud.Fields[0].Name, frame.Cloud.Fields[1].Name, frame.Cloud.Fields[2].Name });
                }
            }
        }

        [Fact]
        public void ForwardedImageAndImuKeepTheirContentAfterTheSourceBufferIsCleared()
        {
            var router = new TerunIngressRouter(Source, Origin);
            var output = new IngressOutput("test.output");
            using var snapshot = Freeze(9, output);
            var bytes = new byte[] { 1, 2, 3 };
            Assert.True(router.Publish(snapshot, "/cam",
                new SensorCompressedImageFrame(144, "optical", bytes, "png"), 3).AllAccepted);
            Array.Clear(bytes, 0, bytes.Length);
            var imu = new ImuNativeFrame(151, "robot/imu", new Vector3(1, 2, 3), new Vector3(4, 5, 6),
                new Quaternion(0.5f, -0.5f, 0.5f, 0.5f), true, false, true);
            Assert.True(router.Publish(snapshot, "/imu", imu).AllAccepted);

            var image = output.Frames[0].Image;
            Assert.Equal(new byte[] { 1, 2, 3 }, image.Data);
            Assert.Equal("png", image.Format);
            Assert.Equal("optical", image.FrameId);
            Assert.Equal(144UL, output.Frames[0].SourceTimeNs);
            Assert.Same(imu, output.Frames[1].Imu);
            Assert.Equal("/imu", output.Frames[1].Topic);
            Assert.Equal("robot/imu", output.Frames[1].FrameId);
            Assert.Equal(151UL, output.Frames[1].SourceTimeNs);
            Assert.Equal(1UL, output.Frames[1].Sequence);
        }

        [Theory]
        [InlineData(null, 1, 2, 4)]
        [InlineData(" ", 1, 2, 4)]
        [InlineData("/cam", 129, 2, 4)]
        [InlineData("/cam", 1, 0, 4)]
        [InlineData("/cam", 1, 5, 4)]
        public void InvalidFrameIsRejectedForEveryOutputAndUsesNoSequence(
            string topic, int frameIdCharacters, int byteCount, long maxFrameBytes)
        {
            var router = new TerunIngressRouter(Source, Origin);
            var first = new IngressOutput("test.first");
            var second = new IngressOutput("test.second");
            using var snapshot = Freeze(9, first, second);
            var invalid = new SensorCompressedImageFrame(
                1, new string('\u00e9', frameIdCharacters), new byte[byteCount], "png");

            Assert.Equal(2, router.Publish(snapshot, topic, invalid, maxFrameBytes).Rejected);
            Assert.NotEmpty(router.LastError);
            Assert.Empty(first.Frames);
            Assert.Empty(second.Frames);

            var longestFrameId = new SensorCompressedImageFrame(2, new string('\u00e9', 128), new byte[4], "png");
            Assert.Equal(2, router.Publish(snapshot, "/cam", longestFrameId, 4).Accepted);
            Assert.Empty(router.LastError);
            Assert.Equal(0UL, Assert.Single(first.Frames).Sequence);
        }

        [Fact]
        public void RefusedPointCloudIsNeverCopiedAndUsesNoSequence()
        {
            var router = new TerunIngressRouter(Source, Origin);
            var limited = new LimitedIngressOutput("test.limited") { MaxPoints = 2 };
            using var snapshot = Freeze(9, limited);
            var fields = new CountedFields();
            using var large = CountedCloud(3, fields);

            Assert.Equal(1, router.Publish(snapshot, large, large.Data.Length).Rejected);
            Assert.Equal("Too many points.", router.LastError);
            Assert.Equal((3, 9), limited.LastAsked);
            Assert.Equal(0, fields.Reads);

            using var small = CountedCloud(2, fields);
            Assert.True(router.Publish(snapshot, small, small.Data.Length).AllAccepted);
            Assert.Equal(3, fields.Reads);
            Assert.Equal(0UL, Assert.Single(limited.Frames).Sequence);
        }

        [Fact]
        public void OutputThatRefusesAPointCloudDoesNotBlockTheOthers()
        {
            var router = new TerunIngressRouter(Source, Origin);
            var limited = new LimitedIngressOutput("test.limited") { MaxPoints = 2 };
            var observer = new IngressOutput("test.observer");
            using var snapshot = Freeze(9, limited, observer);
            var fields = new CountedFields();
            using var cloud = CountedCloud(33, fields);

            var result = router.Publish(snapshot, cloud, cloud.Data.Length);

            Assert.Equal(1, result.Rejected);
            Assert.Equal(1, result.Accepted);
            Assert.Empty(limited.Frames);
            var frame = Assert.Single(observer.Frames);
            Assert.Equal(33, frame.Cloud.ValidCount);
            Assert.NotSame(cloud.Data, frame.Cloud.Data);
        }

        [Fact]
        public void TimeDomainChangeKeepsTheSequenceAndANewSessionRestartsIt()
        {
            var router = new TerunIngressRouter(Source, Origin);
            var output = new IngressOutput("test.output");
            var imu = new ImuNativeFrame(10, "imu", Vector3.Zero, Vector3.UnitY, Quaternion.Identity, false, true, true);
            using (var snapshot = Freeze(9, output))
            {
                router.Publish(snapshot, "/imu", imu);
                router.SetTimeDomain(TerunIngressTimeDomain.RosSimulation);
                router.Publish(snapshot, "/imu", imu);
                Assert.Throws<ArgumentOutOfRangeException>(() => router.SetTimeDomain((TerunIngressTimeDomain)7));
                router.Publish(snapshot, "/imu", imu);
            }
            var next = new IngressOutput("test.output", generation: 10);
            using (var snapshot = Freeze(10, next))
                router.Publish(snapshot, "/imu", imu);

            Assert.Equal(new[] { 0UL, 1UL, 2UL }, output.Frames.ConvertAll(frame => frame.Sequence));
            Assert.Equal(new[]
            {
                TerunIngressTimeDomain.RosHeader,
                TerunIngressTimeDomain.RosSimulation,
                TerunIngressTimeDomain.RosSimulation
            }, output.Frames.ConvertAll(frame => frame.TimeDomain));
            Assert.Equal(0UL, Assert.Single(next.Frames).Sequence);
        }

        private static TerunTransportSessionSnapshot Freeze(ulong generation, params ITerunTransportSession[] sessions)
            => new TerunTransportSessionSnapshot(generation, sessions, null, sessions);

        private static PointCloudPackedField[] FloatFields()
            => new[]
            {
                new PointCloudPackedField("x", 0, PointCloudPackedNumericType.Float32),
                new PointCloudPackedField("y", 4, PointCloudPackedNumericType.Float32),
                new PointCloudPackedField("z", 8, PointCloudPackedNumericType.Float32)
            };

        private static PackedPointCloudFrame CountedCloud(int count, CountedFields fields)
            => new PackedPointCloudFrame(1, "laser", 1, (uint)count, fields, 3, new byte[count * 3], true, "/points");

        private class IngressOutput : ITerunIngressSession
        {
            internal IngressOutput(string id, ulong generation = 9)
            {
                Id = new TerunTransportId(id);
                Generation = generation;
            }

            internal bool Fail { get; set; }
            internal List<TerunIngressFrame> Frames { get; } = new List<TerunIngressFrame>();
            public TerunTransportId Id { get; }
            public ulong Generation { get; }
            public TerunTransportCapabilities Capabilities => TerunTransportCapabilities.Publish;

            public TerunTransportPublishResult PublishIngress(in TerunIngressFrame frame)
            {
                if (Fail)
                    throw new InvalidOperationException("Endpoint offline.");
                Frames.Add(frame);
                return TerunTransportPublishResult.Accepted();
            }

            public TerunTransportPublishResult Publish(in TerunTransportPublishRoute route)
                => throw new NotSupportedException();

            public TerunTransportSubscribeResult Subscribe(in TerunTransportSubscribeRoute route)
                => throw new NotSupportedException();

            public void Dispose()
            {
            }
        }

        private sealed class LimitedIngressOutput : IngressOutput, ITerunPointCloudIngressAdmission
        {
            internal LimitedIngressOutput(string id) : base(id)
            {
            }

            internal int MaxPoints { get; set; }
            internal (int points, int bytes) LastAsked { get; private set; }

            public TerunTransportPublishResult TryAdmitPointCloud(int pointCount, int byteCount)
            {
                LastAsked = (pointCount, byteCount);
                return pointCount > MaxPoints
                    ? TerunTransportPublishResult.Rejected("Too many points.")
                    : TerunTransportPublishResult.Accepted();
            }
        }

        private sealed class CountedFields : IReadOnlyList<PointCloudPackedField>
        {
            private readonly PointCloudPackedField[] _fields =
            {
                new PointCloudPackedField("x", 0, PointCloudPackedNumericType.Uint8),
                new PointCloudPackedField("y", 1, PointCloudPackedNumericType.Uint8),
                new PointCloudPackedField("z", 2, PointCloudPackedNumericType.Uint8)
            };

            internal int Reads { get; private set; }
            public int Count => _fields.Length;

            public PointCloudPackedField this[int index]
            {
                get
                {
                    Reads++;
                    return _fields[index];
                }
            }

            public IEnumerator<PointCloudPackedField> GetEnumerator()
                => ((IEnumerable<PointCloudPackedField>)_fields).GetEnumerator();

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }
}
