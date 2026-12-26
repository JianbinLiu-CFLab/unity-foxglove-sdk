// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Guards the Terun native subscription policy and dependency boundary.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Newtonsoft.Json.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2ForUnity.Native;

namespace Unity.FoxgloveSDK.Tests
{
    internal static partial class TerunRos2NativeSubscriptionValidation
    {
        private const string CorePackageRoot = "Packages/dev.unity2foxglove.sdk";
        private const string OptionalRuntimeAsmdefGuid = "f8feed905315b394d8d0f92bf2441283";
        private const string OptionalRuntimeAsmdefPath =
            "Packages/dev.unity2foxglove.ros2forunity/Runtime/Unity2Foxglove.Ros2ForUnity.asmdef";
        private const string ValidationSource =
            CorePackageRoot + "/Tests/Runtime/TerunRos2NativeSubscriptionValidation.cs";
        private const string ValidationMeta = ValidationSource + ".meta";
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Terun Native ROS2 Subscription Generation Boundary ---");
            _passed = 0;

            VerifyWireEncodingAndProviderAxes();
            VerifyDependencyInspectionCoverage();
            VerifyCoreDependencyBoundary();
            VerifyIndependentManagerSubscriptionSession();
            VerifyLegacyProviderMigrationDefaultsToWebSocket();
            VerifyExistingR2fuSinkRemainsOutboundOnly();
            VerifyTypedGenerationAndNativeCatalogExclusion();
            VerifyDiagnosticIdSemanticRanges();
            VerifyDiagnosticIdLegacyLedger();
            VerifyOptionalCompilationLanes();
            VerifyNativeHostLifecycleBoundary();
            VerifyRuntimeDiagnosticsSurface();
            VerifyManualOwnershipProbe();
            VerifyInteropAcceptanceSurface();
            VerifyPermanentOptionalCompilationCiGates();
            VerifyRegistryAndProjectWiring();

            Console.WriteLine(
                "Terun native ROS2 subscription generation boundary: " + _passed + " checks passed.\n");
        }

        private static void VerifyWireEncodingAndProviderAxes()
        {
            var wireNames = Enum.GetNames(typeof(TerunEncoding));
            Check(wireNames.SequenceEqual(new[] { "Protobuf", "JSON", "MessagePack" })
                  && (int)(TerunEncoding)0 == 0
                  && (int)TerunEncoding.Protobuf == 1
                  && (int)TerunEncoding.JSON == 2
                  && (int)TerunEncoding.MessagePack == 3,
                "Terun encoding exposes Protobuf, JSON, and MessagePack while zero remains an internal omission sentinel");

            var publishProviders = typeof(TerunAttribute).GetProperty(
                nameof(TerunAttribute.PublishTransportIds));
            var subscribeProvider = typeof(TerunAttribute).GetProperty(
                nameof(TerunAttribute.SubscribeTransportId));
            Check(publishProviders?.PropertyType == typeof(string[])
                  && subscribeProvider?.PropertyType == typeof(string)
                  && TerunRos2TransportProvider.IdValue
                     == "unity2foxglove.r2fu"
                  && FoxgloveWebSocketTransport.Id
                     == "foxglove.websocket"
                  && typeof(TerunDeliveryReliability).IsEnum,
                "Terun directions use stable neutral Provider IDs while R2FU owns its transport identity");
        }

        private static void VerifyDependencyInspectionCoverage()
        {
            var asmdefGuidFixture = JObject.Parse(
                "{\"references\":[\"GUID:" + OptionalRuntimeAsmdefGuid + "\"]}");
            var precompiledAsmdefFixture = JObject.Parse(
                "{\"precompiledReferences\":[\"ROS2.dll\"]}");
            var projectFixture = XDocument.Parse(
                "<Project><ItemGroup><Reference Include=\"ROS2ForUnity, Version=1.0.0.0\" /></ItemGroup></Project>");
            var packageFixture = JObject.Parse(
                "{\"dependencies\":{\"optional-adapter\":\"file:../dev.unity2foxglove.ros2forunity\"}}");
            var repoRoot = PhaseValidationSourceHelpers.FindRequiredRepoRoot();
            var guidIndex = BuildAsmdefGuidIndex(repoRoot);
            var guidReference = ReadAsmdefReferences(asmdefGuidFixture).Single();
            var resolved = TryResolveAsmdefReference(guidReference, guidIndex, out var target);

            Check(resolved
                  && target.RelativePath == OptionalRuntimeAsmdefPath
                  && target.Name == "Unity2Foxglove.Ros2ForUnity"
                  && IsOptionalAsmdefReference(guidReference, guidIndex)
                  && !IsOptionalAsmdefReference(
                      "GUID:00000000000000000000000000000000",
                      guidIndex)
                  && ReadAsmdefReferences(precompiledAsmdefFixture).Any(IsOptionalNativeDependency)
                  && ReadProjectDependencyReferences(projectFixture).Any(IsOptionalNativeDependency)
                  && ReadPackageDependencyReferences(packageFixture).Any(IsOptionalNativeDependency)
                  && IsBuildArtifactPath(Path.Combine("source", "obj", "generated.csproj"))
                  && !IsBuildArtifactPath(Path.Combine("source", "Runtime", "source.csproj")),
                "dependency inspection resolves tracked asmdef GUIDs, covers direct and precompiled references, and excludes build artifacts");
        }

