// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunSchemaManifestTests
    {
        /// <summary>Aggregate SDK schema manifest contains only neutral sections, deterministic hashes, and omits ROS/CDR members.</summary>
        [Fact]
        public void AggregateSchemaManifestIsNeutralDeterministicAndWritesMatchingHash()
        {
            var manifest = TerunManifestBuilder.Build(new[]
            {
                new TerunManifestMember("Fixture", "Telemetry", "Speed", "field", "System.Single", true, false, string.Empty, "/fixture/speed", 20f, "fixture.Telemetry", (int)TerunPolicy.FixedRate, 0f, jsonFieldName: "speed", flow: (int)TerunFlow.Publish, encoding: (int)TerunEncoding.Protobuf, publishTransportIds: new[] { FoxgloveWebSocketTransport.Id })
            });
            var aggregate = Unity2FoxgloveSchemaManifestBuilder.Build(manifest);
            var json = Unity2FoxgloveSchemaManifestJsonWriter.WriteCanonical(aggregate);
            var parsed = JObject.Parse(json);

            Assert.Equal(2, aggregate.ManifestVersion);
            Assert.Equal("Unity2Foxglove", aggregate.Package);
            Assert.Equal(new[] { "terun", "protobufRegistry", "sdkTypedPublishers" }, ((JObject)parsed["sections"]).Properties().Select(p => p.Name));
            Assert.Null(parsed["sections"]["ros2MsgRegistry"]);
            Assert.True(aggregate.Sections.Terun.Present);
            Assert.Equal(1, aggregate.Sections.Terun.ContractCount);
            Assert.Equal(aggregate.Sections.ProtobufRegistry.Entries.Count, aggregate.Sections.ProtobufRegistry.EntryCount);
            Assert.Equal(64, aggregate.SectionHashes.Terun.Length);
            Assert.Equal(64, aggregate.SectionHashes.ProtobufRegistry.Length);
            Assert.Equal(64, aggregate.SectionHashes.SdkTypedPublishers.Length);
            Assert.Equal(64, aggregate.SdkSchemaManifestHash.Length);
            var typedPublishers = aggregate.Sections.SdkTypedPublishers;
            Assert.Equal(typedPublishers.Entries.Count, typedPublishers.EntryCount);
            Assert.Equal(FoxgloveSdkPublisherCatalog.Entries.Count, typedPublishers.Entries.Count);
            Assert.All(typedPublishers.Entries, entry =>
            {
                Assert.True(entry.SupportsJson || entry.SupportsProtobuf || entry.SupportsMsgPack);
                Assert.False(string.IsNullOrWhiteSpace(entry.PublisherTypeFullName));
            });
            Assert.Equal(
                typedPublishers.Entries.Select(e => e.PublisherTypeFullName).OrderBy(v => v, StringComparer.Ordinal),
                typedPublishers.Entries.Select(e => e.PublisherTypeFullName));
            Assert.Equal(json, Unity2FoxgloveSchemaManifestJsonWriter.WriteCanonical(Unity2FoxgloveSchemaManifestBuilder.Build(manifest)));
            Assert.Equal(aggregate.SdkSchemaManifestHash, parsed["sdkSchemaManifestHash"]?.ToString());

            var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            var memberNames = typeof(Unity2FoxgloveSchemaManifestBuilder).GetMembers(flags)
                .Concat(typeof(Unity2FoxgloveSchemaManifest).GetMembers(flags))
                .Concat(typeof(Unity2FoxgloveSchemaManifestSections).GetMembers(flags))
                .Concat(typeof(Unity2FoxgloveSchemaManifestSectionHashes).GetMembers(flags))
                .Select(m => m.Name);
            Assert.DoesNotContain(memberNames, n => n.Contains("Ros2", StringComparison.Ordinal) || n.Contains("cdr", StringComparison.OrdinalIgnoreCase));

            var root = CreateTempDir("agg-manifest");
            try
            {
                Unity2FoxgloveSchemaManifestWriter.WriteManifestFiles(root, aggregate, "2026-07-29T00:00:00.0000000Z", Array.Empty<string>());
                Assert.Equal(aggregate.SdkSchemaManifestHash, File.ReadAllText(Path.Combine(root, Unity2FoxgloveSchemaManifestWriter.ManifestHashFileName), Encoding.ASCII).Trim());
                Assert.True(File.Exists(Path.Combine(root, Unity2FoxgloveSchemaManifestWriter.ManifestJsonFileName)));
            }
            finally { TryDeleteDir(root); }
        }

        private static string CreateTempDir(string tag)
        {
            var path = Path.Combine(Path.GetTempPath(), $"u2f-w4c2-{tag}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(path);
            return path;
        }

        private static void TryDeleteDir(string path)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch { }
        }
    }
}
