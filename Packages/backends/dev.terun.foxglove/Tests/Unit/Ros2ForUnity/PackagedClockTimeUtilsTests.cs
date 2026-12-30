// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    public sealed class PackagedClockTimeUtilsTests
    {
        private delegate void TimeFromTotalSecondsDelegate(in double secondsIn, out int seconds, out uint nanoseconds);

        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void TimeUtilsRejectsNaNInfinityAndOverflowAcrossDistros(string distro)
        {
            var directory = $"Packages/ros2/runtimes/dev.terun.ros2.runtime.{distro}.win64/Runtime/Ros2ForUnity/Scripts/Time/";
            var tree = CSharpSyntaxTree.ParseText(TestSources.Text(directory + "TimeUtils.cs"));
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path));
            var compilation = CSharpCompilation.Create(
                "PackagedTimeUtils_" + distro,
                new[] { tree },
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var image = new MemoryStream();
            var emitted = compilation.Emit(image);
            Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));

            var method = Assembly.Load(image.ToArray())
                .GetType("ROS2.TimeUtils", throwOnError: true)
                .GetMethod("TimeFromTotalSeconds", BindingFlags.Public | BindingFlags.Static);
            var convert = method.CreateDelegate<TimeFromTotalSecondsDelegate>();

            convert(12.25, out var sec, out var nsec);
            Assert.Equal((12, 250_000_000u), (sec, nsec));

            Assert.Throws<ArgumentOutOfRangeException>(() => convert(double.NaN, out _, out _));
            Assert.Throws<ArgumentOutOfRangeException>(() => convert(double.PositiveInfinity, out _, out _));
            Assert.Throws<OverflowException>(() => convert((double)int.MaxValue + 1.0, out _, out _));
            Assert.Throws<OverflowException>(() => convert((double)int.MinValue - 1.0, out _, out _));
        }
    }
}