        private static void VerifyCoreDependencyBoundary()
        {
            var repoRoot = PhaseValidationSourceHelpers.FindRequiredRepoRoot();
            var coreRoot = Path.Combine(
                repoRoot,
                CorePackageRoot.Replace('/', Path.DirectorySeparatorChar));
            var guidIndex = BuildAsmdefGuidIndex(repoRoot);

            var forbiddenAsmdefReferences = EnumerateSourceDefinitionFiles(coreRoot, "*.asmdef")
                .SelectMany(ReadAsmdefReferences)
                .Where(reference => IsOptionalAsmdefReference(reference, guidIndex))
                .ToArray();
            Check(forbiddenAsmdefReferences.Length == 0,
                "core asmdef references remain free of optional ROS2 For Unity dependencies");

            var forbiddenProjectReferences = EnumerateSourceDefinitionFiles(coreRoot, "*.csproj")
                .Where(path => !IsTestProjectPath(coreRoot, path))
                .SelectMany(ReadProjectDependencyReferences)
                .Where(IsOptionalNativeDependency)
                .ToArray();
            var package = JObject.Parse(PhaseValidationSourceHelpers.ReadRequiredRepoText(
                CorePackageRoot + "/package.json"));
            var packageReferences = ReadPackageDependencyReferences(package);
            Check(forbiddenProjectReferences.Length == 0
                  && !packageReferences.Any(IsOptionalNativeDependency),
                "core project and package references remain free of optional ROS2 For Unity dependencies");
        }

        private static void VerifyIndependentManagerSubscriptionSession()
        {
            var manager = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                CorePackageRoot + "/Runtime/Components/Manager/FoxgloveManager.cs");
            var server = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                CorePackageRoot + "/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var session = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                CorePackageRoot + "/Runtime/Components/Manager/FoxgloveManager.TerunSubscriptionSession.cs");
            var onEnable = PhaseValidationSourceHelpers.SourceMethod(manager, "private void OnEnable()");
            var update = PhaseValidationSourceHelpers.SourceMethod(manager, "private void Update()");
            var onDisable = PhaseValidationSourceHelpers.SourceMethod(manager, "private void OnDisable()");
            var onDestroy = PhaseValidationSourceHelpers.SourceMethod(manager, "private void OnDestroy()");
            var sync = PhaseValidationSourceHelpers.SourceMethod(
                session,
                "private void SyncTerunSubscriptionSession()");

            Check(OccursBefore(
                      onEnable,
                      "BeginTerunSubscriptionSessionIfNeeded();",
                      "StartServer();")
                  && OccursBefore(
                      onDisable,
                      "EndTerunSubscriptionSession,",
                      "StopServer(restoreLivePublishers: true),")
                  && OccursBefore(
                      onDestroy,
                      "EndTerunSubscriptionSession,",
                      "StopServer(restoreLivePublishers: true),"),
                "Manager enable, update, and teardown own the subscription session lifecycle");

