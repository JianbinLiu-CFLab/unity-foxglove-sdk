// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 173-085 Unity review regression checks.

using System;
using Xunit;

using Unity.FoxgloveSDK.UnitTests.Harness;
namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    [Trait("Phase", "173-085")]
    [Trait("Domain", "UnityReview")]
    public sealed class PackagedClockOffsetTests
    {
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
    }
}
