// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Guards the FoxRun native subscription policy and dependency boundary.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2ForUnity.Native;

namespace Unity.FoxgloveSDK.Tests
{
    internal static partial class FoxRunRos2NativeSubscriptionValidation
    {
        private const string CorePackageRoot = "Packages/dev.unity2foxglove.sdk";
        private const string OptionalRuntimeAsmdefGuid = "f8feed905315b394d8d0f92bf2441283";
        private const string OptionalRuntimeAsmdefPath =
            "Packages/dev.unity2foxglove.ros2forunity/Runtime/Unity2Foxglove.Ros2ForUnity.asmdef";
        private const string ValidationSource =
            CorePackageRoot + "/Tests/Runtime/FoxRunRos2NativeSubscriptionValidation.cs";
        private const string ValidationMeta = ValidationSource + ".meta";
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- FoxRun Native ROS2 Subscription Generation Boundary ---");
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
                "FoxRun native ROS2 subscription generation boundary: " + _passed + " checks passed.\n");
        }

        private static void VerifyWireEncodingAndProviderAxes()
        {
            var wireNames = Enum.GetNames(typeof(FoxRunEncoding));
            Check(wireNames.SequenceEqual(new[] { "Protobuf", "JSON", "MessagePack" })
                  && (int)(FoxRunEncoding)0 == 0
                  && (int)FoxRunEncoding.Protobuf == 1
                  && (int)FoxRunEncoding.JSON == 2
                  && (int)FoxRunEncoding.MessagePack == 3,
                "FoxRun encoding exposes Protobuf, JSON, and MessagePack while zero remains an internal omission sentinel");

            var publishProviders = typeof(FoxRunAttribute).GetProperty(
                nameof(FoxRunAttribute.PublishTransportIds));
            var subscribeProvider = typeof(FoxRunAttribute).GetProperty(
                nameof(FoxRunAttribute.SubscribeTransportId));
            Check(publishProviders?.PropertyType == typeof(string[])
                  && subscribeProvider?.PropertyType == typeof(string)
                  && FoxRunRos2TransportProvider.IdValue
                     == "unity2foxglove.r2fu"
                  && FoxgloveWebSocketTransport.Id
                     == "foxglove.websocket"
                  && typeof(FoxRunDeliveryReliability).IsEnum,
                "FoxRun directions use stable neutral Provider IDs while R2FU owns its transport identity");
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
                CorePackageRoot + "/Runtime/Components/Manager/FoxgloveManager.FoxRunSubscriptionSession.cs");
            var onEnable = PhaseValidationSourceHelpers.SourceMethod(manager, "private void OnEnable()");
            var update = PhaseValidationSourceHelpers.SourceMethod(manager, "private void Update()");
            var onDisable = PhaseValidationSourceHelpers.SourceMethod(manager, "private void OnDisable()");
            var onDestroy = PhaseValidationSourceHelpers.SourceMethod(manager, "private void OnDestroy()");
            var sync = PhaseValidationSourceHelpers.SourceMethod(
                session,
                "private void SyncFoxRunSubscriptionSession()");

            Check(OccursBefore(
                      onEnable,
                      "BeginFoxRunSubscriptionSessionIfNeeded();",
                      "StartServer();")
                  && OccursBefore(
                      onDisable,
                      "EndFoxRunSubscriptionSession,",
                      "StopServer(restoreLivePublishers: true),")
                  && OccursBefore(
                      onDestroy,
                      "EndFoxRunSubscriptionSession,",
                      "StopServer(restoreLivePublishers: true),"),
                "Manager enable, update, and teardown own the subscription session lifecycle");

            var startServer = PhaseValidationSourceHelpers.SourceMethod(
                server,
                "public void StartServer()");
            Check(OccursBefore(
                      startServer,
                      "BeginFoxRunPublishSessionIfNeeded();",
                      "BeginFoxRunSubscriptionSessionIfNeeded();")
                  && OccursBefore(
                      startServer,
                      "BeginFoxRunSubscriptionSessionIfNeeded();",
                      "if (!_foxgloveOutputEnabled)"),
                "WebSocket start ensures both Manager-lifetime directional snapshots before the output gate");
        }

        private static void VerifyLegacyProviderMigrationDefaultsToWebSocket()
        {
            // Migrated to FoxRunRos2NativeSubAndCiContractsTests.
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
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/FoxRunRos2TransportProvider.cs");
            Check(!File.Exists(legacySink),
                "the retired outbound-only sink is gone and one R2FU Provider owns both directions");
        }

        private static void VerifyTypedGenerationAndNativeCatalogExclusion()
        {
            // Emitter and catalog negative guards migrated to FoxRunRos2NativeSubAndCiContractsTests.
            Check(Phase176Validation.CatalogProjectsUnambiguousWebSocketProvider()
                  && FoxRunMessagePackDuplexToolingValidation.CatalogProjectsWebSocketWithNativeOnlyBinding(),
                "byte router and subscription catalog exclude effective native contracts");
        }

        private static void VerifyDiagnosticIdSemanticRanges()
        {
            var diagnostics = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                CorePackageRoot + "/Editor/SourceGenerators/src/FoxgloveLogSourceGenerator.Diagnostics.cs");
            var unshipped = PhaseValidationSourceHelpers.ReadRequiredRepoText(
                CorePackageRoot + "/Editor/SourceGenerators/AnalyzerReleases.Unshipped.md");
            var subscribe = new[]
            {
                new KeyValuePair<string, string>("UnsupportedInboundShape", "FOXRUN200"),
                new KeyValuePair<string, string>("InboundNaming", "FOXRUN202"),
                new KeyValuePair<string, string>("InboundTargetNotWritable", "FOXRUN203"),
                new KeyValuePair<string, string>("SharedInboundTargetNotWritable", "FOXRUN203"),
                new KeyValuePair<string, string>("InvalidStreamDeclaration", "FOXRUN215"),
                new KeyValuePair<string, string>("StreamInitializerMissing", "FOXRUN216"),
            };
            var infrastructure = new[]
            {
                new KeyValuePair<string, string>("InvalidFoxRunFlow", "FOXRUN600"),
                new KeyValuePair<string, string>("InvalidEncoding", "FOXRUN602"),
                new KeyValuePair<string, string>("InvalidProtobufFieldNumber", "FOXRUN603"),
                new KeyValuePair<string, string>("MixedTopicEncoding", "FOXRUN604"),
                new KeyValuePair<string, string>("DuplicateProtobufFieldNumber", "FOXRUN605"),
                new KeyValuePair<string, string>("TriggerRateConflict", "FOXRUN609"),
                new KeyValuePair<string, string>("GeneratedMethodConflict", "FOXRUN610"),
                new KeyValuePair<string, string>("UnsupportedMessagePackShape", "FOXRUN616"),
                new KeyValuePair<string, string>("MessagePackProtobufFieldNumber", "FOXRUN617"),
                new KeyValuePair<string, string>("MessagePackInboundTopology", "FOXRUN618"),
                new KeyValuePair<string, string>("MessagePackSchedule", "FOXRUN619"),
                new KeyValuePair<string, string>("InvalidTransportSelection", "FOXRUN620"),
                new KeyValuePair<string, string>("InvalidDirectionalTransport", "FOXRUN621"),
                new KeyValuePair<string, string>("InvalidDeliveryPolicy", "FOXRUN622"),
            };

            // Negative diagnostic and R2FU unshipped ledger checks migrated to FoxRunRos2NativeSubAndCiContractsTests.
            // Positive FOXR2F diagnostics and unshipped ledger checks migrated to Ros2ForUnityLifecycleAndBridgeCatalogContractsTests.
            var expected = subscribe.Concat(infrastructure).ToArray();
            Check(expected.All(pair => HasDiagnosticDescriptorId(diagnostics, pair.Key, pair.Value))
                  && HasReservedBeforeReleaseRow(
                      unshipped,
                      "FOXRUN201",
                      "Retired before release; subscription policy now applies symmetrically and this ID is permanently reserved.")
                  && HasReservedBeforeReleaseRow(
                      unshipped,
                      "FOXRUN400",
                      "Retired before release; valid PublishAndSubscribe is an explicit flow and ownership guidance belongs in documentation, so this ID remains permanently reserved.")
                  && HasReservedBeforeReleaseRow(
                      unshipped,
                      "FOXRUN401",
                      "Retired before release; directional profiles resolve full-duplex encodings independently and this ID remains permanently reserved.")
                  && HasReservedBeforeReleaseRow(
                      unshipped,
                      "FOXRUN205",
                      "Retired before release; Ros2Native is now a legal Subscribe or PublishAndSubscribe Source and this ID remains permanently reserved.")
                  && HasReservedBeforeReleaseRow(
                      unshipped,
                      "FOXRUN206",
                      "Retired before release; directional Encoding legality now uses FOXRUN612 and this ID remains permanently reserved.")
                  && HasReservedBeforeReleaseRow(
                      unshipped,
                      "FOXRUN214",
                      "Retired before release; directional Source legality now uses FOXRUN612 and this ID remains permanently reserved.")
                  && HasReservedBeforeReleaseRow(
                      unshipped,
                      "FOXRUN213",
                      "Retired before release; explicit QoS without a ROS 2 direction now fails with FOXRUN614 and this ID remains permanently reserved.")
                  && HasReservedBeforeReleaseRow(
                      unshipped,
                      "FOXRUN601",
                      "Retired before release with the removed Unless declaration and remains permanently reserved."),
                "core reserves removed ROS diagnostics in the unshipped ledger");
        }
    }
}
