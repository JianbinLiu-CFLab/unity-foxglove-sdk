// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 173-090 review regressions for runtime and optional ROS2 package findings.

using System;
using System.IO;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    [Trait("Phase", "173-090")]
    [Trait("Domain", "Review")]
    public sealed class Phase173090ReviewTests
    {
        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void Ros2TimeSourcesDoNotRecreateClocksAfterDispose(string distro)
        {
            var assembly = Harness.Phase173087ReviewTests.CompilePackagedRosClocks(distro);
            assembly.GetType("ROS2.Ros2cs", true).GetField("Available").SetValue(null, true);
            var releases = assembly.GetType("ROS2.Clock", true).GetField("Releases");
            foreach (var name in new[] { "ROS2TimeSource", "ROS2ScalableTimeSource" })
            {
                var type = assembly.GetType("ROS2." + name, true);
                var source = (IDisposable)Activator.CreateInstance(type);
                var read = type.GetMethod("GetTime");
                var values = new object[] { 0, 0u };
                var before = (int)releases.GetValue(null);
                try
                {
                    Assert.True((bool)read.Invoke(source, values));
                    source.Dispose();
                    Assert.False((bool)read.Invoke(source, values));
                    Assert.Equal(new object[] { 0, 0u }, values);
                }
                finally
                {
                    source.Dispose();
                }
                Assert.Equal(before + 1, (int)releases.GetValue(null));
            }
        }

        [Fact]
        public void RemoteManifestTimestampGuardNoLongerChecksUnreachableInt64Range()
        {
            var source = Text("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Remote/RemoteMcapOfficialManifestSerializer.cs");

            Assert.DoesNotContain("seconds > long.MaxValue", source, StringComparison.Ordinal);
            Assert.Contains("MaxDateTimeOffsetUnixSeconds", source, StringComparison.Ordinal);

            var manifest = new RemoteMcapManifest();
            manifest.Sources.Add(new RemoteMcapSource
            {
                DataUrl = "/data",
                StartTimeNs = 1_500_000_000UL,
                EndTimeNs = 1_500_000_001UL
            });
            var json = RemoteMcapOfficialManifestSerializer.Serialize(manifest);
            Assert.Contains("\"startTime\":\"1970-01-01T00:00:01.5Z\"", json, StringComparison.Ordinal);
        }

        [Fact]
        public void ChannelGenerationValidationUsesVolatileRead()
        {
            var source = Text("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Channels.cs");

            Assert.Contains("using System.Threading;", source, StringComparison.Ordinal);
            Assert.Contains("Volatile.Read(ref _connectionState.ChannelSessionGeneration)", source, StringComparison.Ordinal);
        }

        [Fact]
        public void FoxgloveSchemaAttributeDoesNotFlowToSubclasses()
        {
            var inherited = Attribute.GetCustomAttribute(
                typeof(DerivedSchemaDto),
                typeof(FoxgloveSchemaAttribute),
                inherit: true);

            Assert.Null(inherited);
            Assert.Equal("review.Base", Attribute.GetCustomAttribute(
                typeof(BaseSchemaDto),
                typeof(FoxgloveSchemaAttribute)) is FoxgloveSchemaAttribute attr ? attr.SchemaName : null);
        }

        [Fact]
        public void SessionTimeBroadcasterInvalidRatesUseTenHertzBoundary()
        {
            var broadcaster = new SessionTimeBroadcaster();
            var startTicks = TimeSpan.TicksPerSecond * 3L;
            var defaultWindow = TimeSpan.TicksPerSecond / 10;

            Assert.True(broadcaster.TryReserveBroadcast(startTicks, float.NegativeInfinity));
            Assert.False(broadcaster.TryReserveBroadcast(startTicks + defaultWindow - 1, float.NegativeInfinity));
            Assert.True(broadcaster.TryReserveBroadcast(startTicks + defaultWindow, float.NegativeInfinity));
        }

        [Fact]
        public void CameraHealthPolicyStillTreatsZeroReadbackLimitAsQueuePressure()
        {
            var result = CameraPipelineHealthPolicy.Evaluate(new CameraPipelineHealthInput
            {
                Mode = CameraPipelineHealthMode.Balanced,
                PendingReadbacks = 1,
                MaxPendingReadbacks = 0,
                MaxEncodeQueueDepth = 2,
                MaxCompletedQueueDepth = 2,
                MaxVideoOutputQueueDepth = 1,
                Width = 640,
                Height = 480
            });

            Assert.False(result.AllowCapture);
            Assert.Equal(CameraPipelineHealthSkipReason.ReadbackQueueFull, result.SkipReason);
        }

        [Fact]
        public void CameraPublisherWarnsOnceForInvalidHealthLimits()
        {
            var diagnostics = Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Diagnostics.cs");
            var publisher = Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs");

            Assert.Contains("_cameraHealthLimitWarningIssued", publisher, StringComparison.Ordinal);
            Assert.Contains("WarnIfCameraHealthLimitsInvalid", diagnostics, StringComparison.Ordinal);
            Assert.Contains("Camera health queue limits must be positive", diagnostics, StringComparison.Ordinal);
        }

        [Fact]
        public void LidarRosetteTestsNameProbeFrequencies()
        {
            var source = Text("Packages/dev.unity2foxglove.sdk/Tests/Unit/Sensors/LidarProfileAndPatternTests.cs");

            Assert.Contains("RosetteAzimuthFrequencyRatio", source, StringComparison.Ordinal);
            Assert.Contains("RosettePositiveAzimuthProbeFrequency", source, StringComparison.Ordinal);
            Assert.Contains("RosettePositiveElevationProbeFrequency", source, StringComparison.Ordinal);
        }

        [FoxgloveSchema("review.Base")]
        private class BaseSchemaDto
        {
        }

        private sealed class DerivedSchemaDto : BaseSchemaDto
        {
        }

        private static string Text(string relativePath)
            => File.ReadAllText(Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar)));

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, ".git"))
                    || File.Exists(Path.Combine(dir.FullName, ".git")))
                    return dir.FullName;
                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not find repository root from test base directory.");
        }
    }
}
