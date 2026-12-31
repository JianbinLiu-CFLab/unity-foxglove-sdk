// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Pilot xUnit migration of Phase 140-17 behavioral checks (Rosette y-up
//          elevation sign and Ouster metadata min-range parsing).

using System;
using System.Linq;
using System.Numerics;
using Foxglove.Schemas;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity.FoxgloveSDK.Sensors.Lidar;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    /// <summary>
    /// Behavioral coverage for the LiDAR scan pattern and metadata profile loader.
    /// Ported from Phase140_17Validation (checks 140-17D / 140-17E).
    /// </summary>
    [Trait("Phase", "140-17")]
    [Trait("Domain", "Lidar")]
    public class LidarProfileAndPatternTests
    {
        private const double RosetteAzimuthFrequencyRatio = 3.2;
        private const double RosettePositiveAzimuthProbeFrequency = 7.0;
        private const double RosettePositiveElevationProbeFrequency = 11.0;

        /// <summary>140-17D: Rosette positive elevation points upward in the y-up sensor frame.</summary>
        [Fact]
        public void Rosette_PositiveElevation_PointsUpInYUpSensorFrame()
        {
            const int beams = 1000;
            var pattern = new RosetteScanPattern("test", 10.0, 0.1, 30.0, 20.0, beams);

            var foundPositiveElevation = false;
            for (var i = 0; i < beams; i++)
            {
                // Mirrors RosetteScanPattern's internal frequency ratios so the test probes a
                // high-elevation beam deterministically instead of relying on a random sample.
                var tau = (double)i / beams * 2.0 * Math.PI * RosetteAzimuthFrequencyRatio;
                if (Math.Sin(RosettePositiveElevationProbeFrequency * tau) <= 0.9)
                    continue;

                foundPositiveElevation = true;
                Assert.True(pattern.TryGetRay(i, 0, out var direction, out _));
                Assert.True(direction.Y > 0f, "positive elevation should point up in the y-up sensor frame");
                break;
            }

            Assert.True(foundPositiveElevation, "test should find a positive-elevation sample");
        }

        [Fact]
        public void SpinningPattern_RetainsFinalPartialColumnStep()
        {
            var pattern = SpinningScanPattern.FromUniformFov(
                "test",
                10.0,
                0.1,
                rings: 1,
                columns: 1024,
                columnStep: 3,
                fovTopDeg: 0.0,
                fovBottomDeg: 0.0);

            Assert.Equal(342, pattern.RayCount);
            Assert.True(pattern.TryGetRay(pattern.RayCount - 1, 0, out _, out var timeOffset));
            Assert.Equal(1023d / 1024d, timeOffset, 6);
        }

        [Fact]
        public void Rosette_PositiveAzimuth_PointsRightLikeSpinningPattern()
        {
            const int beams = 1000;
            var pattern = new RosetteScanPattern("test", 10.0, 0.1, 30.0, 20.0, beams);

            var foundPositiveAzimuth = false;
            for (var i = 0; i < beams; i++)
            {
                // Mirrors RosetteScanPattern's azimuth probe frequency so this test fails with
                // a meaningful direction assertion if the pattern ratios are intentionally changed.
                var tau = (double)i / beams * 2.0 * Math.PI * RosetteAzimuthFrequencyRatio;
                if (Math.Sin(RosettePositiveAzimuthProbeFrequency * tau) <= 0.9)
                    continue;

                foundPositiveAzimuth = true;
                Assert.True(pattern.TryGetRay(i, 0, out var direction, out _));
                Assert.True(direction.X > 0f, "positive azimuth should point right in the x-right sensor frame");
                break;
            }

            Assert.True(foundPositiveAzimuth, "test should find a positive-azimuth sample");
        }

        /// <summary>140-17E-1: Ouster metadata JSON without min_range_m falls back to model default min range.</summary>
        [Fact]
        public void MetadataJson_WithoutMinRange_UsesModelDefault()
        {
            const string json = @"{
                ""prod_line"": ""OS-2-128"",
                ""lidar_mode"": ""1024x10"",
                ""beam_altitude_angles"": [10.7, 10.0, 9.2, 8.4],
                ""beam_azimuth_angles"": [],
                ""data_format"": {
                    ""pixels_per_column"": 4,
                    ""columns_per_frame"": 1024,
                    ""columns_per_packet"": 16
                }
            }";

            Assert.True(LidarProfileLoader.TryParseFromJson(json, null, out var profile, out var error), error);
            Assert.Equal(0.5, profile.MinRangeMeters, 9);
        }

        [Fact]
        public void MetadataJson_BeamAnglesAreConvertedFromDegreesToRadians()
        {
            const string json = @"{
                ""prod_line"": ""OS-1-16"",
                ""lidar_mode"": ""1024x10"",
                ""beam_altitude_angles"": [90.0, 0.0],
                ""beam_azimuth_angles"": [180.0, -90.0],
                ""data_format"": {
                    ""pixels_per_column"": 2,
                    ""columns_per_frame"": 1024,
                    ""columns_per_packet"": 16
                }
            }";

            Assert.True(LidarProfileLoader.TryParseFromJson(json, null, out var profile, out var error), error);

            Assert.Equal(Math.PI / 2.0, profile.BeamAltitudeAngles[0], 9);
            Assert.Equal(0.0, profile.BeamAltitudeAngles[1], 9);
            Assert.Equal(Math.PI, profile.BeamAzimuthAngles[0], 9);
            Assert.Equal(-Math.PI / 2.0, profile.BeamAzimuthAngles[1], 9);
        }

        /// <summary>140-17E-2: metadata JSON min_range_m overrides model default min range.</summary>
        [Fact]
        public void MetadataJson_WithExplicitMinRange_OverridesModelDefault()
        {
            const string json = @"{
                ""sensor_info"": { ""prod_line"": ""OS-1-128"" },
                ""beam_intrinsics"": {
                    ""beam_altitude_angles"": [1.0, -1.0]
                },
                ""lidar_data_format"": {
                    ""pixels_per_column"": 2,
                    ""columns_per_frame"": 1024,
                    ""columns_per_packet"": 16
                },
                ""config_params"": {
                    ""lidar_mode"": ""1024x10"",
                    ""min_range_m"": 0.25
                }
            }";

            Assert.True(LidarProfileLoader.TryParseFromJson(json, null, out var profile, out var error), error);
            Assert.Equal(0.25, profile.MinRangeMeters, 9);
        }

        [Theory]
        [InlineData("{\"beam_altitude_angles\":[\"bad\"]}")]
        [InlineData("{\"beam_altitude_angles\":[{}]}")]
        [InlineData("{\"beam_altitude_angles\":[null]}")]
        [InlineData("{\"beam_altitude_angles\":[NaN]}")]
        [InlineData("{\"beam_altitude_angles\":[0],\"pixels_per_column\":\"bad\"}")]
        [InlineData("{\"beam_altitude_angles\":[0],\"pixels_per_column\":9223372036854775808}")]
        [InlineData("{\"beam_altitude_angles\":[0],\"columns_per_frame\":null}")]
        [InlineData("{\"beam_altitude_angles\":[0],\"columns_per_packet\":{}}")]
        [InlineData("{\"beam_altitude_angles\":[0],\"lidar_origin_to_beam_origin_mm\":\"bad\"}")]
        [InlineData("{\"beam_altitude_angles\":[0],\"min_range_m\":{}}")]
        [InlineData("{\"beam_altitude_angles\":[0],\"lidar_mode\":{}}")]
        public void MetadataJson_MalformedScalarReturnsBoundedFailure(string json)
        {
            LidarProfile profile = null;
            string error = null;
            var parsed = false;

            var exception = Record.Exception(() =>
                parsed = LidarProfileLoader.TryParseFromJson(
                    json, "1024x10", out profile, out error));

            Assert.Null(exception);
            Assert.False(parsed);
            Assert.Null(profile);
            Assert.False(string.IsNullOrWhiteSpace(error));
            Assert.InRange(error.Length, 1, 256);
        }

        [Fact]
        public void MetadataJson_RejectsBeamArraysAboveAllocationBound()
        {
            var angles = string.Join(",", System.Linq.Enumerable.Repeat("0", 4097));
            var json = $"{{\"beam_altitude_angles\":[{angles}]}}";

            Assert.False(LidarProfileLoader.TryParseFromJson(
                json, "1024x10", out var profile, out var error));
            Assert.Null(profile);
            Assert.Contains("beam_altitude_angles", error, StringComparison.Ordinal);
        }

        [Fact]
        public void LidarProfileValidateRejectsMissingBeamArrays()
        {
            var profile = new LidarProfile
            {
                ProductLine = "Custom",
                LidarMode = "1024x10",
                PixelsPerColumn = 2,
                ColumnsPerFrame = 1024,
                ScanRateHz = 10.0,
                BeamAltitudeAngles = new[] { 0.0 },
                BeamAzimuthAngles = null
            };

            Assert.False(profile.Validate(out var error));
            Assert.Contains("BeamAltitudeAngles", error);
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity)]
        [InlineData(0.0)]
        [InlineData(-1.0)]
        public void CreateUniform_RejectsInvalidScanRates(double scanRateHz)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => LidarProfileLoader.CreateUniform(
                "Custom", 1, 16, scanRateHz, 0.0, 0.0, 0.1));
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity)]
        [InlineData(-1.0)]
        public void CreateUniform_RejectsInvalidMinimumRanges(double minRangeMeters)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => LidarProfileLoader.CreateUniform(
                "Custom", 1, 16, 10.0, 0.0, 0.0, minRangeMeters));
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity)]
        [InlineData(0.0)]
        [InlineData(-1.0)]
        public void LidarProfileValidateRejectsInvalidScanRates(double scanRateHz)
        {
            var profile = ValidProfile();
            profile.ScanRateHz = scanRateHz;

            Assert.False(profile.Validate(out var error));
            Assert.Contains("ScanRateHz", error);
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity)]
        [InlineData(-1.0)]
        public void LidarProfileValidateRejectsInvalidMinimumRanges(double invalidValue)
        {
            var rangeProfile = ValidProfile();
            rangeProfile.MinRangeMeters = invalidValue;
            Assert.False(rangeProfile.Validate(out var rangeError));
            Assert.Contains("MinRangeMeters", rangeError);
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity)]
        public void LidarProfileValidateRejectsNonFiniteOrigins(double invalidValue)
        {
            var originProfile = ValidProfile();
            originProfile.LidarOriginToBeamOriginMeters = invalidValue;
            Assert.False(originProfile.Validate(out var originError));
            Assert.Contains("LidarOriginToBeamOriginMeters", originError);
        }

        [Fact]
        public void LidarScanPatternFactoryRejectsInvalidProfilesBeforeScanning()
        {
            var profile = new LidarProfile
            {
                ProductLine = "Custom",
                LidarMode = "1024x10",
                PixelsPerColumn = 2,
                ColumnsPerFrame = 1024,
                ScanRateHz = 10.0,
                BeamAltitudeAngles = new[] { 0.0, 0.1 },
                BeamAzimuthAngles = new[] { 0.0 }
            };

            var ex = Assert.Throws<ArgumentException>(() => LidarScanPatternFactory.FromProfile(profile, 1));
            Assert.Contains("Invalid LiDAR profile", ex.Message);
        }

        /// <summary>OS-1-32 defaults, metadata error handling, ray sweep geometry, and point-cloud builders hold.</summary>
        [Fact]
        public void Os132DefaultsJsonErrorsRayGeneratorAndFrameBuildersHold()
        {
            var profile = LidarProfileLoader.CreateOs132Default();
            Assert.Equal(32, profile.PixelsPerColumn);
            Assert.Equal(1024, profile.ColumnsPerFrame);
            Assert.InRange(profile.ScanRateHz, 9.9, 10.1);
            Assert.Equal(0.7, profile.MinRangeMeters, 9);
            Assert.Equal(32, profile.BeamAltitudeAngles.Length);
            Assert.Equal(32, profile.BeamAzimuthAngles.Length);

            var mismatched = "{\"pixels_per_column\":32,\"beam_altitude_angles\":[" + string.Join(",", Enumerable.Repeat("0.0", 31)) + "]}";
            Assert.False(LidarProfileLoader.TryParseFromJson(mismatched, "1024x10", out var badProfile, out var mismatchErr));
            Assert.Null(badProfile);
            Assert.Contains("does not match", mismatchErr, StringComparison.Ordinal);

            var badModeJson = "{\"pixels_per_column\":32,\"beam_altitude_angles\":[" + string.Join(",", Enumerable.Repeat("0.0", 32)) + "]}";
            Assert.False(LidarProfileLoader.TryParseFromJson(badModeJson, "1024x99", out _, out var modeErr));
            Assert.Contains("1024x99", modeErr, StringComparison.Ordinal);

            var gen4 = new LidarRayGenerator(profile, 4);
            var gen1 = new LidarRayGenerator(profile, 1);
            Assert.Equal(32 * (1024 / 4), gen4.RayCount);
            Assert.Equal(32 * 1024, gen1.RayCount);

            var validated = 0;
            for (var c = 0; c < profile.ColumnsPerFrame; c += 4)
            {
                for (var r = 0; r < profile.PixelsPerColumn; r++)
                {
                    Assert.True(gen1.TryGetRay(c, r, out var dir, out _));
                    var magSq = dir.LengthSquared();
                    Assert.InRange(magSq, 0.9998f, 1.0002f);
                    validated++;
                }
            }
            Assert.Equal(32 * 256, validated);

            var prev = -1f;
            for (var c = 0; c < profile.ColumnsPerFrame; c++)
            {
                Assert.True(gen1.TryGetRay(c, 0, out _, out var t));
                Assert.True(t > prev && t < 1.0f);
                prev = t;
            }

            Assert.True(gen1.TryGetRay(0, 16, out var d0, out _));
            Assert.True(gen1.TryGetRay(profile.ColumnsPerFrame / 2, 16, out var dHalf, out _));
            Assert.True(gen1.TryGetRay(profile.ColumnsPerFrame / 4, 16, out var dQuarter, out _));
            Assert.True((d0.X * dHalf.X + d0.Z * dHalf.Z) < -0.99f);
            Assert.True(Math.Abs(d0.X * dQuarter.X + d0.Z * dQuarter.Z) < 0.01f);

            var frame = new PointCloudFrame { UnixNs = 1_000_000_000UL, FrameId = "test_frame" };
            frame.Points.Add(new PointCloudPoint(1f, 0f, 0f) { Intensity = 0.5f, Ring = 1 });
            frame.Points.Add(new PointCloudPoint(0f, 2f, 0f) { Reflectivity = 0.3f, Ring = 2 });
            frame.Points.Add(new PointCloudPoint(0f, 0f, 3f) { Intensity = 0.8f, TimeOffsetSeconds = 0.05f });
            frame.Points.Add(new PointCloudPoint(-1f, -1f, 1f));
            var packed = PointCloudPackedDataBuilder.Build(frame);
            Assert.True(packed.Data.Length > 0 && packed.PointStride > 0 && packed.Fields.Count >= 3);
            Assert.True(PointCloudMessageBuilder.CreateJson(frame).PointStride > 0);
            Assert.True(PointCloudMessageBuilder.CreateProtobuf(frame).PointStride > 0);
        }

        /// <summary>Model registry coverage, spinning equivalence, scan modes, Mid-360 rosette, OS-2-128 fidelity, and metadata schemas hold.</summary>
        [Fact]
        public void LidarModelRegistrySpinningEquivalenceModesRosetteAndMetadataFormatsHold()
        {
            Assert.True(LidarModelRegistry.All.Count >= 17);
            Assert.True(LidarModelRegistry.All.Select(s => s.Vendor).Distinct().Count() >= 4);
            foreach (var spec in LidarModelRegistry.All)
            {
                var mode = spec.Modes?[0] ?? "";
                var step = spec.Kind == LidarScanKind.Spinning ? 4 : 1;
                var pattern = LidarScanPatternFactory.Create(spec, mode, step);
                Assert.NotNull(pattern);
                Assert.True(pattern.RayCount > 0);
                if (spec.Kind == LidarScanKind.Spinning)
                    Assert.InRange(pattern.ScanRateHz, double.Epsilon, 100.0);
            }

            Assert.True(LidarModelRegistry.TryGet(LidarVendor.Ouster, "OS-2-128", out var os2));
            var os2Full = LidarScanPatternFactory.Create(os2, "2048x10", 1);
            Assert.Equal(128 * 2048, os2Full.RayCount);
            Assert.Equal(10.0, os2Full.ScanRateHz, 4);
            Assert.True(LidarScanPatternFactory.Create(os2, "2048x10", 4).RayCount < os2Full.RayCount);

            var profile = LidarProfileLoader.CreateOs132Default();
            var spin = LidarScanPatternFactory.FromProfile(profile, 4);
            var gen = new LidarRayGenerator(profile, 4);
            Assert.Equal(8192, spin.RayCount);
            var effCols = profile.ColumnsPerFrame / 4;
            Assert.True(spin.TryGetRay(0, 0, out var s0, out _));
            Assert.True(spin.TryGetRay(effCols / 4, 0, out var sq, out _));
            Assert.True(Math.Abs(s0.X - sq.X) > 0.5f);

            var prev = -1f;
            for (var i = 0; i < 100; i++)
            {
                Assert.True(spin.TryGetRay(i, 0, out var d, out var t));
                Assert.InRange(d.LengthSquared(), 0.9998f, 1.0002f);
                Assert.True(t >= 0f && t > prev && t < 1f);
                prev = t;
            }
            for (var i = 0; i < 300; i++)
            {
                Assert.True(spin.TryGetRay(i, 0, out var p, out _));
                Assert.True(gen.TryGetRay((i % effCols) * 4, i / effCols, out var g, out _));
                Assert.True(Math.Abs(p.X - g.X) < 1e-5f && Math.Abs(p.Y - g.Y) < 1e-5f && Math.Abs(p.Z - g.Z) < 1e-5f);
            }

            Assert.True(LidarModelRegistry.TryGet(LidarVendor.Ouster, "OS-1-32", out var os1));
            var p1024 = LidarScanPatternFactory.Create(os1, "1024x10", 4);
            var p2048 = LidarScanPatternFactory.Create(os1, "2048x10", 4);
            var p512 = LidarScanPatternFactory.Create(os1, "512x20", 4);
            Assert.Equal(p1024.RayCount * 2, p2048.RayCount);
            Assert.Equal(10.0, p1024.ScanRateHz, 9);
            Assert.Equal(20.0, p512.ScanRateHz, 9);

            Assert.True(LidarModelRegistry.TryGet(LidarVendor.Livox, "Mid-360", out var mid360));
            var rosette = LidarScanPatternFactory.Create(mid360, "", 1);
            Assert.Equal(mid360.BeamsPerFrame, rosette.RayCount);
            for (var i = 0; i < 100; i++)
            {
                Assert.True(rosette.TryGetRay(i, 0, out var d, out _));
                Assert.True(float.IsFinite(d.X) && float.IsFinite(d.Y) && float.IsFinite(d.Z));
            }
            Assert.True(rosette.TryGetRay(0, 0, out var r0, out _));
            Assert.True(rosette.TryGetRay(0, 1, out var r1, out _));
            Assert.True(Math.Abs(r0.X - r1.X) + Math.Abs(r0.Y - r1.Y) + Math.Abs(r0.Z - r1.Z) > 1e-6f);

            var legacyAlts = string.Join(",", Enumerable.Range(0, 16).Select(i => (15.0 - i * 2.0).ToString("F1", System.Globalization.CultureInfo.InvariantCulture)));
            var legacyJson = "{\"pixels_per_column\":16,\"columns_per_frame\":1024,\"columns_per_packet\":16,\"beam_altitude_angles\":[" + legacyAlts + "],\"beam_azimuth_angles\":[" + string.Join(",", Enumerable.Repeat("0.0", 16)) + "]}";
            Assert.True(LidarProfileLoader.TryParseFromJson(legacyJson, "1024x10", out var lp, out var le), le);
            Assert.Equal(16, lp.PixelsPerColumn);
            Assert.Equal(16, lp.BeamAltitudeAngles.Length);

            var v2Alts = string.Join(",", Enumerable.Range(0, 32).Select(i => (16.6 - i * 1.1).ToString("F1", System.Globalization.CultureInfo.InvariantCulture)));
            var v2Json = "{\"sensor_info\":{\"prod_line\":\"OS-1-128\"},\"beam_intrinsics\":{\"beam_altitude_angles\":[" + v2Alts + "],\"lidar_origin_to_beam_origin_mm\":15.806},\"lidar_data_format\":{\"pixels_per_column\":32,\"columns_per_frame\":2048,\"columns_per_packet\":16},\"config_params\":{\"lidar_mode\":\"2048x10\"}}";
            Assert.True(LidarProfileLoader.TryParseFromJson(v2Json, null, out var vp, out var ve), ve);
            Assert.Equal(32, vp.PixelsPerColumn);
            Assert.Equal(2048, vp.ColumnsPerFrame);
            Assert.Equal(10.0, vp.ScanRateHz, 9);
            Assert.Equal("OS-1-128", vp.ProductLine);

            var nestedJson = "{\"prod_line\":\"OS-2-128\",\"lidar_mode\":\"1024x10\",\"beam_altitude_angles\":[" + v2Alts + "],\"beam_azimuth_angles\":[],\"data_format\":{\"pixels_per_column\":32,\"columns_per_frame\":1024,\"columns_per_packet\":16}}";
            Assert.True(LidarProfileLoader.TryParseFromJson(nestedJson, null, out var np, out var ne), ne);
            Assert.Equal(32, np.PixelsPerColumn);
            Assert.Equal(1024, np.ColumnsPerFrame);
        }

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

        [Fact]
        public void LidarModelRegistryPreservesOrderAndSingletonCatalog()
        {
            var all = LidarModelRegistry.All;
            var allAgain = LidarModelRegistry.All;
            Assert.Same(all, allAgain);
            Assert.NotEmpty(all);
            Assert.True(LidarModelRegistry.TryGet(LidarVendor.Ouster, "OS-1-32", out var os132));
            Assert.NotNull(os132);
            Assert.Equal(LidarVendor.Ouster, os132.Vendor);
            Assert.Equal("OS-1-32", os132.Model);
            Assert.False(LidarModelRegistry.TryGet(LidarVendor.Ouster, "missing-model", out var missing));
            Assert.Null(missing);

            var ouster = LidarModelRegistry.ForVendor(LidarVendor.Ouster).ToList();
            Assert.NotEmpty(ouster);
            Assert.All(ouster, spec => Assert.Equal(LidarVendor.Ouster, spec.Vendor));
            Assert.True(ouster.Select(s => s.Model).SequenceEqual(all.Where(s => s.Vendor == LidarVendor.Ouster).Select(s => s.Model)));
        }

        private static LidarProfile ValidProfile()
            => new LidarProfile
            {
                ProductLine = "Custom",
                LidarMode = "16x10",
                PixelsPerColumn = 1,
                ColumnsPerFrame = 16,
                ColumnsPerPacket = 16,
                ScanRateHz = 10.0,
                MinRangeMeters = 0.1,
                LidarOriginToBeamOriginMeters = 0.03618,
                BeamAltitudeAngles = new[] { 0.0 },
                BeamAzimuthAngles = new[] { 0.0 }
            };
    }
}
