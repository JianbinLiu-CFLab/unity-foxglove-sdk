// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.Tests.Unit.Phase186
{
    public sealed class BridgeProductSurfaceTests
    {
        private const string ProviderId = "unity2foxglove.ros2bridge";
        private const string SampleRoot =
            "Packages/dev.unity2foxglove.ros2bridge/Samples~/Ros2BridgeSample";
        private const string Documentation =
            "Packages/dev.unity2foxglove.ros2bridge/Documentation~/en/";

        [Fact]
        public void SampleDeclaresPublishSubscribeAndFullDuplexContracts()
        {
            var sample = CompileSample();
            var contracts = sample
                .GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
                .Select(field => (Field: field, Terun: field.GetCustomAttribute<TerunAttribute>()))
                .Where(contract => contract.Terun != null)
                .ToDictionary(contract => contract.Terun.Mode);

            Assert.Equal(
                new[] { TerunFlow.Publish, TerunFlow.Subscribe, TerunFlow.PublishAndSubscribe }.OrderBy(mode => mode),
                contracts.Keys.OrderBy(mode => mode));
            Assert.All(contracts.Values, contract => Assert.Equal(typeof(Foxglove.Log), contract.Field.FieldType));
            Assert.Equal(new[] { ProviderId }, contracts[TerunFlow.Publish].Terun.PublishTransportIds);
            Assert.Equal(ProviderId, contracts[TerunFlow.Subscribe].Terun.SubscribeTransportId);
            Assert.Equal(new[] { ProviderId }, contracts[TerunFlow.PublishAndSubscribe].Terun.PublishTransportIds);
            Assert.Equal(ProviderId, contracts[TerunFlow.PublishAndSubscribe].Terun.SubscribeTransportId);
            Assert.Equal(TerunPolicy.Change, contracts[TerunFlow.PublishAndSubscribe].Terun.Policy);

            var documented = MarkdownContractDocument.LoadRepositoryFile(Documentation + "16_ROS2_Bridge_Sample.md")
                .TableRows.Where(row => row.Cells.Count == 3 && row.Cells[1].Contains("/ros2_bridge_sample/"))
                .ToDictionary(row => row.Cells[0].Trim('`', ' '), row => row.Cells[1].Trim('`', ' '));
            Assert.Equal(
                contracts.ToDictionary(contract => contract.Key.ToString(), contract => contract.Value.Terun.Topic),
                documented);
        }

        [Fact]
        public void SampleLocalMutationReportsItsOwnSourceLocation()
        {
            var sample = CompileSample();
            var instance = Activator.CreateInstance(sample);
            sample.GetMethod("PublishLocalDuplexMutation").Invoke(instance, null);

            var log = (Foxglove.Log)sample
                .GetField("_duplex", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(instance);
            Assert.Equal(1, sample.GetProperty("LocalDuplexRevision").GetValue(instance));
            Assert.Equal(log.Message, sample.GetProperty("LastDuplexMessage").GetValue(instance));
            Assert.Equal(sample.Name + ".cs", log.File);
            Assert.True(log.Line > 0);
        }

        [Theory]
        [InlineData(
            SampleRoot + "/Scenes/Ros2BridgeSample.unity",
            SampleRoot + "/Scripts/Ros2BridgeSampleDuplex.cs.meta")]
        [InlineData(
            "Unity2Foxglove/Assets/Scenes/ManualAcceptance/Phase186Ros2BridgeAcceptance.unity",
            "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase186Ros2BridgeAcceptance.cs.meta")]
        public void SceneSubscribesThroughTheBridgeAndHoldsItsComponent(string scene, string componentMeta)
        {
            var components = StructuredYamlContract.LoadUnityYamlDocuments(scene)
                .Where(document => document.ClassId == "114")
                .Select(document => document.Root.GetMapping("MonoBehaviour"))
                .ToArray();
            var meta = StructuredYamlContract.ParseYamlMappingLines(
                File.ReadAllLines(RoslynNegativeContractAssert.ResolveRepositoryFile(componentMeta)));

            Assert.Single(components, component =>
                component.GetMapping("m_Script").GetScalar("guid") == meta.GetScalar("guid"));
            var manager = Assert.Single(components, component =>
                component.TryGetNode("_terunSubscribeTransportId", out _));
            Assert.Equal(ProviderId, manager.GetScalar("_terunSubscribeTransportId"));
            Assert.Equal("1", manager.GetScalar("_enableTerunInbound"));
        }

        [Fact]
        public void InstallationGuideNamesEverySupportedPackageCombination()
        {
            var guide = MarkdownContractDocument.LoadRepositoryFile(Documentation + "16_ROS2_Bridge_Sample.md");

            Assert.Equal(
                new[]
                {
                    "`dev.unity2foxglove.sdk`",
                    "SDK + `dev.unity2foxglove.ros2bridge`",
                    "SDK + `dev.unity2foxglove.ros2forunity` + one matching runtime",
                    "SDK + Bridge + R2FU + one matching R2FU runtime"
                },
                guide.TableRows.Where(row => !row.IsHeader && row.Cells.Count == 2).Select(row => row.Cells[1].Trim()));
            Assert.Contains(guide.CodeBlocks, block => block.Lines.SequenceEqual(new[]
            {
                FoxgloveWebSocketTransport.Id,
                "unity2foxglove.r2fu",
                ProviderId
            }));
        }

        [Fact]
        public void UpgradeGuideListsRemovedNamesAndRenamedFields()
        {
            var upgrade = MarkdownContractDocument.LoadRepositoryFile(
                Documentation + "ROS2_PACKAGE_SPLIT_MIGRATION.md");
            var names = new HashSet<string>(
                upgrade.InlineCodeTokens.Concat(upgrade.CodeBlocks.SelectMany(block => block.Lines))
                    .Select(name => name.Trim()),
                StringComparer.Ordinal);

            Assert.Empty(new[]
            {
                "TerunEndpoint",
                "TerunAttribute.Source",
                "TerunAttribute.Targets",
                "TerunQosProfile",
                "_ros2NativeEnabled",
                "_ros2BridgeEnabled",
                "_ros2BridgeHost",
                "_ros2BridgePort",
                "_ros2BridgeAutoConnect",
                "_defaultRos2BridgeOutputEnabled",
                "_allowPublisherRos2BridgeOverride",
                "_ros2BridgeNamespace",
                "_ros2BridgeOutput",
                "_ros2BridgeTopicOverride",
                "_defaultTerunSubscriptionSource",
                "_terunRos2NativeCopyBudgetBytes",
                "_initialRosPackageName",
                "_publishStandardRos2CompressedImage",
                "_publishStandardRos2RawImage",
                "TerunEndpointResolution",
                "TerunRos2InterfacePackageWriter",
                "Ros2BridgeRuntime",
                "Ros2CdrWriter",
                "FoxgloveRuntime.RegisterRos2MsgSchemaChannel",
                "FoxglovePublisherBase.Ros2BridgeOutput"
            }.Except(names));
            Assert.Equal(
                new Dictionary<string, string>
                {
                    ["_publishPointCloud2NativeTfAnchor"] = "_publishPackedPointCloudTfAnchor",
                    ["_pointCloud2NativeTfParentFrame"] = "_packedPointCloudTfParentFrame",
                    ["_pointCloud2NativeTfChildFrame"] = "_packedPointCloudTfChildFrame",
                    ["_pointCloud2NativeTfTranslation"] = "_packedPointCloudTfTranslation",
                    ["_pointCloud2NativeTfRotationEuler"] = "_packedPointCloudTfRotationEuler",
                    ["_deskewedPointCloud2NativeTopic"] = "_deskewedPackedPointCloudTopic",
                    ["_deskewedPointCloud2NativeMaxPublishRateHz"] = "_deskewedPackedPointCloudMaxPublishRateHz"
                },
                upgrade.TableRows.Where(row => !row.IsHeader).ToDictionary(
                    row => row.Cells[0].Trim('`', ' '),
                    row => row.Cells[1].Trim('`', ' ')));
        }

        private static Type CompileSample()
        {
            var path = RoslynNegativeContractAssert.ResolveRepositoryFile(
                SampleRoot + "/Scripts/Ros2BridgeSampleDuplex.cs");
            var parseOptions = new CSharpParseOptions(LanguageVersion.CSharp9);
            using var stream = File.OpenRead(path);
            var compilation = CSharpCompilation.Create(
                "ros2_bridge_sample_" + Guid.NewGuid().ToString("N"),
                new[]
                {
                    CSharpSyntaxTree.ParseText(SourceText.From(stream, Encoding.UTF8), parseOptions, path),
                    CSharpSyntaxTree.ParseText(UnityStubs, parseOptions)
                },
                ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                    .Split(Path.PathSeparator)
                    .Where(reference => !string.IsNullOrWhiteSpace(reference))
                    .Append(typeof(TerunAttribute).Assembly.Location)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Select(reference => MetadataReference.CreateFromFile(reference)),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var generated = CSharpGeneratorDriver
                .Create(TerunAnalyzerTestComposition.CoreAndBridge(), parseOptions: parseOptions)
                .RunGenerators(compilation)
                .GetRunResult();
            Assert.DoesNotContain(generated.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
            Assert.Contains(
                generated.Results.SelectMany(result => result.GeneratedSources),
                source => source.HintName.Contains("ros2bridge", StringComparison.Ordinal));

            using var assembly = new MemoryStream();
            var emitted = compilation.Emit(assembly);
            Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)));
            return Assembly.Load(assembly.ToArray())
                .GetType("Unity2Foxglove.Ros2Bridge.Sample.Ros2BridgeSampleDuplex", true);
        }

        private const string UnityStubs = @"
namespace UnityEngine
{
    public class MonoBehaviour { }
    public sealed class DisallowMultipleComponent : System.Attribute { }
    public sealed class AddComponentMenu : System.Attribute { public AddComponentMenu(string name) { } }
    public sealed class SerializeField : System.Attribute { }
    public sealed class MinAttribute : System.Attribute { public MinAttribute(float minimum) { } }
    public static class Time { public static float unscaledTime => 0f; }
    public static class Mathf { public static float Max(float a, float b) => System.Math.Max(a, b); }
    public struct Rect { public Rect(float x, float y, float width, float height) { } }
    public static class GUI
    {
        public static void Box(Rect position, string text) { }
        public static void Label(Rect position, string text) { }
        public static bool Button(Rect position, string text) => false;
    }
}
namespace Unity2Foxglove.Ros2Bridge
{
    public static class Ros2BridgeTransportProvider { public const string ProviderId = ""unity2foxglove.ros2bridge""; }
}";
    }
}
