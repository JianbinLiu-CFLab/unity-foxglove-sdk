// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunDualCodecPolicyTests
    {
        /// <summary>Dual-codec JSON rejects non-finite/undeclared/overflowing values, directional policy migration stays idempotent, and subscription catalog projects unambiguous providers.</summary>
        [Fact]
        public void DualCodecJsonDirectionalPolicyMigrationAndCatalogProjectionHold()
        {
            Assert.False(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes("{\"value\":1e400}"), "value", out double _, out _));
            Assert.False(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes("{\"value\":1,\"unexpected\":2}"), "value", out double _, out _));
            Assert.False(TerunInboundJson.TryReadObject(Encoding.UTF8.GetBytes("{\"state\":{\"Reading\":1.25,\"Ratio\":2.5},\"unexpected\":2}"), "state", out FloatingProbe _, out _));
            Assert.False(TerunInboundJson.TryReadObject(Encoding.UTF8.GetBytes("{\"state\":{\"Reading\":1.25,\"Ratio\":2.5,\"unexpected\":2}}"), "state", out FloatingProbe _, out _));
            Assert.False(TerunInboundJson.TryReadObject(Encoding.UTF8.GetBytes("{\"state\":{\"Reading\":\"NaN\",\"Ratio\":\"Infinity\"}}"), "state", out FloatingProbe _, out _));
            Assert.False(TerunInboundJson.TryRead(Encoding.UTF8.GetBytes("{\"position\":{\"x\":1,\"y\":2,\"z\":3,\"unexpected\":4}}"), "position", out UnityEngine.Vector3 _, out _));

            var sb = new StringBuilder();
            TerunInboundJson.AppendObject(sb, new FloatingProbe { Reading = float.NaN, Ratio = double.PositiveInfinity });
            var encoded = sb.ToString();
            Assert.Contains("\"Reading\":null", encoded, StringComparison.Ordinal);
            Assert.Contains("\"Ratio\":null", encoded, StringComparison.Ordinal);

            Assert.True(TerunInboundJson.TryReadObject(Encoding.UTF8.GetBytes("{\"value\":{\"sec\":1,\"nsec\":1500000000}}"), "value", out FoxgloveTime t1, out _));
            Assert.True(TerunInboundJson.TryReadObject(Encoding.UTF8.GetBytes("{\"value\":{\"nsec\":1500000000,\"sec\":1}}"), "value", out FoxgloveTime t2, out _));
            Assert.Equal(2UL, t1.Sec);
            Assert.Equal(500_000_000U, t1.Nsec);
            Assert.Equal(t1.Sec, t2.Sec);
            Assert.Equal(t1.Nsec, t2.Nsec);
            Assert.True(TerunInboundJson.TryReadObject(Encoding.UTF8.GetBytes("{\"value\":{\"sec\":-1,\"nsec\":2500000000}}"), "value", out FoxgloveDuration d1, out _));
            Assert.True(TerunInboundJson.TryReadObject(Encoding.UTF8.GetBytes("{\"value\":{\"nsec\":2500000000,\"sec\":-1}}"), "value", out FoxgloveDuration d2, out _));
            Assert.Equal(1L, d1.Sec);
            Assert.Equal(500_000_000U, d1.Nsec);
            Assert.Equal(d1.Sec, d2.Sec);
            Assert.Equal(d1.Nsec, d2.Nsec);
            Assert.False(TerunInboundJson.TryReadObject(Encoding.UTF8.GetBytes("{\"value\":{\"sec\":18446744073709551615,\"nsec\":1000000000}}"), "value", out FoxgloveTime _, out _));
            Assert.False(TerunInboundJson.TryReadObject(Encoding.UTF8.GetBytes("{\"value\":{\"nsec\":1000000000,\"sec\":18446744073709551615}}"), "value", out FoxgloveTime _, out _));

            var version = 0; var pub = TerunEncoding.Protobuf; var sub = TerunEncoding.Protobuf;
            TerunEncodingPolicyMigration.Migrate(ref version, TerunEncoding.JSON, ref pub, ref sub);
            Assert.Equal(1, version); Assert.Equal(TerunEncoding.JSON, pub); Assert.Equal(TerunEncoding.JSON, sub);
            TerunEncodingPolicyMigration.Migrate(ref version, TerunEncoding.Protobuf, ref pub, ref sub);
            Assert.Equal(TerunEncoding.JSON, pub); Assert.Equal(TerunEncoding.JSON, sub);

            var state = new TerunSubscriptionSessionState();
            var provider = new TerunTransportId("unity2foxglove.policy");
            var delivery = new TerunDeliveryPolicy(TerunDeliveryReliability.Reliable, TerunDeliveryDurability.Volatile, TerunDeliveryHistory.KeepLast, 7);
            var snapshot = state.BeginIfNeeded(provider, TerunEncoding.MessagePack, delivery, 120, 37, 8 * 1024 * 1024);
            Assert.True(snapshot.SubscriptionsEnabled);
            Assert.Equal(provider, snapshot.DefaultProvider);
            Assert.Equal(TerunEncoding.MessagePack, snapshot.WebSocketEncoding);
            Assert.Equal(37, snapshot.DefaultSubscribeRateHz);

            const string archiveId = "demo.archive";
            var wsId = FoxgloveWebSocketTransport.Id;
            var pubIds = new[] { archiveId, wsId };
            var fields = new[] { new TerunSchemaFieldInfo("value", "_value", "field", "int32", false, false, false, 1) };
            JArray Project(string defaultId, params (string Enc, string Pid)[] variants)
            {
                var contracts = variants.Select(v => new TerunSchemaContractInfo("Demo.Input", "/input", "input", v.Enc, "c", "b", "p", "FixedRate", 10f, 0f, fields, flow: "PublishAndSubscribe", publishTransportIds: pubIds, subscribeTransportId: v.Pid)).ToArray();
                var m = new TerunSchemaManifestInfo(5, "Unity2Foxglove", "Terun", 5, "g", "t", new[] { new TerunSchemaTypeInfo("Demo.Input", contracts) }, "s", new[] { new TerunSchemaSubscriptionBindingInfo("Demo.Input", "_value", "/input", "PublishAndSubscribe", null, wsId, "inherit", "inherit", "inherit", 0, supportsWebSocket: true) });
                return (JArray)TerunSubscriptionCatalog.BuildResponse(m, true, TerunEncoding.JSON, TerunEncoding.JSON, defaultId, 60, "/input", includeDescriptor: false)["contracts"];
            }
            Assert.Single(Project(wsId, ("json", null)));
            Assert.Single(Project(archiveId, ("json", wsId)));
            Assert.Empty(Project(archiveId, ("json", null)));
            Assert.Empty(Project(wsId, ("json", archiveId)));
            Assert.Throws<ArgumentException>(() => Project("invalid provider", ("json", null)));
        }

        private sealed class FloatingProbe { public float Reading { get; set; } public double Ratio { get; set; } }
    }
}
