// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

using Unity.FoxgloveSDK.UnitTests.Harness;
namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    public sealed class PackagedClockOwnershipTests
    {
        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public async Task ClockDisposalWaitsForAnActiveTimestampRead(string distro)
        {
            var path = PackagedRosClockTests.PackagedClockPath(distro, "ROS2Clock");
            var assembly = PackagedRosClockTests.CompileInstalledClock(path, TestSources.Text(path) + ClockOwnerHost);
            var source = Activator.CreateInstance(assembly.GetType("ROS2.ROS2TimeSource", true));
            var clock = (IDisposable)Activator.CreateInstance(assembly.GetType("ROS2.ROS2Clock", true), source);
            var stamp = Activator.CreateInstance(assembly.GetType("builtin_interfaces.msg.Time", true));
            var update = clock.GetType().GetMethod("UpdateROSClockTime", new[] { stamp.GetType() });
            using var reading = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            using var disposing = new ManualResetEventSlim();
            var disposalCount = 0;
            source.GetType().GetField("OnRead").SetValue(source, (Action)(() =>
            {
                reading.Set();
                if (!release.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException();
            }));
            source.GetType().GetField("OnDispose").SetValue(source,
                (Action)(() => Interlocked.Increment(ref disposalCount)));
            var reader = Task.Factory.StartNew(() => update.Invoke(clock, new[] { stamp }),
                CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            var closer = new Thread(() => { disposing.Set(); clock.Dispose(); }) { IsBackground = true };
            try
            {
                Assert.True(reading.Wait(TimeSpan.FromSeconds(5)));
                closer.Start();
                Assert.True(disposing.Wait(TimeSpan.FromSeconds(5)));
                Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref disposalCount) != 0
                    || (closer.ThreadState & ThreadState.WaitSleepJoin) != 0, TimeSpan.FromSeconds(5)));
                Assert.Equal(0, Volatile.Read(ref disposalCount));
            }
            finally
            {
                release.Set();
                await reader;
                if (closer.IsAlive) Assert.True(closer.Join(TimeSpan.FromSeconds(5)));
            }
            Assert.Equal(1, disposalCount);
            Assert.Equal(7, stamp.GetType().GetField("Sec").GetValue(stamp));
            var failure = Assert.Throws<TargetInvocationException>(() => update.Invoke(clock, new[] { stamp }));
            Assert.IsType<ObjectDisposedException>(failure.InnerException);
            clock.Dispose();
            Assert.Equal(1, disposalCount);
        }

        private const string ClockOwnerHost = @"
namespace builtin_interfaces.msg { public class Time { public int Sec; public uint Nanosec; } }
namespace rosgraph_msgs.msg { public class Clock { public builtin_interfaces.msg.Time Clock_; } }
namespace ROS2 {
    public interface MessageWithHeader { void UpdateHeaderTime(int seconds, uint nanos); }
    public class ROS2TimeSource : ITimeSource, System.IDisposable {
        public System.Action OnRead;
        public System.Action OnDispose;
        public bool GetTime(out int seconds, out uint nanos) { OnRead(); seconds = 7; nanos = 8; return true; }
        void System.IDisposable.Dispose() => OnDispose();
    }
}";
    }
}
