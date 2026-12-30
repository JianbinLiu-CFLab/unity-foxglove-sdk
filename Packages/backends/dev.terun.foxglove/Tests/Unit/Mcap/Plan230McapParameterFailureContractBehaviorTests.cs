using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    public sealed class Plan230McapParameterFailureContractBehaviorTests
    {
        [Fact]
        public void ClockFailureDuringParameterMetadataWriteIsIsolatedAndLaterUpdateIsRecorded()
        {
            var directory = Path.Combine(Path.GetTempPath(), "plan230-mcap-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "parameters.mcap");
            var logger = new RecordingLogger();
            var clock = new SequencedClock();
            var parameters = new FoxgloveParameterStore(logger);

            try
            {
                using (var session = new FoxgloveSession("plan230", new NoopTransport(), clock, logger: logger))
                using (var controller = new RecordingController(logger, clock))
                {
                    parameters.Register("/plan230/gain", 1, "number", writable: true);
                    controller.Enable(path);
                    controller.AttachToSession(parameters, session);

                    Assert.True(parameters.TrySetFromClient("/plan230/gain", new JValue(7)));
                    Assert.True(parameters.TrySetFromClient("/plan230/gain", new JValue(8)));
                    controller.DetachFromSession();
                }

                Assert.Contains(logger.Warnings, warning => warning.Contains("parameter metadata write failed", StringComparison.Ordinal));
                using var reader = McapIndexedReader.OpenRead(path, McapSequentialReadLimits.UnlimitedForTests);
                var values = reader.MetadataIndexes
                    .Where(index => index.Name == "foxglove.parameters")
                    .Select(index => JObject.Parse(reader.ReadMetadata(index).Metadata.Values.Single()))
                    .Select(json => (int)json["value"])
                    .ToArray();
                Assert.Equal(new[] { 8 }, values);
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
        }

        private sealed class SequencedClock : IFoxgloveClock
        {
            private int _reads;

            public ulong NowNs
            {
                get
                {
                    _reads++;
                    if (_reads == 2)
                        throw new InvalidOperationException("clock probe failure");
                    return (ulong)(_reads * 100);
                }
            }
        }

        private sealed class RecordingLogger : IFoxgloveLogger
        {
            public List<string> Warnings { get; } = new List<string>();
            public void LogWarning(string message) => Warnings.Add(message ?? string.Empty);
            public void LogError(string message) { }
        }

        private sealed class NoopTransport : IFoxgloveTransport
        {
            public bool IsRunning => false;
            public event Action<uint> OnClientConnected { add { } remove { } }
            public event Action<uint> OnClientDisconnected { add { } remove { } }
            public event Action<uint, string> OnTextReceived { add { } remove { } }
            public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }
            public void Start(string host, int port) { }
            public void Stop() { }
            public void BroadcastText(string json) { }
            public void BroadcastBinary(byte[] data) { }
            public void SendText(uint clientId, string json) { }
            public void SendBinary(uint clientId, byte[] data) { }
            public void Dispose() { }
        }
    }
}
