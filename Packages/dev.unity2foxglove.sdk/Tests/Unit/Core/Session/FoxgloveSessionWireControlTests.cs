// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Core/Session
// Purpose: Asset and playback capabilities, and runtime status messages.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core.Session
{
    public sealed partial class FoxgloveSessionWireTests
    {
        /// <summary>Server info includes assets and playback only when each feature is enabled.</summary>
        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void ServerInfoAdvertisesConfiguredAssetsAndPlayback(bool assets, bool playback)
        {
            using var runtime = new FoxgloveRuntime();
            if (assets)
                runtime.RegisterAssetRoot("asset://test/", Path.GetTempPath());
            if (playback)
                runtime.EnablePlaybackControl(0, 60_000_000_000);

            var transport = new WireSessionTransport();
            using var session = new FoxgloveSession("wire", transport);
            session.SetRuntimeContext(runtime);
            transport.ConnectWireClient(1);

            var info = JObject.Parse(transport.TextFrames[0].Json);
            var capabilities = Assert.IsType<JArray>(info["capabilities"]).Values<string>();
            Assert.Equal(assets, capabilities.Contains("assets"));
            Assert.Equal(playback, capabilities.Contains("playbackControl"));
            Assert.DoesNotContain("rangedPlayback", capabilities);
            Assert.Equal(playback, info["dataStartTime"] != null);
            Assert.Equal(playback, info["dataEndTime"] != null);
        }

        /// <summary>Asset requests and both binary response statuses preserve their wire fields.</summary>
        [Fact]
        public void FetchAssetMessagesPreserveRequestIdentityAndBody()
        {
            var request = JObject.FromObject(new FetchAsset { RequestId = 42, Uri = "asset://test/file.txt" });
            Assert.Equal(42U, (uint)request["requestId"]);
            Assert.Equal("asset://test/file.txt", (string)request["uri"]);

            var success = BinaryEncoding.EncodeFetchAssetResponseSuccess(42, new byte[] { 1, 2, 3 });
            Assert.Equal(ServerOpcode.FetchAssetResponse, success[0]);
            Assert.Equal(42U, BinaryEncoding.ReadU32LE(success, 1));
            Assert.Equal(0, success[5]);
            Assert.Equal(new byte[] { 1, 2, 3 }, success.AsSpan(10).ToArray());

            var failure = BinaryEncoding.EncodeFetchAssetResponseError(7, "not found");
            Assert.Equal(ServerOpcode.FetchAssetResponse, failure[0]);
            Assert.Equal(7U, BinaryEncoding.ReadU32LE(failure, 1));
            Assert.Equal(1, failure[5]);
            Assert.Equal("not found", Encoding.UTF8.GetString(failure, 10, failure.Length - 10));
        }

        /// <summary>Status JSON preserves numeric levels and the official removal fields.</summary>
        [Fact]
        public void StatusMessagesUseOfficialWireFields()
        {
            var error = JObject.FromObject(new StatusMessage { Level = FoxgloveStatusLevel.Error, Message = "Failed" });
            Assert.Equal("status", (string)error["op"]);
            Assert.Equal(2, (int)error["level"]);
            Assert.Null(error["id"]);
            var removal = JObject.FromObject(new RemoveStatusMessage { StatusIds = new List<string> { "status-1", "status-2" } });
            Assert.Equal("removeStatus", (string)removal["op"]);
            Assert.Equal(new[] { "status-1", "status-2" }, removal["statusIds"].Values<string>());
            Assert.Null(removal["status_ids"]);
        }

        /// <summary>The runtime status facade requires a session and delivers publish and removal messages.</summary>
        [Fact]
        public void RuntimeStatusFacadeBroadcastsOnlyWithAnActiveSession()
        {
            var transport = new WireSessionTransport();
            using var runtime = new FoxgloveRuntime(transport, new SystemClock(), new DefaultSchemaRegistry());
            Assert.Throws<InvalidOperationException>(() => runtime.PublishStatus(FoxgloveStatusLevel.Info, "before start"));
            Assert.Throws<InvalidOperationException>(() => runtime.RemoveStatus("before-start"));
            runtime.Start("wire");
            transport.ConnectWireClient(7);
            transport.ConnectWireClient(8);
            transport.ClearWireMessages();
            runtime.PublishStatus(FoxgloveStatusLevel.Error, "Runtime error", "runtime/error");
            Assert.Equal("status", (string)JObject.Parse(Assert.Single(transport.BroadcastTexts))["op"]);

            transport.ClearWireMessages();
            runtime.RemoveStatus();
            runtime.RemoveStatus("", null);
            Assert.Empty(transport.BroadcastTexts);
            runtime.RemoveStatus("runtime/error");
            var removal = JObject.Parse(Assert.Single(transport.BroadcastTexts));
            Assert.Equal("removeStatus", (string)removal["op"]);
            Assert.Equal("runtime/error", Assert.Single(removal["statusIds"].Values<string>()));
            Assert.Single(transport.TextFrames, frame => frame.ClientId == 7);
            Assert.Single(transport.TextFrames, frame => frame.ClientId == 8);
        }

        /// <summary>Runtime restart leaves transport disposal to final teardown, and sessions release all subscriptions.</summary>
        [Fact]
        public void RuntimeRestartAndDisposeReleaseTheTransportOnce()
        {
            var transport = new WireSessionTransport();
            using var runtime = new FoxgloveRuntime(transport, new SystemClock(), new DefaultSchemaRegistry());
            runtime.Start("first", port: 0);
            var sessionId = runtime.Session.SessionId;
            Assert.True(transport.SubscriberCount > 0);
            runtime.Stop();
            Assert.Equal(0, transport.SubscriberCount);
            Assert.Equal(0, transport.DisposeCalls);

            runtime.Start("second", port: 0);
            Assert.NotEqual(sessionId, runtime.Session.SessionId);
            runtime.Dispose();
            Assert.Equal(1, transport.DisposeCalls);
            Assert.Equal(0, transport.SubscriberCount);

            transport.ClearWireMessages();
            transport.ConnectWireClient(1);
            transport.ReceiveWireText(1, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":100,\"channelId\":1}]}");
            transport.DisconnectWireClient(1);
            Assert.Equal(0, transport.SubscriberCount);
            Assert.Empty(transport.TextFrames);
        }
    }
}
