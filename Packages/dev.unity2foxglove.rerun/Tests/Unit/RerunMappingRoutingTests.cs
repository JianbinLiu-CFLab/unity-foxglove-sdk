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
        public void StartAfterDisposeDoesNotReopenDeferredSession()
        {
            var directory = NewDirectory();
            var session = NewDeferredSession(1, directory);
            try
            {
                session.Dispose();
                session.StartOutput();
                Assert.False(session.IsRunning);
                Assert.False(File.Exists(session.RecordingPath));
            }
            finally
            {
                session.Dispose();
                Directory.Delete(directory, recursive: true);
            }
        }

        [Fact]
        public void DisposingDeferredSessionPreventsAConcurrentStartFromReopeningIt()
        {
            for (var iteration = 0; iteration < 128; iteration++)
            {
                var directory = NewDirectory();
                var session = NewDeferredSession((ulong)iteration + 1, directory);
                try
                {
                    Parallel.Invoke(session.StartOutput, session.Dispose);
                    Assert.False(session.IsRunning);
                }
                finally
                {
                    session.Dispose();
                    Directory.Delete(directory, recursive: true);
                }
            }
        }

        private static string NewDirectory()
        {
            var directory = Path.Combine(
                Path.GetTempPath(),
                "rerun-session-race-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            return directory;
        }

        private static RerunTransportSession NewDeferredSession(ulong generation, string directory)
            => new RerunTransportSession(
                generation,
                "race",
                Path.Combine(directory, "recording.rrd"),
                16,
                1024 * 1024L,
                5000,
                deferStart: true);
    }
}
