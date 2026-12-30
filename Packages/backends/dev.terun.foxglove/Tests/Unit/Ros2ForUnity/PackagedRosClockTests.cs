// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

using Unity.FoxgloveSDK.UnitTests.Harness;
namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    public sealed class PackagedRosClockTests
    {
        internal delegate bool TryReadClock(out int seconds, out uint nanoseconds);

        [Theory]
        [InlineData("humble", "ROS2TimeSource")]
        [InlineData("humble", "ROS2ScalableTimeSource")]
        [InlineData("jazzy", "ROS2TimeSource")]
        [InlineData("jazzy", "ROS2ScalableTimeSource")]
        [InlineData("lyrical", "ROS2TimeSource")]
        [InlineData("lyrical", "ROS2ScalableTimeSource")]
        public void DisposedClockCannotReopenItsNativeClock(string distro, string typeName)
        {
            var path = PackagedClockPath(distro, typeName);
            var assembly = CompileInstalledClock(path, TestSources.Text(path));
            assembly.GetType("ROS2.Ros2cs", true).GetField("Available").SetValue(null, true);
            var type = assembly.GetType("ROS2." + typeName, true);
            var clock = (IDisposable)Activator.CreateInstance(type);
            var read = type.GetMethod("GetTime").CreateDelegate<TryReadClock>(clock);
            try
            {
                Assert.True(read(out _, out _));
                clock.Dispose();
                Assert.False(read(out var seconds, out var nanos));
                Assert.Equal((0, 0u), (seconds, nanos));
                clock.Dispose();
                Assert.Equal(1, (int)assembly.GetType("ROS2.Clock", true).GetField("Releases").GetValue(null));
            }
            finally
            {
                clock.Dispose();
            }
        }

        internal static string PackagedClockPath(string distro, string typeName)
            => "Packages/ros2/runtimes/dev.terun.ros2.runtime." + distro
                + ".win64/Runtime/Ros2ForUnity/Scripts/Time/" + typeName + ".cs";

        internal static Assembly CompileInstalledClock(string path, string source)
        {
            var folder = Path.GetDirectoryName(path);
            var sources = new[] {
                source, TestSources.Text(Path.Combine(folder, "TimeUtils.cs")),
                TestSources.Text(Path.Combine(folder, "ITimeSource.cs")), ClockHost
            };
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator).Select(file => MetadataReference.CreateFromFile(file));
            var compilation = CSharpCompilation.Create("PackagedRosClock_" + Guid.NewGuid().ToString("N"),
                sources.Select(text => CSharpSyntaxTree.ParseText(text)), references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var image = new MemoryStream();
            var emitted = compilation.Emit(image);
            Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
            return Assembly.Load(image.ToArray());
        }

        private const string ClockHost = @"
namespace UnityEngine {
    public static class Time { public static float timeScale = 1f; public static double timeAsDouble; }
    public static class Debug {
        public static int Warnings;
        public static void Log(string text) {}
        public static void LogWarning(string text) => System.Threading.Interlocked.Increment(ref Warnings);
    }
}
namespace ROS2 {
    public static class Ros2cs { public static bool Available; public static bool Ok() => Available; }
    public struct RosTime { public int sec; public uint nanosec; public double Seconds => sec + nanosec * 1e-9; }
    public class Clock : System.IDisposable {
        public static int Releases;
        public static System.Action BeforeRead;
        public RosTime Now { get { BeforeRead?.Invoke(); return new RosTime { sec = 1700000000, nanosec = 125000000 }; } }
        public void Dispose() => Releases++;
    }
}";
    }
}
