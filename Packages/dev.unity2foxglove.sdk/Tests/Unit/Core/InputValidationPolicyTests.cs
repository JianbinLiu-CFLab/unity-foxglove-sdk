// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Core
// Purpose: Range checks in little-endian helpers, timestamps, camera backpressure and utility policies.

using System.Collections.Generic;
using System.Linq;
using System.Text;
using System;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    /// <summary>Invalid and null input handling in shared encoding helpers and publishing policies.</summary>
    [Trait("Domain", "Core")]
    public sealed class InputValidationPolicyTests
    {
        [Fact]
        public void LittleEndianHelpersValidateRangesAndAvoidFloatScratchBuffers()
        {
            CheckThrows<ArgumentNullException>(
                () => BinaryEncoding.WriteU32LE(null, 0, 1U),
                "134-7D-1: WriteU32LE rejects null buffers explicitly");
            CheckThrows<ArgumentOutOfRangeException>(
                () => BinaryEncoding.WriteU64LE(new byte[7], 0, 1UL),
                "134-7D-2: WriteU64LE rejects short buffers explicitly");
            CheckThrows<ArgumentOutOfRangeException>(
                () => BinaryEncoding.ReadU32LE(new byte[4], 1),
                "134-7D-3: ReadU32LE rejects out-of-range offsets explicitly");

            var buffer = new byte[4];
            BinaryEncoding.WriteF32LE(buffer, 0, -12.5f);
            Assert.True(Math.Abs(BinaryEncoding.ReadF32LE(buffer, 0) - -12.5f) < 0.0001f,
                "134-7D-4: float little-endian helpers roundtrip without scratch arrays");
        }

        [Fact]
        public void TimestampNanosecondsRejectInvalidValues()
        {
            new DataTimestamp { Sec = 1UL, Nsec = 999_999_999U };
            new FoxgloveTime { Sec = 1UL, Nsec = 999_999_999U };
            new FoxgloveDuration { Sec = -1L, Nsec = 999_999_999U };

            var timestamp = JsonConvert.DeserializeObject<DataTimestamp>("{\"sec\":5,\"nsec\":1500000000}");
            Assert.True(timestamp.Sec == 6UL && timestamp.Nsec == 500_000_000U,
                "134-7E-1: protocol timestamp normalizes inbound nsec overflow");
            CheckThrows<ArgumentOutOfRangeException>(
                () => new DataTimestamp { Nsec = 1_000_000_000U, Sec = ulong.MaxValue },
                "134-7E-1b: protocol timestamp rejects seconds overflow after nsec carry is already set");
            var time = JsonConvert.DeserializeObject<FoxgloveTime>("{\"sec\":5,\"nsec\":2500000000}");
            Assert.True(time.Sec == 7UL && time.Nsec == 500_000_000U,
                "134-7E-2: foxglove time normalizes inbound nsec overflow");
            var duration = JsonConvert.DeserializeObject<FoxgloveDuration>("{\"sec\":-1,\"nsec\":1500000000}");
            Assert.True(duration.Sec == 0L && duration.Nsec == 500_000_000U,
                "134-7E-3: foxglove duration normalizes inbound nsec overflow");
        }

        [Fact]
        public void CameraBackpressureHandlesResetCounters()
        {
            var result = CameraBackpressurePolicy.Evaluate(
                enabled: true,
                currentTimeSec: 10d,
                cooldownSec: 1d,
                previousDropCount: 100,
                currentDropCount: 2,
                currentCooldownUntilSec: 0d);

            Assert.True(result.AllowCapture, "134-7F-1: reset drop counters do not create false pressure");
            Assert.True(!result.PressureObserved, "134-7F-2: reset drop counters are not treated as pressure");
            Assert.True(result.NextDropCount == 2, "134-7F-3: reset drop counters update stored baseline");

            result = CameraBackpressurePolicy.Evaluate(
                enabled: false,
                currentTimeSec: 10d,
                cooldownSec: 1d,
                previousDropCount: 100,
                currentDropCount: 3,
                currentCooldownUntilSec: 20d);

            Assert.True(result.NextDropCount == 3, "134-7F-4: disabled policy still tracks latest drop baseline");
        }

        [Fact]
        public void UtilityPoliciesRejectInvalidOrNullInputs()
        {
            CheckThrows<ArgumentException>(
                () => new FoxgloveSchemaAttribute(" "),
                "134-7G-1: blank schema names are rejected");

            Assert.True(!FoxRunUpdatePolicy.ShouldPublish(
                    (Unity.FoxgloveSDK.Components.FoxRunPolicy)999,
                    nowSec: 10d,
                    hasPreviousValue: true,
                    valueChanged: true,
                    lastPublishSec: 9d,
                    heartbeatIntervalSec: 1d),
                "134-7G-2: unknown FoxRun publish modes fail closed");

            var frame = new PointCloudFrame();
            frame.Points.Add(new PointCloudPoint(0f, 0f, 0f));
            frame.Points.Add(new PointCloudPoint(0.01f, 0.01f, 0.01f));
            frame.Points.Add(new PointCloudPoint(1f, 1f, 1f));

            var voxelIndices = PointCloudQoS.BuildVoxelSampleIndices(frame, 0.5f);
            Assert.True(voxelIndices.SequenceEqual(new[] { 0, 2 }),
                "134-7G-3: voxel sampling keeps first representative per voxel");

            var allPoints = PointCloudQoS.BuildVoxelSampleIndices(frame, 0f);
            Assert.True(allPoints.SequenceEqual(new[] { 0, 1, 2 }),
                "134-7G-4: non-positive voxel size returns all point indices");
        }

        private static void CheckThrows<TException>(Action action, string label)
            where TException : Exception
        {
            try
            {
                action();
            }
            catch (TException)
            {
                Assert.True(true, label);
                return;
            }

            throw new Exception("[FAIL] " + label);
        }
    }
}
