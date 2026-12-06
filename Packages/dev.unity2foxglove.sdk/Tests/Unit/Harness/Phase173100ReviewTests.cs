// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "173-100")]
    public sealed class Phase173100ReviewTests
    {
        [Fact]
        public void ProtoChannelDocumentsPerCallSerializationAllocation()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Channels/FoxgloveProtoChannel.cs");

            Assert.Contains("ToByteArray()", source, StringComparison.Ordinal);
            Assert.Contains("allocates once per call", source, StringComparison.Ordinal);
        }

        [Fact]
        public void Ros2BridgeSampleScriptValidatesUserControlledLaunchValues()
        {
            var source = TestSources.Text("Tools/ros2_bridge/unity2foxglove_ros2_bridge/scripts/run_bridge_sample.sh");

            Assert.Contains("PORT must be a number between 1 and 65535.", source, StringComparison.Ordinal);
            Assert.Contains("10#$PORT", source, StringComparison.Ordinal);
            Assert.Contains("PAYLOAD_FORMAT must be one of", source, StringComparison.Ordinal);
            Assert.Contains("cdr-with-encapsulation|cdr-body-only", source, StringComparison.Ordinal);
        }

        private delegate bool ReadRosTime(out int seconds, out uint nanoseconds);

        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void PackagedClockSurvivesBackwardWallClockCorrection(string distro)
        {
            var directory = $"Packages/dev.unity2foxglove.ros2forunity.runtime.{distro}.win64/Runtime/Ros2ForUnity/Scripts/Time/";
            var trees = new[] { "DotnetTimeSource.cs", "TimeUtils.cs", "ITimeSource.cs" }
                .Select(file => CSharpSyntaxTree.ParseText(TestSources.Text(directory + file)));
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path));
            var compilation = CSharpCompilation.Create("PackagedClock_" + distro, trees, references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var compiled = new MemoryStream();
            var emitted = compilation.Emit(compiled);
            Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
            var type = Assembly.Load(compiled.ToArray()).GetType("ROS2.DotnetTimeSource", throwOnError: true);
            var clock = Activator.CreateInstance(type);
            var read = type.GetMethod("GetTime").CreateDelegate<ReadRosTime>(clock);
            const BindingFlags instanceField = BindingFlags.Instance | BindingFlags.NonPublic;
            ((Stopwatch)type.GetField("stopwatch", instanceField).GetValue(clock)).Reset();
            var anchor = type.GetField("systemTimeIntervalStart", instanceField);

            anchor.SetValue(clock, 101.75);
            Assert.True(read(out var sec, out var nsec));
            Assert.Equal((101, 750000000u), (sec, nsec));
            anchor.SetValue(clock, 99.25);
            Assert.True(read(out sec, out nsec));
            Assert.Equal((101, 750000000u), (sec, nsec));
            anchor.SetValue(clock, 102.125);
            Assert.True(read(out sec, out nsec));
            Assert.Equal((102, 125000000u), (sec, nsec));
        }
    }
}
