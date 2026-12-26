// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/FoxRun
// Purpose: Recordings and contract hashes made before the rename still belong to the same declarations.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Components.Publishing.MessagePack;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.FoxRun
{
    /// <summary>
    /// OldNames/recording.mcap and OldNames/contracts.json were made with version 1.9.7 from the declarations below.
    /// </summary>
    public sealed class OldNameRecordingTests
    {
        private static FoxRunManifestMember[] RecordedDeclarations(string countType = "System.Int32", bool withExtra = false)
        {
            var mode = FoxRunTypeShape.Enum("Demo.Mode", new[] { new FoxRunEnumValue("Idle", 0), new FoxRunEnumValue("Run", 1) });
            var pose = FoxRunTypeShape.Object("Demo.Pose", new[]
            {
                new FoxRunTypeField("origin", "Origin", FoxRunTypeShape.Canonical("unity.vector3.float32")),
                new FoxRunTypeField("mode", "Mode", mode)
            });
            FoxRunManifestMember Member(string owner, string name, string type, string topic, string schema, int encoding,
                int flow, FoxRunTypeShape shape, int fieldNumber = 0, string subscribe = null, string[] publish = null,
                FoxRunEncodingVariantAvailability[] variants = null)
                => new FoxRunManifestMember("Demo", owner, name, "field", type, true, false, string.Empty, topic, 10f, schema,
                    (int)FoxRunPolicy.FixedRate, 0f, flow: flow, encoding: encoding, protobufFieldNumber: fieldNumber,
                    typeShape: shape, publishTransportIds: publish, subscribeTransportId: subscribe, encodingVariants: variants);

            const int publishOnly = (int)FoxRunFlow.Publish, both = (int)FoxRunFlow.PublishAndSubscribe;
            const int anyEncoding = 0, protobuf = (int)FoxRunEncoding.Protobuf, json = (int)FoxRunEncoding.JSON, messagePack = (int)FoxRunEncoding.MessagePack;
            var number = FoxRunTypeShape.Canonical("float32");
            var count = FoxRunTypeShape.Canonical(countType == "System.Int32" ? "int32" : "string");
            var members = new[]
            {
                Member("Robot", "_battery", "System.Single", "/old/json", "Demo.Battery", json, publishOnly, number),
                Member("Robot", "_count", countType, "/old/named", "Demo.Named", protobuf, publishOnly, count, 17),
                Member("Robot", "_load", "System.Single", "/old/named", "Demo.Named", protobuf, publishOnly, number),
                Member("Robot", "_pose", "Demo.Pose", "/old/unnamed", string.Empty, protobuf, both, pose),
                Member("Robot", "_speed", "System.Single", "/old/inherited", "tx.Speed", anyEncoding, publishOnly, number,
                    publish: new[] { "unity2foxglove.r2fu", "unity2foxglove.foxglove" }),
                Member("Input", "_target", "System.Single", "/old/input", string.Empty, protobuf, (int)FoxRunFlow.Subscribe, number,
                    subscribe: "unity2foxglove.r2fu"),
                Member("Input", "_packed", "System.Single", "/old/packed", string.Empty, messagePack, both, number,
                    variants: Array.Empty<FoxRunEncodingVariantAvailability>())
            };
            return withExtra
                ? members.Append(Member("Robot", "_extra", "System.Single", "/old/extra", string.Empty, json, publishOnly, number)).ToArray()
                : members;
        }

        private static FoxRunCanonicalManifest ManifestOf(FoxRunManifestMember[] declarations)
            => FoxRunManifestBuilder.Build(declarations, FoxrunManifestWriter.CurrentManifestVersion);

        private static string OldNameFile(string name)
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !Directory.Exists(Path.Combine(root.FullName, "Packages", "dev.unity2foxglove.sdk", "Tests")))
                root = root.Parent;
            return Directory.EnumerateDirectories(
                    Path.Combine(root.FullName, "Packages", "dev.unity2foxglove.sdk", "Tests", "Unit"), "OldNames", SearchOption.AllDirectories)
                .Select(folder => Path.Combine(folder, name)).Single();
        }

        /// <summary>Compiles the generated schema source of the declarations, registers it and returns the schemas of the runtime.</summary>
        private static DefaultSchemaRegistry RegisterDeclarations(FoxRunManifestMember[] declarations)
        {
            var source = FoxRunSchemaInfoWriter.GenerateSource(ManifestOf(declarations));
            var attribute = @"
namespace UnityEngine
{
    public enum RuntimeInitializeLoadType { BeforeSceneLoad }
    public sealed class RuntimeInitializeOnLoadMethodAttribute : System.Attribute
    {
        public RuntimeInitializeOnLoadMethodAttribute(RuntimeInitializeLoadType type) { }
    }
}";
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator)
                .Append(typeof(FoxRunSchemaTypeInfo).Assembly.Location).Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(path => MetadataReference.CreateFromFile(path));
            var compilation = CSharpCompilation.Create("OldNames_" + Guid.NewGuid().ToString("N"),
                new[] { CSharpSyntaxTree.ParseText(source) }, references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            if (compilation.GetTypeByMetadataName("UnityEngine.RuntimeInitializeOnLoadMethodAttribute") == null)
                compilation = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(attribute));
            using var image = new MemoryStream();
            var result = compilation.Emit(image);
            Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));

            ComponentMessagePackCodecRegistry.ResetForSubsystemRegistration();
            FoxRunSchemaInfoRegistry.ClearForTests();
            Assert.Single(Assembly.Load(image.ToArray()).GetTypes(), type => type.GetField("GlobalManifestHash") != null)
                .GetMethod("Register", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
            var registry = new DefaultSchemaRegistry();
            FoxRunSchemaInfoRegistry.RegisterGeneratedSchemas(registry);
            return registry;
        }

        /// <summary>Everything that identifies the contracts and that readers of a recording depend on.</summary>
        private static JObject IdentityOf(FoxRunCanonicalManifest manifest) => new JObject
        {
            ["globalManifestHash"] = manifest.GlobalManifestHash,
            ["manifestHash"] = manifest.Sections.FoxRun.ManifestHash,
            ["subscriptionManifestHash"] = manifest.Sections.Subscriptions.ManifestHash,
            ["contracts"] = new JArray(manifest.Sections.FoxRun.Types.SelectMany(type => type.Contracts).Select(contract => new JObject
            {
                ["declaringType"] = contract.DeclaringType,
                ["topic"] = contract.Topic,
                ["encoding"] = contract.Encoding,
                ["flow"] = contract.Flow,
                ["contractHash"] = contract.ContractHash,
                ["bindingHash"] = contract.BindingHash,
                ["policyHash"] = contract.PolicyHash,
                ["fieldNumbers"] = new JArray(contract.Fields.Select(field => field.ProtobufMetadata?.FieldNumber ?? 0))
            }))
        };

        [Fact]
        public void TheSameDeclarationsKeepTheirContractHashes()
        {
            var expected = JObject.Parse(File.ReadAllText(OldNameFile("contracts.json")));
            var actual = IdentityOf(ManifestOf(RecordedDeclarations()));
            Assert.Equal(expected.ToString(Formatting.Indented), actual.ToString(Formatting.Indented));
        }

        /// <summary>Copies the metadata of the old recording, changed by the caller, into a file without messages.</summary>
        private static void WithOldMetadata(string path, Func<string, string, string> change)
        {
            using var engine = new McapReplayEngine();
            engine.Load(OldNameFile("recording.mcap"));
            using var recorder = new McapRecorder(File.Create(path));
            foreach (var name in new[] { OldSchemaMetadata, SdkWireSchemaMcapMetadata.MetadataName })
            {
                var value = change(name, engine.FindMetadata(name).Metadata["value"]);
                if (value != null)
                    recorder.WriteMetadata(name, value);
            }
            recorder.Close();
        }

        private static string OldSchemaMetadata => File.ReadAllText(OldNameFile("metadata-name.txt")).Trim();

        private static FoxRunReplaySchemaGuardResult CompareRecording(string path, FoxRunManifestMember[] declarations, SchemaIdentityMode mode)
        {
            try
            {
                var registry = RegisterDeclarations(declarations);
                using var engine = new McapReplayEngine();
                engine.Load(path);
                return ReplaySchemaGuard.EvaluateWithMode(engine, mode, registry);
            }
            finally
            {
                FoxRunSchemaInfoRegistry.ClearForTests();
            }
        }

        [Theory]
        [InlineData("same", SchemaIdentityMode.Strict, FoxRunReplaySchemaGuardState.Match, false)]
        [InlineData("same", SchemaIdentityMode.Compatible, FoxRunReplaySchemaGuardState.Match, false)]
        [InlineData("same", SchemaIdentityMode.Warn, FoxRunReplaySchemaGuardState.Match, false)]
        [InlineData("same", SchemaIdentityMode.Off, FoxRunReplaySchemaGuardState.Skipped, false)]
        [InlineData("extra", SchemaIdentityMode.Strict, FoxRunReplaySchemaGuardState.Mismatch, true)]
        [InlineData("extra", SchemaIdentityMode.Compatible, FoxRunReplaySchemaGuardState.Mismatch, false)]
        [InlineData("type", SchemaIdentityMode.Strict, FoxRunReplaySchemaGuardState.Mismatch, true)]
        [InlineData("type", SchemaIdentityMode.Compatible, FoxRunReplaySchemaGuardState.Mismatch, true)]
        [InlineData("type", SchemaIdentityMode.Warn, FoxRunReplaySchemaGuardState.Mismatch, false)]
        public void OldRecordingsAreComparedWithTheCurrentDeclarations(
            string change, SchemaIdentityMode mode, FoxRunReplaySchemaGuardState state, bool isBlocking)
        {
            var declarations = RecordedDeclarations(change == "type" ? "System.String" : "System.Int32", change == "extra");
            var result = CompareRecording(OldNameFile("recording.mcap"), declarations, mode);
            Assert.Equal((state, isBlocking), (result.State, result.IsBlocking));
        }

        [Theory]
        [InlineData("withoutSdkMetadata")]
        [InlineData("sdkMetadataVersion1")]
        [InlineData("schemaMetadataVersion1")]
        public void OlderMetadataFormsStillMatch(string form)
        {
            var path = Path.GetTempFileName();
            try
            {
                var allSchemas = string.Empty;
                WithOldMetadata(path, (name, value) =>
                {
                    var json = JObject.Parse(value);
                    if (name == SdkWireSchemaMcapMetadata.MetadataName)
                        return form == "sdkMetadataVersion1" ? new JObject { ["version"] = 1, ["hash"] = allSchemas }.ToString() : null;
                    allSchemas = (string)json["sdkWireSchemaHash"];
                    if (form != "schemaMetadataVersion1")
                        return value;
                    json["schemaMetadataVersion"] = 1;
                    foreach (var contract in (JArray)json["contracts"])
                        foreach (var later in new[] { "fields", "flow", "declaringType" })
                            ((JObject)contract).Remove(later);
                    return json.ToString();
                });
                var result = CompareRecording(path, RecordedDeclarations(), SchemaIdentityMode.Strict);
                Assert.Equal((FoxRunReplaySchemaGuardState.Match, false), (result.State, result.IsBlocking));
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void TheDataLoaderRecognizesOldRecordings()
        {
            RegisterDeclarations(RecordedDeclarations());
            try
            {
                using var loader = new McapDataLoader(OldNameFile("recording.mcap"));
                Assert.Contains(loader.Initialize().Problems, problem => problem.Code.EndsWith("SchemaMetadataMatch", StringComparison.Ordinal));
            }
            finally
            {
                FoxRunSchemaInfoRegistry.ClearForTests();
            }
        }
    }
}
