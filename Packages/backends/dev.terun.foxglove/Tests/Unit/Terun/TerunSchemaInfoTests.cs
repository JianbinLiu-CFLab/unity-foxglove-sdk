// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Schemas;
using Xunit;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Transport;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunSchemaInfoTests
    {
        private const string ExpectedGlobalFixtureHash = "d4b1d5be368cc422c55cae737d4960f478c0a1e7d76d970ac0ba21d8b7cd19e0";
        private const string ExpectedTerunFixtureHash = "b35e6b56c8dd0da65b5d32b0835f130ae577bba655eefca8eef4fb66ddfec116";

        /// <summary>Schema info writer emits deterministic BOM-free source, preserves existing meta files, handles escaped constants, rejects non-finite rates, and replaces read-only files atomically.</summary>
        [Fact]
        public void SchemaInfoWriterAndRegistryEnforceHashesConflictsMetaPreservationAndAtomicWrites()
        {
            var manifest = CreateFixedRateFixtureManifest();
            var source = TerunSchemaInfoWriter.GenerateSource(manifest);
            var verification = TerunSchemaInfoWriter.VerifyGeneratedInfo(manifest, source);
            Assert.True(verification.IsValid);
            Assert.Equal(ExpectedGlobalFixtureHash, verification.ActualGlobalManifestHash);
            Assert.Equal(ExpectedTerunFixtureHash, verification.ActualTerunManifestHash);
            Assert.Contains("public const int TypeCount = 1;", source, StringComparison.Ordinal);
            Assert.Contains("TerunSchemaInfoRegistry.RegisterGenerated", source, StringComparison.Ordinal);
            Assert.Contains("RuntimeInitializeOnLoadMethod", source, StringComparison.Ordinal);
            Assert.DoesNotContain("#if !UNITY_EDITOR", source, StringComparison.Ordinal);

            var escapedManifest = new TerunCanonicalManifest(
                1,
                "package",
                new TerunManifestGenerator("generator", 1),
                new TerunManifestSections(new TerunManifestTerunSection("fox\\\"hash", Array.Empty<TerunManifestType>())),
                "global\\\"hash");
            Assert.True(TerunSchemaInfoWriter.VerifyGeneratedInfo(escapedManifest, TerunSchemaInfoWriter.GenerateSource(escapedManifest)).IsValid);
            Assert.Throws<ArgumentOutOfRangeException>(() => TerunSchemaInfoWriter.GenerateSource(BuildManifestWithRate("BadFloat", "/bad_float", float.NaN)));

            var first = ToRuntimeInfo(manifest);
            var conflicting = new TerunSchemaManifestInfo(first.ManifestVersion, first.PackageName, first.GeneratorName, first.GeneratorMajorVersion, new string('0', 64), first.TerunManifestHash, first.Types);
            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                Assert.False(TerunSchemaInfoRegistry.HasGeneratedSchemaInfo);
                TerunSchemaInfoRegistry.RegisterGenerated(first);
                Assert.True(TerunSchemaInfoRegistry.HasGeneratedSchemaInfo);
                Assert.Same(first, TerunSchemaInfoRegistry.Current);
                TerunSchemaInfoRegistry.RegisterGenerated(ToRuntimeInfo(manifest));
                Assert.False(TerunSchemaInfoRegistry.HasConflict);
                TerunSchemaInfoRegistry.RegisterGenerated(conflicting);
                Assert.True(TerunSchemaInfoRegistry.HasConflict);
                Assert.Same(first, TerunSchemaInfoRegistry.Current);
                Assert.Equal(conflicting.GlobalManifestHash, TerunSchemaInfoRegistry.ConflictingHash);
                Assert.Contains("different manifest hash", TerunSchemaInfoRegistry.ConflictMessage, StringComparison.Ordinal);
            }
            finally { TerunSchemaInfoRegistry.ClearForTests(); }

            var tempRoot = CreateTempDirectory("schema-info");
            try
            {
                var written = TerunSchemaInfoWriter.WriteGeneratedInfoFiles(tempRoot, manifest);
                var sourcePath = Path.Combine(tempRoot, TerunSchemaInfoWriter.SchemaInfoFileName);
                var metaPath = Path.Combine(tempRoot, TerunSchemaInfoWriter.SchemaInfoMetaFileName);
                Assert.True(written.IsValid);
                var initialSource = File.ReadAllText(sourcePath);
                Assert.False(File.ReadAllBytes(sourcePath).Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }));
                var metaLines = File.ReadAllLines(metaPath);
                Assert.True(metaLines.Any(l => l == "fileFormatVersion: 2"));
                Assert.True(metaLines.Any(l => l.StartsWith("guid:", StringComparison.Ordinal)));
                const string customMeta = "fileFormatVersion: 2\nguid: 11111111111111111111111111111111\n";
                File.WriteAllText(metaPath, customMeta);
                File.SetAttributes(sourcePath, File.GetAttributes(sourcePath) | FileAttributes.ReadOnly);
                var probeB = BuildManifestWithRate("ProbeB", "/probe_b", 1f);
                TerunSchemaInfoWriter.WriteGeneratedInfoFiles(tempRoot, probeB);
                Assert.Equal(customMeta, File.ReadAllText(metaPath));
                var rewritten = File.ReadAllText(sourcePath);
                Assert.NotEqual(initialSource, rewritten);
                Assert.True(TerunSchemaInfoWriter.VerifyGeneratedInfo(probeB, rewritten).IsValid);
                Assert.Empty(Directory.EnumerateFiles(tempRoot, "*.tmp-*"));
            }
            finally
            {
                ClearReadOnlyFiles(tempRoot);
                TryDeleteDirectory(tempRoot);
            }
        }

        /// <summary>Schema inference registers canonical JSON schema for aggregate Terun types and skips legacy single-field schema names.</summary>
        [Fact]
        public void AggregateSchemaInferenceRegistersCanonicalContentAndSkipsLegacyNames()
        {
            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                var registry = new DefaultSchemaRegistry();
                TerunSchemaInfoRegistry.RegisterGenerated(CreateAggregateSchemaInfo(aggregate: true, schemaName: "Demo.VehicleTelemetry"));
                TerunSchemaInfoRegistry.RegisterGeneratedSchemas(registry);
                Assert.True(registry.TryGetSchema("Demo.VehicleTelemetry", FoxgloveSchemaDefinitions.JsonSchemaEncoding, out var entry));
                Assert.Contains("\"speed\":{\"anyOf\":[{\"type\":\"number\"},{\"type\":\"null\"}]}", entry.Content, StringComparison.Ordinal);
                Assert.Contains("\"enabled\":{\"type\":\"boolean\"}", entry.Content, StringComparison.Ordinal);
                Assert.Contains("\"x\":{\"anyOf\":[{\"type\":\"number\"},{\"type\":\"null\"}]}", entry.Content, StringComparison.Ordinal);
            }
            finally { TerunSchemaInfoRegistry.ClearForTests(); }

            TerunSchemaInfoRegistry.ClearForTests();
            try
            {
                var registry = new DefaultSchemaRegistry();
                TerunSchemaInfoRegistry.RegisterGenerated(CreateAggregateSchemaInfo(aggregate: false, schemaName: "foxglove.Log"));
                TerunSchemaInfoRegistry.RegisterGeneratedSchemas(registry);
                Assert.False(registry.TryGetSchema("foxglove.Log", FoxgloveSchemaDefinitions.JsonSchemaEncoding, out _));
            }
            finally { TerunSchemaInfoRegistry.ClearForTests(); }
        }

        private static TerunCanonicalManifest CreateFixedRateFixtureManifest()
            => TerunManifestBuilder.Build(new[] { new TerunManifestMember("Demo", "RobotState", "_batteryLevel", "field", "System.Single", true, false, "", "/phase112/battery", 10f, "", 1, 0.001f) });

        private static TerunCanonicalManifest BuildManifestWithRate(string className, string topic, float rateHz)
            => new TerunCanonicalManifest(
                1,
                "package",
                new TerunManifestGenerator("generator", 1),
                new TerunManifestSections(new TerunManifestTerunSection("foxhash", new[]
                {
                    new TerunManifestType("Validation." + className, new[]
                    {
                        new TerunManifestContract("Validation." + className, topic, "Validation." + className, "json", "contract", "binding", "policy", new[] { new TerunManifestField("_value", "_value", "field", "System.Single", true, false) }, new TerunManifestPolicy("", rateHz, 0f))
                    })
                })),
                "globalhash");

        private static TerunSchemaManifestInfo ToRuntimeInfo(TerunCanonicalManifest manifest)
            => new TerunSchemaManifestInfo(
                manifest.ManifestVersion,
                manifest.Package,
                manifest.Generator.Name,
                manifest.Generator.MajorVersion,
                manifest.GlobalManifestHash,
                manifest.Sections.Terun.ManifestHash,
                manifest.Sections.Terun.Types.Select(t => new TerunSchemaTypeInfo(t.DeclaringType, t.Contracts.Select(c => new TerunSchemaContractInfo(c.DeclaringType, c.Topic, c.SchemaName, c.Encoding, c.ContractHash, c.BindingHash, c.PolicyHash, c.Policy.Mode, c.Policy.Hz, c.Policy.Tolerance, c.Fields.Select(f => new TerunSchemaFieldInfo(f.JsonName, f.MemberName, f.MemberKind, f.Type, f.Nullable, f.Array)).ToList())).ToList())).ToList());

        private static TerunSchemaManifestInfo CreateAggregateSchemaInfo(bool aggregate, string schemaName)
            => new TerunSchemaManifestInfo(1, "Unity2Foxglove", "Terun", 1, "global", "terun", new[]
            {
                new TerunSchemaTypeInfo("Demo.VehicleTelemetry", new[]
                {
                    new TerunSchemaContractInfo("Demo.VehicleTelemetry", "/vehicle", schemaName, "json", "contract", "binding", "policy", "FixedRate", 10f, 0f, new[]
                    {
                        new TerunSchemaFieldInfo("speed", "_speed", "field", "float32", false, false, aggregate),
                        new TerunSchemaFieldInfo("enabled", "_enabled", "field", "bool", false, false, aggregate),
                        new TerunSchemaFieldInfo("position", "_position", "field", "unity.vector3.float32", false, false, aggregate)
                    })
                })
            });

        private static string CreateTempDirectory(string tag)
        {
            var path = Path.Combine(Path.GetTempPath(), $"u2f-w4c1-{tag}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(path);
            return path;
        }

        private static void ClearReadOnlyFiles(string path)
        {
            if (!Directory.Exists(path)) return;
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                var attrs = File.GetAttributes(file);
                if ((attrs & FileAttributes.ReadOnly) != 0) File.SetAttributes(file, attrs & ~FileAttributes.ReadOnly);
            }
        }

        private static void TryDeleteDirectory(string path)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch { }
        }

        /// <summary>TerunSchemaInfoRegistry stays readable under concurrent registration and TerunSchemaContractInfo clamps invalid policy values.</summary>
                [Fact]
                public void SchemaRegistryConcurrencyAndContractPolicyClampingHold()
                {
                    var first = CreateManifest(new string('a', 64));
                    var same = CreateManifest(first.GlobalManifestHash);
                    var conflict = CreateManifest(new string('b', 64));
                    TerunSchemaInfoRegistry.ClearForTests();
                    try
                    {
                        Parallel.Invoke(
                            () => TerunSchemaInfoRegistry.RegisterGenerated(first),
                            () => TerunSchemaInfoRegistry.RegisterGenerated(same),
                            () => TerunSchemaInfoRegistry.RegisterGenerated(conflict),
                            () => { _ = TerunSchemaInfoRegistry.Current; });

                        Assert.True(TerunSchemaInfoRegistry.HasGeneratedSchemaInfo);
                        Assert.NotNull(TerunSchemaInfoRegistry.Current);
                        Assert.True(TerunSchemaInfoRegistry.HasConflict);
                    }
                    finally
                    {
                        TerunSchemaInfoRegistry.ClearForTests();
                    }

                    var negativeTolerance = new TerunSchemaContractInfo(
                        "Type", "/topic", "schema", "json", "contract", "binding", "policy", "FixedRate", 1f, -0.5f, Array.Empty<TerunSchemaFieldInfo>());
                    Assert.Equal(0f, negativeTolerance.Tolerance);

                    var nanRate = new TerunSchemaContractInfo(
                        "Type", "/topic", "schema", "json", "contract", "binding", "policy", "FixedRate", float.NaN, 0f, Array.Empty<TerunSchemaFieldInfo>());
                    Assert.Equal(0f, nanRate.Hz);
                }

        private static TerunSchemaManifestInfo CreateManifest(string hash)
                    => new TerunSchemaManifestInfo(
                        1, "dev.terun.foxglove", "Unity2Foxglove.Terun", 1, hash, hash,
                        new List<TerunSchemaTypeInfo>
                        {
                            new TerunSchemaTypeInfo("Fixture", new[]
                            {
                                new TerunSchemaContractInfo("Fixture", "/fixture", "Fixture", "json", hash, hash, hash, "FixedRate", 1f, 0f, Array.Empty<TerunSchemaFieldInfo>())
                            })
                        });
}
}
