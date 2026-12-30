// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Terun;
using Unity.FoxgloveSDK.Editor;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunManifestHashTests
    {
        /// <summary>Canonical manifest JSON, hashes, change boundaries, ordering, normalization, and sidecar LF output stay deterministic.</summary>
        [Fact]
        public void CanonicalManifestHashesBoundariesOrderingAndEmptySidecarAreDeterministic()
        {
            var baseline = TerunManifestBuilder.Build(FixtureMembers());
            var json = TerunManifestJsonWriter.WriteCanonical(baseline);
            const string expectedJson = "{\"manifestVersion\":1,\"package\":\"Unity2Foxglove\",\"generator\":{\"name\":\"Terun\",\"majorVersion\":1},\"sections\":{\"terun\":{\"manifestHash\":\"262502c3999d4140c8b809fc0110ea5ea2fa4898702a117743140e672502fcef\",\"types\":[{\"declaringType\":\"Demo.RobotState\",\"contracts\":[{\"topic\":\"/phase112/battery\",\"schemaName\":\"\",\"wireSchemaName\":\"\",\"logicalSchemaName\":\"Demo.RobotState\",\"encoding\":\"json\",\"availability\":{\"publishAvailable\":true,\"subscribeAvailable\":false,\"unavailableDiagnosticId\":\"\",\"unavailableReason\":\"\"},\"contractHash\":\"3a171385ef84247fd8fc3fd37a49619155bec770691804c04d879f7e70cf5207\",\"bindingHash\":\"dd4037ff4397dca2231b374e9972cce8838883482d0ace1d422132193fdf9f52\",\"policyHash\":\"86bde8645ea3d1246bb10dc5a648b52c2da83848b7c63e30931e30a9cdd4f20d\",\"fields\":[{\"jsonName\":\"batteryLevel\",\"memberName\":\"_batteryLevel\",\"memberKind\":\"field\",\"type\":\"float32\",\"nullable\":false,\"array\":false,\"normalizedSchedule\":{\"policy\":2,\"hasExplicitHz\":true,\"hz\":10,\"tolerance\":0.00100000005,\"onlyIf\":\"\",\"conditionMemberKind\":\"None\"}}],\"policy\":{\"mode\":\"Change\",\"hz\":10,\"tolerance\":0.00100000005}}]}]}},\"globalManifestHash\":\"334930c7d8c46fb0db26af7a26e808b3b48628b2ada0db499b8b6e637bca707a\"}";
            var baselineContract = baseline.Sections.Terun.Types[0].Contracts[0];

            Assert.Equal(expectedJson, json);
            Assert.Equal("3a171385ef84247fd8fc3fd37a49619155bec770691804c04d879f7e70cf5207", baselineContract.ContractHash);
            Assert.Equal("dd4037ff4397dca2231b374e9972cce8838883482d0ace1d422132193fdf9f52", baselineContract.BindingHash);
            Assert.Equal("86bde8645ea3d1246bb10dc5a648b52c2da83848b7c63e30931e30a9cdd4f20d", baselineContract.PolicyHash);
            Assert.Equal("262502c3999d4140c8b809fc0110ea5ea2fa4898702a117743140e672502fcef", baseline.Sections.Terun.ManifestHash);
            Assert.Equal("334930c7d8c46fb0db26af7a26e808b3b48628b2ada0db499b8b6e637bca707a", baseline.GlobalManifestHash);
            Assert.True(TerunManifestHasher.IsLowercaseSha256Hex(baseline.GlobalManifestHash));

            var rateManifest = TerunManifestBuilder.Build(FixtureMembers(hz: 5f));
            var rateContract = rateManifest.Sections.Terun.Types[0].Contracts[0];
            Assert.NotEqual(baselineContract.PolicyHash, rateContract.PolicyHash);
            Assert.NotEqual(baselineContract.ContractHash, rateContract.ContractHash);
            Assert.Equal(baselineContract.BindingHash, rateContract.BindingHash);
            Assert.NotEqual(baseline.Sections.Terun.ManifestHash, rateManifest.Sections.Terun.ManifestHash);

            var typeManifest = TerunManifestBuilder.Build(FixtureMembers(typeName: "System.Double"));
            var typeContract = typeManifest.Sections.Terun.Types[0].Contracts[0];
            Assert.NotEqual(baselineContract.ContractHash, typeContract.ContractHash);
            Assert.NotEqual(baseline.Sections.Terun.ManifestHash, typeManifest.Sections.Terun.ManifestHash);

            var topicManifest = TerunManifestBuilder.Build(FixtureMembers(topic: "/phase112/renamed"));
            var topicContract = topicManifest.Sections.Terun.Types[0].Contracts[0];
            Assert.NotEqual(baselineContract.BindingHash, topicContract.BindingHash);
            Assert.NotEqual(baseline.Sections.Terun.ManifestHash, topicManifest.Sections.Terun.ManifestHash);

            var shuffled = new List<TerunManifestMember>
            {
                Member("Demo", "RobotState", "_temperatures", "field", "System.Collections.Generic.List`1[[System.Single]]", true, true, "System.Single", "/phase112/temperature", 1f, "", (int)TerunPolicy.FixedRate, 0f),
                Member("Demo", "RobotState", "_name", "field", "System.String", false, false, "", "/phase112/name", 1f, "", (int)TerunPolicy.FixedRate, 0f),
                Member("Demo", "RobotState", "_batteryLevel", "field", "System.Single", true, false, "", "/phase112/battery", -10f, "", (int)TerunPolicy.Change, -1f)
            };
            var sorted = shuffled.OrderBy(m => m.Topic, StringComparer.Ordinal).ToList();
            Assert.Equal(
                TerunManifestJsonWriter.WriteCanonical(TerunManifestBuilder.Build(sorted)),
                TerunManifestJsonWriter.WriteCanonical(TerunManifestBuilder.Build(shuffled)));

            var contracts = TerunManifestBuilder.Build(shuffled).Sections.Terun.Types[0].Contracts;
            var battery = contracts.First(c => c.Topic == "/phase112/battery");
            var name = contracts.First(c => c.Topic == "/phase112/name");
            var temps = contracts.First(c => c.Topic == "/phase112/temperature");
            Assert.Equal("float32", battery.Fields[0].Type);
            Assert.False(battery.Fields[0].Nullable);
            Assert.False(battery.Fields[0].Array);
            Assert.Equal(10f, battery.Policy.Hz);
            Assert.Equal(0f, battery.Policy.Tolerance);
            Assert.Equal("string", name.Fields[0].Type);
            Assert.True(name.Fields[0].Nullable);
            Assert.True(temps.Fields[0].Array);
            Assert.True(temps.Fields[0].Nullable);

            var empty = TerunManifestBuilder.Build(Array.Empty<TerunManifestMember>(), manifestVersion: TerunManifestWriter.CurrentManifestVersion);
            var emptyJson = TerunManifestJsonWriter.WriteCanonical(empty);
            var report = TerunManifestJsonWriter.WriteReport(empty, "2026-05-20T00:00:00.0000000Z", new[] { "report-only warning" });
            Assert.DoesNotContain("generatedAtUtc", emptyJson, StringComparison.Ordinal);
            Assert.Contains("generatedAtUtc", report, StringComparison.Ordinal);
            Assert.Contains("report-only warning", report, StringComparison.Ordinal);
            Assert.Equal(4, TerunManifestWriter.CurrentManifestVersion);

            var tempRoot = CreateTempDirectory("manifest");
            try
            {
                var manifestPath = Path.Combine(tempRoot, "terun.manifest.json");
                var hashPath = Path.Combine(tempRoot, "terun.manifest.hash");
                File.WriteAllText(manifestPath, "{\"stale\":true}");
                TerunManifestWriter.WriteManifestFiles(tempRoot, Array.Empty<TerunManifestMember>(), "2026-05-20T00:00:00.0000000Z");
                Assert.Equal(emptyJson, File.ReadAllText(manifestPath));
                var hashBytes = File.ReadAllBytes(hashPath);
                Assert.Equal(Encoding.ASCII.GetBytes(empty.GlobalManifestHash + "\n"), hashBytes);
            }
            finally { TryDeleteDirectory(tempRoot); }
        }

        private static IReadOnlyList<TerunManifestMember> FixtureMembers(string typeName = "System.Single", string topic = "/phase112/battery", float hz = 10f)
            => new[] { Member("Demo", "RobotState", "_batteryLevel", "field", typeName, true, false, "", topic, hz, "", (int)TerunPolicy.Change, 0.001f) };

        private static TerunManifestMember Member(string ns, string className, string memberName, string memberKind, string typeName, bool isValueType, bool isArray, string elementTypeName, string topic, float hz, string schemaName, int policy, float tolerance)
            => new TerunManifestMember(ns, className, memberName, memberKind, typeName, isValueType, isArray, elementTypeName, topic, hz, schemaName, policy, tolerance);

        private static string CreateTempDirectory(string tag)
        {
            var path = Path.Combine(Path.GetTempPath(), $"u2f-w4c1-{tag}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(path);
            return path;
        }

        private static void TryDeleteDirectory(string path)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch { }
        }
    }
}
