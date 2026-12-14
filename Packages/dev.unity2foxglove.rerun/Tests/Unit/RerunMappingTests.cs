// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Packages/dev.unity2foxglove.rerun/Tests/Unit
// Purpose: Checks native RRD components, precision limits and provider isolation.

using System;
using System.IO;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using Unity.FoxgloveSDK.Components;
using Unity.RerunSDK.IO.Rrd;
using UnityEngine;
using Xunit;
using RerunLogMsg = Rerun.LogMsg.V1Alpha1;

namespace Unity.FoxgloveSDK.Rerun.UnitTests
{
    public sealed class RerunMappingTests
    {
        private const ulong Timestamp = 1700000000000000123;
        private const long ExactLimit = 1L << 53;

        private static FoxRunOrdinaryPayloadRequest Sample(object value, FoxRunDeliveryPolicy policy = default)
            => new FoxRunOrdinaryPayloadRequest(
                "imu", "/robot/imu", value.GetType().FullName, value, Timestamp, 37, policy);

        [Fact]
        public void MappingHonorsScalarPrecisionWithoutEnqueuing()
        {
            using var fixture = new Recording();
            var session = fixture.Session;
            foreach (var input in new object[] { true, false, (byte)1, (sbyte)-2, (short)-3, (ushort)4,
                         -5, uint.MaxValue, 1.75f, 2.25d, ExactLimit, -ExactLimit, (ulong)ExactLimit })
            {
                Assert.True(session.TryMap(Sample(input), out var mapped, out var reason), reason);
                Assert.Equal("scalar", mapped.MessageEncoding);
                Assert.Equal(Convert.ToDouble(input), BitConverter.ToDouble(mapped.Payload.Span));
            }
            foreach (var input in new object[] { ExactLimit + 1, -ExactLimit - 1, long.MinValue,
                         (ulong)ExactLimit + 1, ulong.MaxValue })
            {
                Assert.False(session.TryMap(Sample(input), out _, out var reason));
                Assert.Contains("2^53", reason);
            }
            Assert.Equal(0, session.Diagnostics.Queued);
        }

        [Fact]
        public void InvalidShapesPolicyAndTextAreRejectedBeforeOutput()
        {
            using var fixture = new Recording();
            var session = fixture.Session;
            var reliable = new FoxRunDeliveryPolicy(FoxRunDeliveryReliability.Reliable, default, default, 0);
            Assert.False(session.TryMap(Sample(1, reliable), out _, out var policyError));
            Assert.Contains("delivery", policyError);
            foreach (var input in new object[] { new object(), 1.5m, new int[3], new string('x', 65537),
                         new string('\u20ac', 22000), "\ud800", new Quaternion(), new Vector3(0, float.NaN, 0) })
            {
                Assert.False(session.TryMap(Sample(input), out _, out var reason));
                Assert.NotEmpty(reason);
            }
            foreach (var route in new[]
                     {
                         new FoxRunTransportPublishRoute("p", "/a", "rerun.scalar.double", new byte[8], 1, 1, reliable, "scalar"),
                         new FoxRunTransportPublishRoute("p", "/a", "rerun.text.log", new byte[] { 0xff }, 1, 1, default, "text"),
                         new FoxRunTransportPublishRoute("p", "/a", "rerun.text.log", new byte[65537], 1, 1, default, "text"),
                         new FoxRunTransportPublishRoute("p", "/a", "rerun.transform3d", new byte[27], 1, 1, default, "transform3d"),
                         new FoxRunTransportPublishRoute("p", "/a", "rerun.transform3d", new byte[28], 1, 1, default, "transform3d")
                     })
                Assert.Equal(FoxRunTransportRouteResultState.Rejected, session.Publish(route).State);
            Assert.Equal(0, session.Diagnostics.Queued);
        }

