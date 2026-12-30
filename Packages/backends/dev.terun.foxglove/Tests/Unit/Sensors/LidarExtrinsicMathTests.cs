// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: LiDAR extrinsic baseline math and opt-in absolute time field test.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Sensors.Lidar;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class LidarExtrinsicMathTests
    {
        /// <summary>OS-1-32 extrinsic baselines, 3x3 rotation conversion, zero quaternion normalization, and opt-in absolute-ns t field hold.</summary>
                [Fact]
                public void LidarExtrinsicBaselineMathAndOptInAbsoluteTimeFieldHold()
                {
                    Assert.True(LidarModelRegistry.TryGet(LidarVendor.Ouster, "OS-1-32", out var spec));
                    Assert.True(NearlyEqual(spec.LidarToSensorTranslationMeters, new Vector3(0f, 0f, 0.038195f)));
                    Assert.True(NearlyEqual(spec.ImuToSensorTranslationMeters, new Vector3(-0.002441f, -0.009725f, 0.007533f)));

                    var expected = Quaternion.CreateFromYawPitchRoll(0.2f, -0.1f, 0.3f);
                    var matrix = Matrix4x4.CreateFromQuaternion(expected);
                    var translation = new Vector3(0.006253f, -0.011775f, 0.007645f);
                    var extrinsic = LidarTIlExtrinsic.FromRotationMatrix3x3(
                        translation, matrix.M11, matrix.M12, matrix.M13, matrix.M21, matrix.M22, matrix.M23, matrix.M31, matrix.M32, matrix.M33);
                    Assert.Equal(translation, extrinsic.TranslationMeters);
                    Assert.True(Math.Abs(Quaternion.Dot(extrinsic.Rotation, expected)) > 0.9999f);
                    Assert.Equal(Quaternion.Identity, new LidarTIlExtrinsic(Vector3.Zero, default).Rotation);

                    var plain = new PointCloudFrame();
                    plain.Points.Add(new PointCloudPoint(1f, 2f, 3f) { TimeOffsetSeconds = 0.01f });
                    Assert.DoesNotContain(PointCloudPackedDataBuilder.Build(plain).Fields, f => f.Name == "t");

                    var optIn = new PointCloudFrame { EmitAbsoluteTimeNs = true };
                    optIn.Points.Add(new PointCloudPoint(1f, 2f, 3f) { TimeOffsetSeconds = 0.0025f });
                    var packed = PointCloudPackedDataBuilder.Build(optIn);
                    var tField = Assert.Single(packed.Fields, f => f.Name == "t");
                    Assert.Equal(2_500_000u, BitConverter.ToUInt32(packed.Data, (int)tField.Offset));
                }

        private static bool NearlyEqual(Vector3 a, Vector3 b, float eps = 0.000001f)
                    => Math.Abs(a.X - b.X) <= eps && Math.Abs(a.Y - b.Y) <= eps && Math.Abs(a.Z - b.Z) <= eps;
    }
}
