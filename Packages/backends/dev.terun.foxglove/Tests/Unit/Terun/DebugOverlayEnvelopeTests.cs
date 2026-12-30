// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class DebugOverlayEnvelopeTests
    {
        private const string ExpectedGlobalFixtureHash = "d4b1d5be368cc422c55cae737d4960f478c0a1e7d76d970ac0ba21d8b7cd19e0";
        private const string ExpectedTerunFixtureHash = "b35e6b56c8dd0da65b5d32b0835f130ae577bba655eefca8eef4fb66ddfec116";

        /// <summary>Debug overlay envelope deep-copies nested dictionaries, enforces /debug/ topics, rejects binary values, and caps depth at eight.</summary>
        [Fact]
        public void DebugOverlayEnvelopeDeepCopiesRejectsInvalidInputsAndCapsDepth()
        {
            var nested = new Dictionary<string, object> { ["value"] = 1 };
            Assert.True(FoxgloveDebugOverlayEnvelope.TryCreate("/debug/overlay", "Planner", new Dictionary<string, object> { ["iteration"] = 12, ["nested"] = nested }, "short", out var env));
            nested["value"] = 2;
            var json = JObject.FromObject(env);
            Assert.Equal(1, (int)json["version"]);
            Assert.Equal("debugOverlay", (string)json["kind"]);
            Assert.Equal("Planner", (string)json["source"]);
            Assert.Equal("short", (string)json["label"]);
            Assert.Equal(1, (int)json["values"]["nested"]["value"]);

            Assert.True(FoxgloveDebugOverlayEnvelope.TryCreateValue("/debug/overlay", "Planner", "frame", 42, null, out var single));
            var singleJson = JObject.FromObject(single);
            Assert.Equal(42, (int)singleJson["values"]["frame"]);
            Assert.False(singleJson.ContainsKey("label"));

            Assert.True(FoxgloveDebugOverlayEnvelope.IsValidTopic("/debug/overlay"));
            Assert.False(FoxgloveDebugOverlayEnvelope.IsValidTopic(""));
            Assert.False(FoxgloveDebugOverlayEnvelope.IsValidTopic("debug/overlay"));
            Assert.False(FoxgloveDebugOverlayEnvelope.IsValidTopic("/robot/state"));
            Assert.False(FoxgloveDebugOverlayEnvelope.IsValidTopic("   "));
            Assert.False(FoxgloveDebugOverlayEnvelope.TryCreate("/debug/overlay", "", new Dictionary<string, object> { ["ok"] = 1 }, null, out _));
            Assert.False(FoxgloveDebugOverlayEnvelope.TryCreate("/debug/overlay", "Planner", null, null, out _));
            Assert.False(FoxgloveDebugOverlayEnvelope.TryCreate("/debug/overlay", "Planner", new Dictionary<string, object>(), null, out _));
            Assert.False(FoxgloveDebugOverlayEnvelope.TryCreate("/debug/overlay", "Planner", new Dictionary<string, object> { [""] = 1 }, null, out _));

            Assert.False(FoxgloveDebugOverlayEnvelope.TryCreateValue("/debug/overlay", "Planner", "bytes", new byte[] { 1 }, null, out _));
            Assert.False(FoxgloveDebugOverlayEnvelope.TryCreateValue("/debug/overlay", "Planner", "bytes", new List<byte> { 1 }, null, out _));
            Assert.False(FoxgloveDebugOverlayEnvelope.TryCreateValue("/debug/overlay", "Planner", "bytes", new ReadOnlyMemory<byte>(new byte[] { 1 }), null, out _));
            Assert.False(FoxgloveDebugOverlayEnvelope.TryCreateValue("/debug/overlay", "Planner", "bytes", new ArraySegment<byte>(new byte[] { 1 }), null, out _));
            Assert.False(FoxgloveDebugOverlayEnvelope.TryCreateValue("/debug/overlay", "Planner", "stream", new MemoryStream(new byte[] { 1 }), null, out _));
            Assert.True(FoxgloveDebugOverlayEnvelope.TryCreateValue("/debug/overlay", "Planner", "nested", BuildNestedDictionary(7), null, out _));
            Assert.False(FoxgloveDebugOverlayEnvelope.TryCreateValue("/debug/overlay", "Planner", "nested", BuildNestedDictionary(8), null, out _));

            var fixedRate = TerunManifestBuilder.Build(new[] { Member("Demo", "RobotState", "_batteryLevel", "field", "System.Single", true, false, "", "/phase112/battery", 10f, "", (int)TerunPolicy.FixedRate, 0.001f) });
            Assert.Equal(ExpectedTerunFixtureHash, fixedRate.Sections.Terun.ManifestHash);
            Assert.Equal(ExpectedGlobalFixtureHash, fixedRate.GlobalManifestHash);
        }

        [Fact]
        public void DebugOverlayEnvelopeRejectsHostileObjectsAndThrowingEnumerables()
        {
            Assert.False(FoxgloveDebugOverlayEnvelope.TryCreateValue("/debug/hostile", "test", "bad", new HostileObject(), null, out _));
            Assert.False(FoxgloveDebugOverlayEnvelope.TryCreateValue("/debug/hostile", "test", "bad", new ThrowingEnumerable(), null, out _));
            var fixedManifest = TerunManifestBuilder.Build(new[] { new TerunManifestMember("Demo", "RobotState", "_batteryLevel", "field", "System.Single", true, false, "", "/phase112/battery", 10f, "", 1, 0.001f) });
            Assert.Equal(ExpectedGlobalFixtureHash, fixedManifest.GlobalManifestHash);
        }

        private static TerunManifestMember Member(string ns, string className, string memberName, string memberKind, string typeName, bool isValueType, bool isArray, string elementTypeName, string topic, float hz, string schemaName, int policy, float tolerance)
            => new TerunManifestMember(ns, className, memberName, memberKind, typeName, isValueType, isArray, elementTypeName, topic, hz, schemaName, policy, tolerance);

        private static Dictionary<string, object> BuildNestedDictionary(int depth)
        {
            var root = new Dictionary<string, object>();
            var current = root;
            for (var i = 0; i < depth; i++) { var next = new Dictionary<string, object>(); current["next"] = next; current = next; }
            current["value"] = 1;
            return root;
        }

        private sealed class HostileObject { public string Value => throw new InvalidOperationException("must not be read"); }
        private sealed class ThrowingEnumerable : IEnumerable { public IEnumerator GetEnumerator() => throw new InvalidOperationException("must not throw"); }
    }
}
