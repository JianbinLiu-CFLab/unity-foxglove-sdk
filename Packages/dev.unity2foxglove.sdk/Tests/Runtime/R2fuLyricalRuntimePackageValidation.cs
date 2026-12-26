// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 146B validation for the R2FU Lyrical Win64 runtime package.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    /// <remarks>Phase192 source sections: Phase162SmokeHelperCapturesZenohRouterFlow.cs</remarks>
    public static partial class R2fuLyricalRuntimePackageValidation
    {
        private const string RuntimePackage =
            "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64";
        private const string AdapterPackage =
            "Packages/dev.unity2foxglove.ros2forunity";
        private const string LyricalScripts =
            "Scripts/ros2forunity/windows/lyrical";
        private const string UnityManifestPath =
            "Unity2Foxglove/Packages/manifest.json";
        private const string UnityLockPath =
            "Unity2Foxglove/Packages/packages-lock.json";
        private const string RegistryPath =
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs";
        private const string ProjectPath =
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj";
        private const string HumbleRuntimePackage =
            "Packages/dev.unity2foxglove.ros2forunity.runtime.humble.win64";
        private const string JazzyRuntimePackage =
            "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64";
        private const string Phase162SmokeHelper =
            "Scripts/smoke/ros2/phase162_lyrical_zenoh_player_smoke.py";
        private static int _passed;
        private static readonly Dictionary<string, string> FileTextCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 146B: R2FU Lyrical Win64 Runtime Package ===");
            _passed = 0;

            RuntimePackageShapeIsPresent();
            AdapterManifestRecordsLyricalRuntime();
            SelectorDiscoversLyricalCandidateRuntime();
            UnityProjectResolvesOnlyOneRuntime();
            RuntimeCandidatesAreNotEmbedded();
            ValidationRegistryWiresPhase146B();

            Console.WriteLine($"Phase 146B: {_passed} checks passed.");
        }

        public static void ValidatePhase162()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 162: R2FU Lyrical Zenoh Runtime Selection ===");
            _passed = 0;

            Phase162RuntimePackageAdvertisesSelectableRmw();
            Phase162PayloadIncludesZenohAndBaselineAssets();
            Phase162ReadmesDocumentZenohPrerequisites();
            _passed += R2fuJazzyRuntimeRefreshValidation.ValidateNativeBridgeLifecycleGuards("162-G");
            Phase162SmokeHelperCapturesZenohRouterFlow();
            Phase162LyricalRuntimeStopsExecutorsBeforeZenohShutdown();
            Phase162LyricalRuntimeComponentLifecycleIsBounded();
            Phase162PointCloud2UsesSensorDataQos();
            Phase162ValidationRegistryIsWired();

            Console.WriteLine($"Phase 162: {_passed} checks passed.");
        }

        private static void RuntimePackageShapeIsPresent()
        {
            Check(RepoFileExists(RuntimePackage + "/package.json"),
                "146B-A1: Lyrical runtime package.json is present");
            Check(RepoFileExists(RuntimePackage + "/RuntimeSupport/runtime-manifest.json"),
                "146B-A2: Lyrical runtime manifest is present");
            Check(RepoFileExists(RuntimePackage + "/RuntimeSupport/r2fu-lyrical-win64-runtime-inventory.json"),
                "146B-A3: Lyrical runtime inventory is present");
            Check(RepoFileExists(RuntimePackage + "/THIRD_PARTY_NOTICES.md"),
                "146B-A4: Lyrical runtime notices are present");

            // 146B-A5 migrated to RuntimePhase94To95LyricalAndRemoteGatewayContractsTests.

            var manifest = ReadRepoText(RuntimePackage + "/RuntimeSupport/runtime-manifest.json");
            var runtimeMetadata = JObject.Parse(manifest);
            var middleware = runtimeMetadata["supportedRmwImplementations"].Values<string>().OrderBy(name => name, StringComparer.Ordinal);
            Check((string)runtimeMetadata["defaultRmwImplementation"] == "rmw_fastrtps_cpp"
                  && middleware.SequenceEqual(new[] { "rmw_fastrtps_cpp", "rmw_zenoh_cpp" })
                  && middleware.All(name => File.Exists(RepoPath(RuntimePackage + "/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/" + name + ".dll"))),
                "146B-A7: Lyrical default middleware and both supported native libraries are present");

            // 146B-A8 migrated to RuntimePhase94To95LyricalAndRemoteGatewayContractsTests.
        }

        private static void AdapterManifestRecordsLyricalRuntime()
        {
            var manifest = ReadRepoText(AdapterPackage + "/Compliance/ros2-for-unity-adoption-manifest.json");
            var adapterManifest = JObject.Parse(manifest);
            var runtime = ((JArray)adapterManifest["supportedRuntimePackages"]!)
                .OfType<JObject>()
                .Single(item => (string)item["packageName"] == "dev.unity2foxglove.ros2forunity.runtime.lyrical.win64");
            var runtimeManifest = JObject.Parse(ReadRepoText(RuntimePackage + "/RuntimeSupport/runtime-manifest.json"));
            Check((string)runtime["runtimeId"] == (string)runtimeManifest["runtimeId"]
                  && (string)runtime["artifact"] == (string)runtimeManifest["artifactName"]
                  && (string)runtime["artifactSha256"] == (string)runtimeManifest["artifactSha256"]
                  && (long?)runtime["artifactSize"] == (long?)runtimeManifest["artifactSize"]
                  && (int?)runtime["inventoryFileCount"] == (int?)runtimeManifest["inventoryFileCount"],
                "146B-C1: adapter and runtime manifests agree on the Lyrical runtime identity");
            Check(RepoFileExists(AdapterPackage + "/Compliance/r2fu-lyrical-win64-runtime-inventory.json")
                  && RepoFileExists(AdapterPackage + "/Compliance/r2fu-lyrical-win64-runtime-notices.md"),
                "146B-C2: adapter compliance has Lyrical inventory and notices");

            // 146B-C3 and 146B-C4 migrated to RuntimePhase94To95LyricalAndRemoteGatewayContractsTests.
        }

        private static void SelectorDiscoversLyricalCandidateRuntime()
        {
            // 146B-D1..146B-D3 migrated to RuntimePhase94To95LyricalAndRemoteGatewayContractsTests.
        }

        private static void UnityProjectResolvesOnlyOneRuntime()
        {
            var manifest = ReadRepoText(UnityManifestPath);
            var lockFile = ReadRepoText(UnityLockPath);
            var manifestRuntimes = RuntimePackageKeys(manifest);
            var lockRuntimes = RuntimePackageKeys(lockFile);

            Check(manifestRuntimes.Length == 1,
                "146B-E1: Unity sample project manifest resolves exactly one R2FU runtime package");
            Check(lockRuntimes.Length == 1,
                "146B-E2: Unity sample project lock resolves exactly one R2FU runtime package");
        }

        private static void RuntimeCandidatesAreNotEmbedded()
        {
            var embeddedRoot = RepoPath("Unity2Foxglove/Packages");
            var embeddedCandidates = Directory.Exists(embeddedRoot)
                ? Directory.GetDirectories(embeddedRoot, "dev.unity2foxglove.ros2forunity.runtime.*", SearchOption.TopDirectoryOnly)
                : Array.Empty<string>();

            Check(embeddedCandidates.Length == 0,
                "146B-E4: runtime candidates are not embedded under Unity2Foxglove/Packages");
        }

        private static void ValidationRegistryWiresPhase146B()
        {
            // 146B-F1 migrated to RuntimePhase94To95LyricalAndRemoteGatewayContractsTests.
        }

        private static void Phase162RuntimePackageAdvertisesSelectableRmw()
        {
            var manifest = JObject.Parse(ReadRepoText(RuntimePackage + "/RuntimeSupport/runtime-manifest.json"));
            var inventory = JObject.Parse(ReadRepoText(RuntimePackage + "/RuntimeSupport/r2fu-lyrical-win64-runtime-inventory.json"));
            Check((string)manifest["artifactSha256"] == (string)inventory["sha256"]
                  && (long?)manifest["artifactSize"] == (long?)inventory["artifactSize"]
                  && (int?)manifest["inventoryFileCount"] == (int?)inventory["fileCount"],
                "162-A1: Lyrical manifest and inventory agree on the selected artifact");
            var adapterManifest = JObject.Parse(ReadRepoText(AdapterPackage + "/Compliance/ros2-for-unity-adoption-manifest.json"));
            var adapterRuntime = ((JArray)adapterManifest["supportedRuntimePackages"]!)
                .OfType<JObject>()
                .Single(item => (string)item["runtimeId"] == "r2fu-lyrical-win64");
            var modes = (JArray)adapterRuntime["communicationModes"]!;
            Check((string)manifest["defaultRmwImplementation"] == "rmw_fastrtps_cpp"
                  && ((JArray)manifest["supportedRmwImplementations"]!).Values<string>().Any(v => v == "rmw_zenoh_cpp")
                  && modes.Any(mode => (string)mode["displayName"] == "FastDDS (default)")
                  && modes.Any(mode => (string)mode["displayName"] == "Zenoh"),
                "162-A2: Lyrical manifest records FastDDS default and Zenoh selectable mode");

            Check((string)inventory["defaultRmwImplementation"] == "rmw_fastrtps_cpp"
                  && ((JArray)inventory["supportedRmwImplementations"]!).Values<string>().Any(v => v == "rmw_zenoh_cpp"),
                "162-A3: Lyrical inventory records refreshed hash and supported RMW implementations");
        }

        private static void Phase162PayloadIncludesZenohAndBaselineAssets()
        {
            foreach (var relative in new[]
            {
                "/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/fastdds-3.6.dll",
                "/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/rosidl_buffer_backend_registry.dll",
                "/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/rosidl_dynamic_typesupport_fastrtps.dll",
                "/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/rmw_zenoh_cpp.dll",
                "/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/zenohc.dll",
                "/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/share/rmw_zenoh_cpp/config/DEFAULT_RMW_ZENOH_SESSION_CONFIG.json5",
                "/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/share/rmw_zenoh_cpp/config/DEFAULT_RMW_ZENOH_ROUTER_CONFIG.json5",
                "/Runtime/Ros2ForUnity/StreamingAssets/Ros2ForUnity/share/rmw_zenoh_cpp/config/DEFAULT_RMW_ZENOH_SESSION_CONFIG.json5",
                "/Runtime/Ros2ForUnity/StreamingAssets/Ros2ForUnity/share/rmw_zenoh_cpp/config/DEFAULT_RMW_ZENOH_ROUTER_CONFIG.json5",
                "/Runtime/Ros2ForUnity/Plugins/rosgraph_msgs_assembly.dll",
                "/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/rosgraph_msgs__rosidl_typesupport_fastrtps_c.dll",
                "/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/rosgraph_msgs__rosidl_typesupport_fastrtps_cpp.dll",
            })
            {
                Check(RepoFileExists(RuntimePackage + relative), "162-B-file: " + relative + " exists");
            }

            Check(!RepoFileExists(HumbleRuntimePackage + "/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/rmw_zenoh_cpp.dll")
                  && !RepoFileExists(JazzyRuntimePackage + "/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/rmw_zenoh_cpp.dll"),
                "162-B1: Humble and Jazzy runtime packages remain FastDDS-only");

            foreach (var relative in new[]
            {
                "/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/share/rmw_zenoh_cpp/config/DEFAULT_RMW_ZENOH_SESSION_CONFIG.json5",
                "/Runtime/Ros2ForUnity/StreamingAssets/Ros2ForUnity/share/rmw_zenoh_cpp/config/DEFAULT_RMW_ZENOH_SESSION_CONFIG.json5",
            })
            {
                Check(ZenohSessionDefaultsMatch(ReadRepoText(RuntimePackage + relative)),
                    "162-B2: Lyrical Zenoh session config is Unity-safe by default: " + relative);
            }

            VerifyInventoriedZenohConfigHash(
                "Ros2ForUnity/Plugins/Windows/x86_64/share/rmw_zenoh_cpp/config/DEFAULT_RMW_ZENOH_SESSION_CONFIG.json5",
                "162-B3a");
            VerifyInventoriedZenohConfigHash(
                "Ros2ForUnity/Plugins/Windows/x86_64/share/rmw_zenoh_cpp/config/DEFAULT_RMW_ZENOH_ROUTER_CONFIG.json5",
                "162-B3b");
            VerifyInventoriedZenohConfigHash(
                "StreamingAssets/Ros2ForUnity/share/rmw_zenoh_cpp/config/DEFAULT_RMW_ZENOH_SESSION_CONFIG.json5",
                "162-B3c");
            VerifyInventoriedZenohConfigHash(
                "StreamingAssets/Ros2ForUnity/share/rmw_zenoh_cpp/config/DEFAULT_RMW_ZENOH_ROUTER_CONFIG.json5",
                "162-B3d");
        }

        internal static bool ZenohSessionDefaultsMatch(string text)
        {
            var config = JObject.Parse(text, new JsonLoadSettings
            {
                DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error,
            });
            return JToken.DeepEquals(config.SelectToken("listen.exit_on_failure"), new JValue(false))
                && JToken.DeepEquals(config.SelectToken("transport.link.rx.max_message_size"), new JValue(134217728))
                && JToken.DeepEquals(config.SelectToken("adminspace.enabled"), new JValue(false))
                && JToken.DeepEquals(config.SelectToken("adminspace.permissions.read"), new JValue(false));
        }
    }
}
