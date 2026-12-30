// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Replay
// Purpose: Behavioral contract tests proving ReplayController.TickCore reuses its readonly _replayTickBuffer across ticks.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.UnitTests.Core.Session;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    /// <summary>
    /// Verifies that ReplayController.TickCore populates and reuses the controller-owned
    /// readonly _replayTickBuffer across consecutive ticks without replacing the backing list.
    /// </summary>
    [Trait("Domain", "Replay")]
    public sealed class ReplayTickBufferReuseContractTests
    {
        [Fact]
        public void ReplayControllerTickCoreReusesReadonlyTickBufferAcrossConsecutiveTicks()
        {
            var path = WriteMultiTickReplayFixture(new ulong[]
            {
                1_000UL, 2_000UL,
                3_000UL, 4_000UL,
                5_000UL, 6_000UL,
                7_000UL, 8_000UL
            });

            try
            {
                using var transport = new FoxgloveSessionWireTests.WireSessionTransport();
                using var session = new FoxgloveSession("replay-tick-buffer-reuse", transport);
                using var controller = new ReplayController(new ConsoleLogger(), null, null);

                var tickBufferField = typeof(ReplayController).GetField(
                    "_replayTickBuffer",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(tickBufferField);
                Assert.True(tickBufferField.IsInitOnly, "_replayTickBuffer must remain readonly.");

                var initialBuffer = (List<McapMessage>)tickBufferField.GetValue(controller);
                Assert.NotNull(initialBuffer);
                Assert.Empty(initialBuffer);

                controller.Enable(path, SchemaIdentityMode.Off);
                Assert.True(controller.IsEnabled, controller.LastEnableFailureMessage);
                controller.RegisterChannels(session);

                var replayChannelId = (uint)(McapReplayEngine.ReplayChannelIdBase | 1);
                transport.ConnectWireClient(1);
                transport.ReceiveWireText(
                    1,
                    "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":1,\"channelId\":" + replayChannelId + "}]}");

                controller.Tick(session, 2_000UL);
                Assert.Same(initialBuffer, tickBufferField.GetValue(controller));
                Assert.Equal(2, initialBuffer.Count);
                Assert.Equal(1_000UL, initialBuffer[0].LogTime);
                Assert.Equal(2_000UL, initialBuffer[1].LogTime);
                var steadyCapacity = initialBuffer.Capacity;
                Assert.True(steadyCapacity >= 2);

                controller.Tick(session, 4_000UL);
                Assert.Same(initialBuffer, tickBufferField.GetValue(controller));
                Assert.Equal(2, initialBuffer.Count);
                Assert.Equal(3_000UL, initialBuffer[0].LogTime);
                Assert.Equal(4_000UL, initialBuffer[1].LogTime);
                Assert.Equal(steadyCapacity, initialBuffer.Capacity);

                controller.Tick(session, 6_000UL);
                Assert.Same(initialBuffer, tickBufferField.GetValue(controller));
                Assert.Equal(2, initialBuffer.Count);
                Assert.Equal(5_000UL, initialBuffer[0].LogTime);
                Assert.Equal(6_000UL, initialBuffer[1].LogTime);
                Assert.Equal(steadyCapacity, initialBuffer.Capacity);

                controller.Tick(session, 8_000UL);
                Assert.Same(initialBuffer, tickBufferField.GetValue(controller));
                Assert.Equal(2, initialBuffer.Count);
                Assert.Equal(7_000UL, initialBuffer[0].LogTime);
                Assert.Equal(8_000UL, initialBuffer[1].LogTime);
                Assert.Equal(steadyCapacity, initialBuffer.Capacity);

                var deliveredCount = transport.BinaryFrames.Count(
                    frame => frame.Frame != null && frame.Frame.Length > 0 && frame.Frame[0] == ServerOpcode.MessageData);
                Assert.Equal(8, deliveredCount);

                controller.Disable();
                Assert.Same(initialBuffer, tickBufferField.GetValue(controller));
                Assert.Empty(initialBuffer);
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        [Fact]
        public void ReplayControllerTickCoreWithReadFailureOverloadAlsoReusesTickBuffer()
        {
            var path = WriteMultiTickReplayFixture(new ulong[] { 10_000UL, 20_000UL, 30_000UL, 40_000UL });
            try
            {
                using var transport = new FoxgloveSessionWireTests.WireSessionTransport();
                using var session = new FoxgloveSession("replay-tick-buffer-overload", transport);
                using var controller = new ReplayController(new ConsoleLogger(), null, null);
                var observedLogTimes = new List<ulong>();
                controller.OnReplayMessageContext += ctx => observedLogTimes.Add(ctx.LogTimeNs);

                var tickBufferField = typeof(ReplayController).GetField(
                    "_replayTickBuffer",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(tickBufferField);
                var initialBuffer = (List<McapMessage>)tickBufferField.GetValue(controller);
                Assert.NotNull(initialBuffer);

                controller.Enable(path, SchemaIdentityMode.Off);
                Assert.True(controller.IsEnabled, controller.LastEnableFailureMessage);

                controller.Tick(session, 20_000UL, out var firstError);
                Assert.Null(firstError);
                Assert.Same(initialBuffer, tickBufferField.GetValue(controller));
                Assert.Equal(2, initialBuffer.Count);
                Assert.Equal(10_000UL, initialBuffer[0].LogTime);
                Assert.Equal(20_000UL, initialBuffer[1].LogTime);
                var steadyCapacity = initialBuffer.Capacity;
                controller.DrainReplayCallbacks();

                controller.Tick(session, 40_000UL, out var secondError);
                Assert.Null(secondError);
                Assert.Same(initialBuffer, tickBufferField.GetValue(controller));
                Assert.Equal(2, initialBuffer.Count);
                Assert.Equal(30_000UL, initialBuffer[0].LogTime);
                Assert.Equal(40_000UL, initialBuffer[1].LogTime);
                Assert.Equal(steadyCapacity, initialBuffer.Capacity);
                controller.DrainReplayCallbacks();

                Assert.Equal(new ulong[] { 10_000UL, 20_000UL, 30_000UL, 40_000UL }, observedLogTimes);
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        private static string WriteMultiTickReplayFixture(ulong[] logTimes)
        {
            var path = Path.Combine(
                Path.GetTempPath(),
                "u2f-replay-tick-reuse-" + Guid.NewGuid().ToString("N") + ".mcap");
            using (var stream = File.Create(path))
            using (var recorder = new McapRecorder(stream))
            {
                recorder.AddChannel(1, "/replay/tick-buffer", "json", "", "", "");
                for (var index = 0; index < logTimes.Length; index++)
                    recorder.WriteMessage(1, logTimes[index], Encoding.UTF8.GetBytes("{\"i\":" + index + "}"));
                recorder.Close();
            }

            return path;
        }
    }
}
