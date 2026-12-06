// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 173-085 Unity review regression checks.

using System;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "173-085")]
    [Trait("Domain", "UnityReview")]
    public sealed class Phase173085ReviewTests
    {
        [Fact]
        public void VirtualImuEditorCachesInspectorPropertiesPerInstance()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/Sensors/VirtualImuEditor.cs");
            var onEnable = TestSources.ExtractMethod(source, "private void OnEnable()");

            Assert.Contains("private bool _showAdvancedImuModel;", source, StringComparison.Ordinal);
            Assert.DoesNotContain("static bool _showAdvancedImuModel", source, StringComparison.Ordinal);
            Assert.Contains("CacheProperties();", onEnable, StringComparison.Ordinal);
            Assert.Contains("private readonly SerializedProperty[] _orientationCovarianceElements", source, StringComparison.Ordinal);
            Assert.Contains("CacheCovarianceElements(_orientationCovarianceProperty", source, StringComparison.Ordinal);
            Assert.DoesNotContain("DrawProperty(string propertyName", source, StringComparison.Ordinal);
        }

        [Fact]
        public void SystemInfoPublisherUsesBaseManagerResolutionCooldown()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxgloveSystemInfoPublisher.cs");
            var update = TestSources.ExtractMethod(source, "private void Update()");

            Assert.Contains("if (!EnsureManagerAvailable()) return;", update, StringComparison.Ordinal);
            Assert.DoesNotContain("ResolveManager();", update, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void ScalableClockAcquiresItsOffsetWithoutHoldingTheUnitySnapshotLock(string distro)
        {
            var path = PackagedRosClockTests.PackagedClockPath(distro, "ROS2ScalableTimeSource");
            var assembly = PackagedRosClockTests.CompileInstalledClock(path, TestSources.Text(path));
            assembly.GetType("ROS2.Ros2cs", true).GetField("Available").SetValue(null, true);
            var type = assembly.GetType("ROS2.ROS2ScalableTimeSource", true);
            using var clock = (IDisposable)Activator.CreateInstance(type);
            var snapshotLock = type.GetField("mutex", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(clock);
            var reads = 0;
            Action observeRead = () =>
            {
                Assert.False(System.Threading.Monitor.IsEntered(snapshotLock));
                reads++;
            };
            assembly.GetType("ROS2.Clock", true).GetField("BeforeRead").SetValue(null, observeRead);
            assembly.GetType("UnityEngine.Time", true).GetField("timeScale").SetValue(null, 0.5f);
            var values = new object[] { 0, 0u };
            var read = type.GetMethod("GetTime");
            Assert.True((bool)read.Invoke(clock, values));
            Assert.True((bool)read.Invoke(clock, values));
            Assert.Equal(1, reads);
        }

        [Fact]
        public void CameraCalibrationPublisherCachesFallbackCameraAndFixedMatrices()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraCalibrationPublisher.cs");
            var build = TestSources.ExtractMethod(source, "private CameraCalibrationMessage BuildCalibration");
            var resolve = TestSources.ExtractMethod(source, "private Camera ResolveSourceCamera");

            Assert.Contains("private readonly double[] _k = new double[9];", source, StringComparison.Ordinal);
            Assert.Contains("private readonly double[] _r = new double[9];", source, StringComparison.Ordinal);
            Assert.Contains("private readonly double[] _p = new double[12];", source, StringComparison.Ordinal);
            Assert.Contains("private Camera _cachedMainCamera;", source, StringComparison.Ordinal);
            Assert.Contains("WriteMatrices(fx, fy, cx, cy);", build, StringComparison.Ordinal);
            Assert.DoesNotContain("new[] { fx", build, StringComparison.Ordinal);
            Assert.Contains("now < _nextMainCameraResolveTime", resolve, StringComparison.Ordinal);
            Assert.Contains("_cachedMainCamera = Camera.main;", resolve, StringComparison.Ordinal);
        }
    }
}
