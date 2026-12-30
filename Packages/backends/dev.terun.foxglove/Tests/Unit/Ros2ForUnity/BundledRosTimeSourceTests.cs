// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using System.Reflection;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using System.Threading;
using Xunit;
using static Unity.FoxgloveSDK.UnitTests.Ros2ForUnity.PackagedRosClockTests;

using Unity.FoxgloveSDK.UnitTests.Harness;
namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    public sealed class BundledRosTimeSourceTests
    {
        [Theory]
        [InlineData("jazzy")]
        [InlineData("humble")]
        [InlineData("lyrical")]
        public void PackagedTimeSourcesPreservePrecisionAndOwnership(string distro)
        {
            var path = PackagedClockPath(distro, "UnityTimeSource");
            var units = new[] { "UnityTimeSource", "DotnetTimeSource", "ROS2ScalableTimeSource" }
                .Select(name => SyntaxFactory.ParseCompilationUnit(TestSources.Text(PackagedClockPath(distro, name))))
                .ToArray();
            var combined = SyntaxFactory.CompilationUnit()
                .AddUsings(units.SelectMany(unit => unit.Usings)
                    .Append(SyntaxFactory.ParseCompilationUnit("using Debug = UnityEngine.Debug;\n").Usings.Single())
                    .ToArray())
                .AddMembers(units.SelectMany(unit => unit.Members).ToArray());
            var assembly = CompileInstalledClock(path, combined.ToFullString());
            var api = assembly.GetType("ROS2.ITimeSource", true);
            Assert.True(api.IsInterface);
            var read = api.GetMethod("GetTime");
            Assert.Equal(typeof(bool), read.ReturnType);
            Assert.All(read.GetParameters(), p => Assert.True(p.IsOut));
            var time = assembly.GetType("UnityEngine.Time", true);
            var seconds = time.GetField("timeAsDouble");
            var scale = time.GetField("timeScale");
            var unity = ReadPackagedSource(assembly, read, "UnityTimeSource", out _);
            seconds.SetValue(null, 1700000000.0000002384185791015625);
            Assert.Equal((1700000000, 238u), ClockSample(unity));
            seconds.SetValue(null, 11.125);
            Assert.Equal((1700000000, 238u), BackgroundClockSample(unity));
            Assert.Equal((11, 125000000u), ClockSample(unity));

            assembly.GetType("ROS2.Ros2cs", true).GetField("Available").SetValue(null, true);
            var scaled = ReadPackagedSource(assembly, read, "ROS2ScalableTimeSource", out var clock);
            using ((IDisposable)clock)
            {
                scale.SetValue(null, 2f);
                Assert.Equal((1700000000, 125000000u), ClockSample(scaled));
                seconds.SetValue(null, 12.625);
                Assert.Equal((1700000000, 125000000u), BackgroundClockSample(scaled));
                Assert.Equal((1700000001, 625000000u), ClockSample(scaled));
            }

            var wall = ReadPackagedSource(assembly, read, "DotnetTimeSource", out var source);
            const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
            var start = source.GetType().GetField("systemTimeIntervalStart", fields);
            ((Stopwatch)source.GetType().GetField("stopwatch", fields).GetValue(source)).Reset();
            start.SetValue(source, 100.75);
            Assert.Equal((100, 750000000u), ClockSample(wall));
            start.SetValue(source, 98.5);
            Assert.Equal((100, 750000000u), ClockSample(wall));
            start.SetValue(source, 101.25);
            Assert.Equal((101, 250000000u), ClockSample(wall));
        }

        private static TryReadClock ReadPackagedSource(Assembly assembly, MethodInfo read,
            string name, out object source)
        {
            source = Activator.CreateInstance(assembly.GetType("ROS2." + name, true));
            return read.CreateDelegate<TryReadClock>(source);
        }

        private static (int, uint) ClockSample(TryReadClock read)
        {
            Assert.True(read(out int seconds, out uint nanos));
            return (seconds, nanos);
        }

        private static (int, uint) BackgroundClockSample(TryReadClock read)
        {
            (int, uint) sample = default;
            Exception error = null;
            var thread = new Thread(() =>
            {
                try { sample = ClockSample(read); }
                catch (Exception ex) { error = ex; }
            }) { IsBackground = true };
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
            Assert.Null(error);
            return sample;
        }
    }
}