            var startServer = PhaseValidationSourceHelpers.SourceMethod(
                server,
                "public void StartServer()");
            var stopServer = PhaseValidationSourceHelpers.SourceMethod(
                server,
                "private void StopServer(bool restoreLivePublishers)");
            Check(OccursBefore(
                      startServer,
                      "BeginTerunPublishSessionIfNeeded();",
                      "BeginTerunSubscriptionSessionIfNeeded();")
                  && OccursBefore(
                      startServer,
                      "BeginTerunSubscriptionSessionIfNeeded();",
                      "if (!_foxgloveOutputEnabled)")
                  && !stopServer.Contains("EndTerunSubscriptionSession", StringComparison.Ordinal)
                  && !stopServer.Contains("EndTerunPublishSession", StringComparison.Ordinal),
                "WebSocket start ensures both Manager-lifetime directional snapshots before the output gate and restart preserves them");
        }

        private static void VerifyLegacyProviderMigrationDefaultsToWebSocket()
        {
            var inbound = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                CorePackageRoot + "/Runtime/Components/Manager/FoxgloveManager.Inbound.cs");
            var providers = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                CorePackageRoot + "/Runtime/Components/Manager/FoxgloveManager.TerunTransportProviders.cs");
            var managerMigration = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                CorePackageRoot + "/Runtime/Components/Manager/FoxgloveManager.TerunPolicyMigration.cs");
            var attribute = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                CorePackageRoot + "/Runtime/Components/Attributes/TerunAttribute.cs");

            Check(!providers.Contains(
                      "string.IsNullOrWhiteSpace(_terunSubscribeTransportId)",
                      StringComparison.Ordinal)
                  && !managerMigration.Contains(
                      "_defaultTerunSubscriptionSource",
                      StringComparison.Ordinal)
                  && !attribute.Contains("TerunEndpoint", StringComparison.Ordinal),
                "neutral Provider selections default to WebSocket and the retired serialized endpoint model is absent");
        }

        private static void VerifyExistingR2fuSinkRemainsOutboundOnly()
        {
            var repoRoot = PhaseValidationSourceHelpers.FindRequiredRepoRoot();
            var legacySink = Path.Combine(
                repoRoot,
                "Packages",
                "dev.unity2foxglove.ros2forunity",
                "Runtime",
                "Ros2R2FUTopicSink.cs");
            var provider = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Terun/TerunRos2TransportProvider.cs");
            Check(!File.Exists(legacySink),
                "the retired outbound-only sink is gone and one R2FU Provider owns both directions");
        }

        private static void VerifyTypedGenerationAndNativeCatalogExclusion()
        {
            var emitter = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Native/Terun/Ros2InputDispatchEmitter.cs");
            var router = PhaseValidationSourceHelpers.ReadRegisteredCSharpSource(
                CorePackageRoot + "/Runtime/Components/Terun/TerunInputRouter.cs",
                CorePackageRoot + "/Runtime/Components/Terun/Decomposed/TerunInputRouter/Dispatch.cs",
                CorePackageRoot + "/Runtime/Components/Terun/Decomposed/TerunInputRouter/Lifetime.cs");
            var catalog = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                CorePackageRoot + "/Runtime/Components/Terun/TerunSubscriptionCatalog.cs");

            Check(!emitter.Contains("MakeGenericMethod", StringComparison.Ordinal)
                  && !emitter.Contains("Activator", StringComparison.Ordinal)
                  && !emitter.Contains("dynamic", StringComparison.Ordinal)
                  && !emitter.Contains("EnqueueRaw", StringComparison.Ordinal),
                "generated native registration is closed-generic and supplies owned copy before apply without raw enqueue");

            Check(Phase176Validation.CatalogProjectsUnambiguousWebSocketProvider()
                  && TerunMessagePackDuplexToolingValidation.CatalogProjectsWebSocketWithNativeOnlyBinding()
                  && !catalog.Contains("\"cdr\"", StringComparison.OrdinalIgnoreCase),
                "byte router and subscription catalog exclude effective native contracts and never advertise cdr");
        }

        private static void VerifyDiagnosticIdSemanticRanges()
        {
            var diagnostics = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                CorePackageRoot + "/Editor/SourceGenerators/src/FoxgloveLogSourceGenerator.Diagnostics.cs");
            var unshipped = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                CorePackageRoot + "/Editor/SourceGenerators/AnalyzerReleases.Unshipped.md");
            var r2fuDiagnostics = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/SourceGenerators/src/TerunR2fuDiagnostics.cs");
            var r2fuUnshipped = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/SourceGenerators/AnalyzerReleases.Unshipped.md");
            var subscribe = new[]
            {
                new KeyValuePair<string, string>("UnsupportedInboundShape", "TERUN200"),
                new KeyValuePair<string, string>("InboundNaming", "TERUN202"),
                new KeyValuePair<string, string>("InboundTargetNotWritable", "TERUN203"),
                new KeyValuePair<string, string>("SharedInboundTargetNotWritable", "TERUN203"),
                new KeyValuePair<string, string>("InvalidStreamDeclaration", "TERUN215"),
                new KeyValuePair<string, string>("StreamInitializerMissing", "TERUN216"),
            };
            var infrastructure = new[]
            {
                new KeyValuePair<string, string>("InvalidTerunFlow", "TERUN600"),
                new KeyValuePair<string, string>("InvalidEncoding", "TERUN602"),
                new KeyValuePair<string, string>("InvalidProtobufFieldNumber", "TERUN603"),
                new KeyValuePair<string, string>("MixedTopicEncoding", "TERUN604"),
                new KeyValuePair<string, string>("DuplicateProtobufFieldNumber", "TERUN605"),
                new KeyValuePair<string, string>("TriggerRateConflict", "TERUN609"),
                new KeyValuePair<string, string>("GeneratedMethodConflict", "TERUN610"),
                new KeyValuePair<string, string>("UnsupportedMessagePackShape", "TERUN616"),
                new KeyValuePair<string, string>("MessagePackProtobufFieldNumber", "TERUN617"),
                new KeyValuePair<string, string>("MessagePackInboundTopology", "TERUN618"),
                new KeyValuePair<string, string>("MessagePackSchedule", "TERUN619"),
                new KeyValuePair<string, string>("InvalidTransportSelection", "TERUN620"),
                new KeyValuePair<string, string>("InvalidDirectionalTransport", "TERUN621"),
                new KeyValuePair<string, string>("InvalidDeliveryPolicy", "TERUN622"),
            };
            var retiredClosedTransport = new[]
            {
                "TERUN204",
                "TERUN207",
                "TERUN208",
                "TERUN209",
                "TERUN210",
                "TERUN211",
                "TERUN212",
                "TERUN402",
                "TERUN606",
                "TERUN607",
                "TERUN608",
                "TERUN611",
                "TERUN612",
                "TERUN613",
                "TERUN614",
                "TERUN615",
            };
            var r2fuOwned = Enumerable.Range(1, 16)
                .Select(number => "FOXR2F" + number.ToString("000"))
                .ToArray();

            Check(!diagnostics.Contains("PublishAndSubscribe diagnostics", StringComparison.Ordinal),
                "core Terun diagnostics retain only neutral publish, subscribe, and cross-direction ranges");

            // Positive FOXR2F diagnostics and unshipped ledger checks migrated to Ros2ForUnityLifecycleAndBridgeCatalogContractsTests.
            var expected = subscribe.Concat(infrastructure).ToArray();
            Check(expected.All(pair => HasDiagnosticDescriptorId(diagnostics, pair.Key, pair.Value))
                  && !diagnostics.Contains("IgnoredSubscribePolicy", StringComparison.Ordinal)
                  && HasReservedBeforeReleaseRow(
                      unshipped,
                      "TERUN201",
                      "Retired before release; subscription policy now applies symmetrically and this ID is permanently reserved.")
                  && HasReservedBeforeReleaseRow(
                      unshipped,
                      "TERUN400",
                      "Retired before release; valid PublishAndSubscribe is an explicit flow and ownership guidance belongs in documentation, so this ID remains permanently reserved.")
                  && HasReservedBeforeReleaseRow(
                      unshipped,
                      "TERUN401",
                      "Retired before release; directional profiles resolve full-duplex encodings independently and this ID remains permanently reserved.")
                  && HasReservedBeforeReleaseRow(
                      unshipped,
                      "TERUN205",
                      "Retired before release; Ros2Native is now a legal Subscribe or PublishAndSubscribe Source and this ID remains permanently reserved.")
                  && HasReservedBeforeReleaseRow(
                      unshipped,
                      "TERUN206",
                      "Retired before release; directional Encoding legality now uses TERUN612 and this ID remains permanently reserved.")
                  && HasReservedBeforeReleaseRow(
                      unshipped,
                      "TERUN214",
                      "Retired before release; directional Source legality now uses TERUN612 and this ID remains permanently reserved.")
                  && HasReservedBeforeReleaseRow(
                      unshipped,
                      "TERUN213",
                      "Retired before release; explicit QoS without a ROS 2 direction now fails with TERUN614 and this ID remains permanently reserved.")
                  && HasReservedBeforeReleaseRow(
                      unshipped,
                      "TERUN601",
                      "Retired before release with the removed Unless declaration and remains permanently reserved.")
                  && retiredClosedTransport.All(id =>
                      !diagnostics.Contains(id, StringComparison.Ordinal))
                  && !r2fuUnshipped.Contains("TERUN", StringComparison.Ordinal),
                "core reserves removed ROS diagnostics while R2FU unshipped release notes exclude TERUN");
        }
    }
}
