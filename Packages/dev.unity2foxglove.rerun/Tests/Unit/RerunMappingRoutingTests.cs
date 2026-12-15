using System;
using System.IO;
using System.Threading.Tasks;
using Unity.FoxgloveSDK.Rerun;
using Xunit;

namespace Unity.FoxgloveSDK.Rerun.UnitTests
{
    public sealed class RerunMappingRoutingTests
    {
        [Fact]
        public void GroupedMemberPathCannotCollideWithAnIndependentTopic()
        {
            var independent = RerunEntityPathMapper.MapTopic("/robot/speed");
            var grouped = RerunEntityPathMapper.MapGroupedMember("/robot", "speed");

            Assert.Equal("telemetry/robot/speed", independent);
            Assert.Equal("telemetry/robot/__foxrun_grouped/speed", grouped);
            Assert.NotEqual(independent, grouped);
            Assert.Throws<ArgumentException>(
                () => RerunEntityPathMapper.MapTopic("/__foxrun_grouped/robot/speed"));
            Assert.Throws<ArgumentException>(
                () => RerunEntityPathMapper.MapTopic("/robot/__foxrun_grouped/speed"));
        }

        [Fact]
        public void DisposingDeferredSessionPreventsAConcurrentStartFromReopeningIt()
        {
            for (var iteration = 0; iteration < 128; iteration++)
            {
                var directory = Path.Combine(
                    Path.GetTempPath(),
                    "rerun-session-race-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
                var session = new RerunTransportSession(
                    (ulong)iteration + 1,
                    "race",
                    Path.Combine(directory, "recording.rrd"),
                    16,
                    1024 * 1024L,
                    5000,
                    deferStart: true);
                try
                {
                    Parallel.Invoke(session.StartOutput, session.Dispose);
                    session.Dispose();
                    Assert.False(session.IsRunning);
                }
                finally
                {
                    session.Dispose();
                    if (Directory.Exists(directory))
                        Directory.Delete(directory, recursive: true);
                }
            }
        }
    }
}
