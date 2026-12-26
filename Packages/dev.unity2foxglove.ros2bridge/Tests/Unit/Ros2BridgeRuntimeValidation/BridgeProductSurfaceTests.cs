// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.Tests.Unit.Phase186
{
    /// <remarks>Phase192 source sections: BridgeProductAcceptance.cs</remarks>
    public sealed partial class BridgeProductSurfaceTests
    {
        private const string SampleRoot =
            "Packages/dev.unity2foxglove.ros2bridge/Samples~/Ros2BridgeSample";

        [Fact]
        public void SampleDeclaresPublishSubscribeAndFullDuplexContracts()
        {
            var path = PathOf(SampleRoot + "/Scripts/Ros2BridgeSampleDuplex.cs");
            Assert.True(File.Exists(path), path);
            var source = File.ReadAllText(path);

            Assert.Contains("Mode = TerunFlow.Publish,", source, StringComparison.Ordinal);
            Assert.Contains("Mode = TerunFlow.Subscribe,", source, StringComparison.Ordinal);
            Assert.Contains(
                "Mode = TerunFlow.PublishAndSubscribe,",
                source,
                StringComparison.Ordinal);
            Assert.Contains(
                "Policy = TerunPolicy.Change,",
                source,
                StringComparison.Ordinal);
            Assert.Contains(
                "private Foxglove.Log _incoming",
                source,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "private Foxglove.Log _subscribe",
                source,
                StringComparison.Ordinal);
            Assert.Contains(
                "Ros2BridgeTransportProvider.ProviderId",
                source,
                StringComparison.Ordinal);
            Assert.Contains("Foxglove.Log", source, StringComparison.Ordinal);
            Assert.Contains("[CallerFilePath]", source, StringComparison.Ordinal);
            Assert.Contains("[CallerLineNumber]", source, StringComparison.Ordinal);
            Assert.DoesNotContain("Line = 186", source, StringComparison.Ordinal);
        }

        [Fact]
        public void SampleSceneHasAUnityOwnedBuilderAndDuplexComponent()
        {
            var builderPath = PathOf(
                SampleRoot + "/Editor/Ros2BridgeSampleSceneBuilder.cs");
            Assert.True(File.Exists(builderPath), builderPath);
            var builder = File.ReadAllText(builderPath);
            Assert.Contains("EditorSceneManager.SaveScene", builder, StringComparison.Ordinal);
            Assert.Contains("new SerializedObject(manager)", builder, StringComparison.Ordinal);
            Assert.Contains("_terunPublishTransportIds", builder, StringComparison.Ordinal);
            Assert.Contains("_terunSubscribeTransportId", builder, StringComparison.Ordinal);
            Assert.Contains("_enableTerunInbound", builder, StringComparison.Ordinal);
            Assert.DoesNotContain("WriteAllText", builder, StringComparison.Ordinal);

            var duplexMeta = File.ReadAllText(PathOf(
                SampleRoot + "/Scripts/Ros2BridgeSampleDuplex.cs.meta"));
            var guidLine = Array.Find(
                duplexMeta.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries),
                line => line.StartsWith("guid: ", StringComparison.Ordinal));
            Assert.False(string.IsNullOrWhiteSpace(guidLine));
            var scene = File.ReadAllText(PathOf(
                SampleRoot + "/Scenes/Ros2BridgeSample.unity"));
            Assert.Contains(guidLine, scene, StringComparison.Ordinal);
            Assert.Contains(
                "_terunSubscribeTransportId: unity2foxglove.ros2bridge",
                scene,
                StringComparison.Ordinal);
            Assert.Contains("_enableTerunInbound: 1", scene, StringComparison.Ordinal);
            Assert.DoesNotContain(
                "/terun/phase186/p186h_",
                scene,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "phase186h-",
                scene,
                StringComparison.Ordinal);
        }

        [Fact]
        public void BridgeDocsLockProductBoundariesAndBreakingMigration()
        {
            var guide = File.ReadAllText(PathOf(
                "Packages/dev.unity2foxglove.ros2bridge/Documentation~/en/16_ROS2_Bridge_Sample.md"));
            foreach (var required in new[]
                     {
                         "foxglove.websocket",
                         "unity2foxglove.r2fu",
                         "unity2foxglove.ros2bridge",
                         "zero or more",
                         "exactly one",
                         "no fallback",
                         "127.0.0.1",
                         "Starting",
                         "Reconnecting",
                         "PublishAndSubscribe"
                     })
            {
                Assert.Contains(required, guide, StringComparison.Ordinal);
            }
            Assert.Contains(
                "Arbitrary remote hosts, wildcard/LAN/public peers, TLS, ROS services, ROS actions, and ROS parameters are outside this product boundary.",
                guide.Replace("\r\n", "\n").Replace("\n", " "),
                StringComparison.Ordinal);
            foreach (var forbidden in new[]
                     {
                         "automatically installs",
                         "automatically starts",
                         "supports remote ROS",
                         "supports TLS",
                         "supports ROS services",
                         "supports ROS actions",
                         "supports ROS parameters"
                     })
            {
                Assert.DoesNotContain(forbidden, guide, StringComparison.OrdinalIgnoreCase);
            }

            var upgrade = File.ReadAllText(PathOf(
                "Packages/dev.unity2foxglove.ros2bridge/Documentation~/en/PHASE186_BREAKING_UPGRADE.md"));
            foreach (var removed in new[]
                     {
                         "TerunEndpoint",
                         "Source",
                         "Targets",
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
                     })
            {
                Assert.Contains(removed, upgrade, StringComparison.Ordinal);
            }
            foreach (var requiredMigration in new[]
                     {
                         "ITerunTransportProviderDrawer.Order",
                         "ITerunManagerSetupDrawer.Order",
                         "`foxglove.websocket` is reserved",
                         "duplicate drawer IDs remain conflicted",
                         "does not fall back to foxglove.websocket",
                         "installed Provider choices"
                     })
            {
                Assert.Contains(
                    requiredMigration,
                    upgrade,
                    StringComparison.Ordinal);
            }
        }

        [Fact]
        public void ManagerStatusRenderingReadsRepairableSerializedProviderIds()
        {
            var editor = File.ReadAllText(PathOf(
                "Packages/dev.unity2foxglove.sdk/Editor/Manager/"
                + "FoxgloveManagerEditor.PublishData.cs"));
            var status = Slice(
                editor,
                "private static void DrawTerunTransportObservedStatus(",
                "private static string DirectionLabel(");

            Assert.Contains(
                "SerializedProperty publishTransportIds",
                status,
                StringComparison.Ordinal);
            Assert.Contains(
                "ReadSerializedStringSet(publishTransportIds)",
                status,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "ConfiguredTerunPublishTransportIds",
                status,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "ConfiguredTerunSubscribeTransportId",
                status,
                StringComparison.Ordinal);
        }

        [Fact]
        public void ManagerConfiguredProviderAccessorsFailClosedOnSerializedDamage()
        {
            var manager = File.ReadAllText(PathOf(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/"
                + "FoxgloveManager.TerunTransportProviders.cs"));
            var publish = Slice(
                manager,
                "public IReadOnlyList<TerunTransportId> ConfiguredTerunPublishTransportIds",
                "/// <summary>Configured subscribe ID for the next Manager session.</summary>");
            Assert.Contains(
                "TerunTransportSelection.TryCreate(",
                publish,
                StringComparison.Ordinal);
            Assert.Contains(
                "Array.Empty<TerunTransportId>()",
                publish,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "new TerunTransportSelection(",
                publish,
                StringComparison.Ordinal);

            var subscribe = Slice(
                manager,
                "public TerunTransportId ConfiguredTerunSubscribeTransportId",
                "public TerunTransportRegistrationResult RegisterTerunTransportProvider(");
            Assert.Contains(
                "TerunTransportId.TryCreate(",
                subscribe,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "new TerunTransportId(",
                subscribe,
                StringComparison.Ordinal);
        }

        [Fact]
        public void RepositoryReadmeUsesProviderPackageAndDirectionalVocabulary()
        {
            var readme = File.ReadAllText(PathOf("README.md"));
            Assert.Contains(
                "dev.unity2foxglove.ros2bridge",
                readme,
                StringComparison.Ordinal);
            Assert.Contains(
                "PublishTransportIds",
                readme,
                StringComparison.Ordinal);
            Assert.Contains(
                "SubscribeTransportId",
                readme,
                StringComparison.Ordinal);
            Assert.DoesNotContain("TerunEndpoint", readme, StringComparison.Ordinal);
            Assert.DoesNotContain("Bridge is publish-only", readme, StringComparison.Ordinal);

            var protocol = File.ReadAllText(PathOf(
                "Packages/dev.unity2foxglove.ros2bridge/Documentation~/en/U2R2_PROTOCOL.md"));
            Assert.Contains(
                "production Bridge runtime consumes this v2 session",
                protocol,
                StringComparison.Ordinal);
            Assert.DoesNotContain("not yet wired", protocol, StringComparison.Ordinal);
        }

    }
}