        [Fact]
        public void NativeComponentsPreserveTimeTextAndUnityAxes()
        {
            using var fixture = new Recording();
            var session = fixture.Session;
            var half = (float)Math.Sqrt(0.5);
            foreach (var input in new object[] { false, "Δ telemetry", new Vector2(1, 2),
                         new Vector3(0, 0, 1), new Quaternion(half, 0, 0, half),
                         new Pose(new Vector3(2, 3, 4), new Quaternion(0, half, 0, half)) })
            {
                var sample = Sample(input);
                Assert.True(session.TryMap(sample, out var mapped, out var reason), reason);
                var route = new FoxRunTransportPublishRoute(sample.StablePublisherId, sample.Topic,
                    mapped.LogicalSchemaName, mapped.Payload, sample.LogTimeNs, sample.Sequence,
                    sample.DeliveryPolicy, mapped.MessageEncoding, mapped.SchemaEncoding);
                var result = session.Publish(route);
                Assert.True(result.State == FoxRunTransportRouteResultState.Accepted, result.Reason);
            }
            session.Dispose();
            Assert.Equal(6, session.Diagnostics.Written);
            using var stream = File.OpenRead(session.RecordingPath);
            using var reader = new BinaryReader(stream);
            stream.Position = RrdConstants.StreamHeaderSize;
            var seen = 0;
            while (stream.Position < stream.Length)
            {
                var kind = reader.ReadUInt64();
                var length = checked((int)reader.ReadUInt64());
                if (kind == RrdConstants.MsgKindEnd)
                    break;
                var bytes = reader.ReadBytes(length);
                if (kind != RrdConstants.MsgKindArrowMsg)
                    continue;
                var message = RerunLogMsg.ArrowMsg.Parser.ParseFrom(bytes);
                using var ipc = new ArrowStreamReader(new MemoryStream(message.Payload.ToByteArray()));
                using var batch = ipc.ReadNextRecordBatch();
                Assert.Equal("telemetry/robot/imu", batch.Schema.Metadata["rerun:entity_path"]);
                Assert.Equal((long)Timestamp, ((TimestampArray)batch.Column("source_time")).Values[0]);
                Assert.Equal(37, ((Int64Array)batch.Column("log_tick")).Values[0]);
                switch (seen++)
                {
                    case 0:
                        Assert.Equal(0d, ((DoubleArray)((ListArray)batch.Column("Scalars:scalars")).Values).Values[0]);
                        break;
                    case 1:
                        Assert.Equal("Δ telemetry", ((StringArray)((ListArray)batch.Column("TextLog:text")).Values).GetString(0));
                        break;
                    case 2:
                        AssertTransform(batch, 1, 2, 0, 0, 0, 0, 1);
                        break;
                    case 3:
                        AssertTransform(batch, 0, 0, -1, 0, 0, 0, 1);
                        break;
                    case 4:
                        AssertTransform(batch, 0, 0, 0, -half, 0, 0, half);
                        break;
                    case 5:
                        AssertTransform(batch, 2, 3, -4, 0, -half, 0, half);
                        break;
                }
            }
            Assert.Equal(6, seen);
        }

        private static void AssertTransform(RecordBatch batch, params float[] expected)
        {
            var index = 0;
            foreach (var field in new[] { "Transform3D:translation", "Transform3D:quaternion" })
            {
                var vectors = (FixedSizeListArray)((ListArray)batch.Column(field)).Values;
                foreach (var value in ((FloatArray)vectors.Values).Values)
                    Assert.Equal(expected[index++], value, 5);
            }
            Assert.Equal(7, index);
        }

        [Fact]
        public void RegistryRetainsFaultedOutputButRejectsInvalidConfiguration()
        {
            var host = new GameObject("RerunRuntimeIsolation");
            var manager = host.AddComponent<FoxgloveManager>();
            var provider = host.AddComponent<RerunTransportProvider>();
            var path = Path.GetTempFileName();
            try
            {
                var selection = new FoxRunTransportSelection(new[] { provider.Id.Value }, false, null);
                provider.ConfigureFileOnly("", path);
                Assert.False(manager.Registry.TryCaptureSession(selection, 1, out _, out var invalid));
                Assert.Equal(FoxRunTransportSessionCaptureFailure.ProviderRejected, invalid.Code);
                provider.ConfigureFileOnly("runtime", Path.Combine(path, "bad.rrd"));
                var resolved = manager.Registry.Resolve(provider.Id, FoxRunTransportCapabilities.Publish);
                Assert.False(resolved.Provider.TryCaptureSession(2, out var direct, out var ioFailure));
                Assert.Null(direct);
                Assert.NotEmpty(ioFailure);
                Assert.True(manager.Registry.TryCaptureSession(selection, 2, out var snapshot, out var failure), failure.Reason);
                using (snapshot)
                {
                    var status = Assert.Single(snapshot.CaptureStatuses());
                    Assert.Equal(FoxRunTransportObservedState.Failed, status.State);
                    Assert.Equal(1, status.Publish.FailedContractCount);
                    Assert.Equal("RERUN_OUTPUT", status.Publish.Diagnostic.Value.Code);
                    var route = new FoxRunTransportPublishRoute("p", "/a", "rerun.scalar.double",
                        new byte[8], 1, 1, default, "scalar");
                    Assert.Equal(FoxRunTransportRouteResultState.Unavailable,
                        Assert.Single(snapshot.PublishTransports).Publish(route).State);
                }
            }
            finally
            {
                File.Delete(path);
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        private sealed class Recording : IDisposable
        {
            internal readonly RerunTransportSession Session = new RerunTransportSession(
                1, "mapping", Path.Combine(Path.GetTempPath(), "mapping.rrd"), 32, 1, 5000);

            void IDisposable.Dispose()
            {
                Session.Dispose();
                File.Delete(Session.RecordingPath);
            }
        }
    }
}
