// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 161 validation for the R2FU Jazzy Win64 runtime refresh.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Newtonsoft.Json.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    public static partial class R2fuJazzyRuntimeRefreshValidation
    {
        private const string RuntimePackage =
            "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64";
        private const string AdapterPackage =
            "Packages/dev.unity2foxglove.ros2forunity";
        private const string JazzyScripts =
            "Scripts/ros2forunity/windows/jazzy";
        private const string UnityManifestPath =
            "Unity2Foxglove/Packages/manifest.json";
        private const string UnityLockPath =
            "Unity2Foxglove/Packages/packages-lock.json";
        private const string RegistryPath =
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs";
        private const string ProjectPath =
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj";
        private const string ExpectedSha =
            "e790298444770e66eb20a1046d1597e9cb48a1c647bde8f36154c0915fa31a10";

        private static int _passed;
        private static bool _runningFullValidation;
        private static readonly List<string> Failures = new List<string>();
        private static readonly Dictionary<string, string> FileTextCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> NativeBridgeLifecycleSourceCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 161: R2FU Jazzy Win64 Runtime Refresh ===");
            _passed = 0;
            _runningFullValidation = true;
            Failures.Clear();
            FileTextCache.Clear();
            NativeBridgeLifecycleSourceCache.Clear();

            try
            {
                RuntimePackageShapeIsPresent();
                RuntimePackageContainsJazzyDependencyFloor();
                RuntimePackageRecordsPluginImportAndManifestHealth();
                RuntimePackageRecordsInventoryDelta();
                AdapterAdoptionManifestRecordsRefreshedJazzyRuntime();
                JazzyScriptsArePinnedToHandoffArtifact();
                UnityProjectResolvesActiveRuntime();
                ValidationRegistryWiresPhase161();
                _passed += ValidateNativeBridgeLifecycleGuards("161-G");

                ThrowIfFailures();
                Console.WriteLine($"Phase 161: {_passed} checks passed.");
            }
            finally
            {
                _runningFullValidation = false;
            }
        }

        private static void RuntimePackageShapeIsPresent()
        {
            Check(RepoFileExists(RuntimePackage + "/package.json"),
                "161-A1: Jazzy runtime package.json is present");
            Check(RepoFileExists(RuntimePackage + "/RuntimeSupport/runtime-manifest.json"),
                "161-A2: Jazzy runtime manifest is present");
            Check(RepoFileExists(RuntimePackage + "/RuntimeSupport/r2fu-jazzy-win64-runtime-inventory.json"),
                "161-A3: Jazzy runtime inventory is present");
            Check(RepoFileExists(RuntimePackage + "/THIRD_PARTY_NOTICES.md"),
                "161-A4: Jazzy runtime notices are present");

            var packageJson = ReadRepoText(RuntimePackage + "/package.json");
            Check(packageJson.Contains("dev.unity2foxglove.ros2forunity.runtime.jazzy.win64", StringComparison.Ordinal)
                  && packageJson.Contains("Jazzy Win64", StringComparison.Ordinal)
                  && packageJson.Contains("\"unity2foxgloveRuntimeId\": \"r2fu-jazzy-win64\"", StringComparison.Ordinal),
                "161-A5: package metadata names and identifies the Jazzy Win64 runtime package");

            var manifest = ReadRepoText(RuntimePackage + "/RuntimeSupport/runtime-manifest.json");
            Check(manifest.Contains("\"runtimeId\": \"r2fu-jazzy-win64\"", StringComparison.Ordinal)
                  && manifest.Contains("\"rosDistro\": \"jazzy\"", StringComparison.Ordinal)
                  && manifest.Contains("\"rmwImplementation\": \"rmw_fastrtps_cpp\"", StringComparison.Ordinal)
                  && manifest.Contains("\"artifactSha256\": \"" + ExpectedSha + "\"", StringComparison.Ordinal),
                "161-A6: runtime manifest records Jazzy identity, FastRTPS RMW, and pinned artifact hash");

            var runtimeSource = ReadRepoText(RuntimePackage + "/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
            Check(runtimeSource.Contains("dev.unity2foxglove.ros2forunity.runtime.jazzy.win64", StringComparison.Ordinal)
                  && runtimeSource.Contains("SetStandaloneRmwImplementation", StringComparison.Ordinal)
                  && runtimeSource.Contains("rmw_fastrtps_cpp", StringComparison.Ordinal),
                "161-A7: ROS2ForUnity.cs has package path support and FastRTPS RMW guard");
            Check(runtimeSource.Contains("SetProcessEnvironmentVariable", StringComparison.Ordinal)
                  && runtimeSource.Contains("_wputenv_s", StringComparison.Ordinal)
                  && runtimeSource.Contains("SetStandalonePrefixPath", StringComparison.Ordinal)
                  && runtimeSource.Contains("AMENT_PREFIX_PATH", StringComparison.Ordinal)
                  && runtimeSource.Contains("SetStandaloneRmwImplementation", StringComparison.Ordinal)
                  && runtimeSource.Contains("RMW_IMPLEMENTATION", StringComparison.Ordinal)
                  && runtimeSource.IndexOf("SetStandalonePrefixPath();", StringComparison.Ordinal)
                     < runtimeSource.IndexOf("Ros2cs.Init();", StringComparison.Ordinal)
                  && runtimeSource.IndexOf("SetStandaloneRmwImplementation();", StringComparison.Ordinal)
                     < runtimeSource.IndexOf("Ros2cs.Init();", StringComparison.Ordinal)
                  && runtimeSource.IndexOf("SetEnvPathVariable();", StringComparison.Ordinal)
                     < runtimeSource.IndexOf("Ros2cs.Init();", StringComparison.Ordinal),
                "161-A7b: ROS2ForUnity.cs configures native-visible standalone environment before Ros2cs.Init");

            var asmdef = ReadRepoText(RuntimePackage + "/Runtime/Ros2ForUnity/Scripts/Unity2Foxglove.Ros2ForUnity.Runtime.JazzyWin64.asmdef");
            Check(asmdef.Contains("\"Unity2Foxglove.Ros2ForUnity.Runtime\"", StringComparison.Ordinal)
                  && asmdef.Contains("\"WindowsStandalone64\"", StringComparison.Ordinal)
                  && Regex.IsMatch(
                      asmdef,
                      "\"defineConstraints\"\\s*:\\s*\\[\\s*\"UNITY_EDITOR_WIN \\|\\| UNITY_STANDALONE_WIN\"\\s*\\]")
                  && !asmdef.Contains("UNITY2FOXGLOVE_ROS2_FOR_UNITY", StringComparison.Ordinal),
                "161-A8: Jazzy runtime asmdef is Windows runtime scoped by a platform-only define constraint");
        }

        private static void RuntimePackageContainsJazzyDependencyFloor()
        {
            foreach (var assembly in new[]
            {
                "builtin_interfaces_assembly.dll",
                "std_msgs_assembly.dll",
                "sensor_msgs_assembly.dll",
                "tf2_msgs_assembly.dll",
                "rosgraph_msgs_assembly.dll",
            })
            {
                Check(RepoFileExists(RuntimePackage + "/Runtime/Ros2ForUnity/Plugins/" + assembly),
                    "161-B-baseline-managed: " + assembly + " exists");
            }

            foreach (var family in new[]
            {
                "actionlib_msgs",
                "statistics_msgs",
                "stereo_msgs",
                "type_description_interfaces",
            })
            {
                Check(RepoFileExists(RuntimePackage + "/Runtime/Ros2ForUnity/Plugins/" + family + "_assembly.dll"),
                    "161-B-handoff-managed: " + family + " managed assembly exists");
            }

            foreach (var dll in new[]
            {
                "tf2.dll",
                "tf2_ros.dll",
                "static_transform_broadcaster_node.dll",
                "rosgraph_msgs__rosidl_typesupport_fastrtps_c.dll",
                "rosgraph_msgs__rosidl_typesupport_fastrtps_cpp.dll",
                "rosidl_dynamic_typesupport_fastrtps.dll",
                "stereo_msgs__rosidl_typesupport_fastrtps_c.dll",
                "actionlib_msgs__rosidl_typesupport_fastrtps_c.dll",
            })
            {
                Check(NativeDllExists(dll), "161-B-native: " + dll + " exists");
            }

            Check(!NativeDllExists("rmw_zenoh_cpp.dll"),
                "161-B-zenoh: Jazzy runtime remains FastRTPS-only");
        }

        private static void RuntimePackageRecordsPluginImportAndManifestHealth()
        {
            foreach (var dll in new[]
            {
                "ros2cs_native.dll",
                "libcrypto-3-x64.dll",
                "libssl-3-x64.dll",
            })
            {
                var meta = ReadRepoText(RuntimePackage + "/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/" + dll + ".meta");
                Check(meta.Contains("PluginImporter:", StringComparison.Ordinal)
                      && meta.Contains("CPU: x86_64", StringComparison.Ordinal)
                      && meta.Contains("OS: Windows", StringComparison.Ordinal)
                      && meta.Contains("Standalone: Windows", StringComparison.Ordinal),
                    "161-B-plugin-meta: " + dll + ".meta imports as Windows x86_64 native plugin");
            }

            const string pluginDirectory = RuntimePackage + "/Runtime/Ros2ForUnity/Plugins/";
            var inventory = JObject.Parse(ReadRepoText(AdapterPackage + "/Compliance/r2fu-jazzy-win64-runtime-inventory.json"));
            var rows = inventory["files"].ToDictionary(row => (string)row["path"], row => (string)row["sha256"], StringComparer.Ordinal);
            foreach (var name in new[] { "libcrypto-3-x64.dll", "libssl-3-x64.dll" })
            {
                var relative = "Windows/x86_64/" + name;
                using var library = File.OpenRead(RepoPath(pluginDirectory + relative));
                var hash = Convert.ToHexString(SHA256.HashData(library));
                Check(rows.TryGetValue("Ros2ForUnity/Plugins/" + relative, out var expected)
                      && string.Equals(hash, expected, StringComparison.OrdinalIgnoreCase),
                    "161-B-openssl-hash: installed " + name + " matches the artifact inventory");
            }

            foreach (var metadataPath in new[]
            {
                RuntimePackage + "/Runtime/Ros2ForUnity/Plugins/metadata_ros2cs.xml",
                RuntimePackage + "/Runtime/Ros2ForUnity/Plugins/Windows/x86_64/metadata_ros2cs.xml",
            })
            {
                var plugins = XDocument.Load(RepoPath(metadataPath)).Root.Element("plugins");
                var files = plugins.Elements("file").Select(file => file.Value).ToArray();
                var unique = files.ToHashSet(StringComparer.Ordinal);
                Check((int)plugins.Attribute("runtime_file_count") == files.Length
                      && files.Length == unique.Count
                      && files.All(file => rows.ContainsKey("Ros2ForUnity/Plugins/" + file)
                                           && File.Exists(RepoPath(pluginDirectory + file))),
                    "161-B-manifest-count: " + metadataPath + " records the current plugin file count");
                Check(unique.Contains("Windows/x86_64/rosidl_dynamic_typesupport_fastrtps.dll"),
                    "161-B-manifest-dynamic-typesupport: " + metadataPath + " includes FastRTPS dynamic type support");
                Check(unique.Contains("Windows/x86_64/libcrypto-3-x64.dll")
                      && unique.Contains("Windows/x86_64/libssl-3-x64.dll"),
                    "161-B-manifest-openssl-files: " + metadataPath + " records the OpenSSL DLL payload");
            }
        }

        private static void RuntimePackageRecordsInventoryDelta()
        {
            var manifest = ReadRepoText(RuntimePackage + "/RuntimeSupport/runtime-manifest.json");
            var inventory = ReadRepoText(RuntimePackage + "/RuntimeSupport/r2fu-jazzy-win64-runtime-inventory.json");

            foreach (var token in new[]
            {
                "\"handoffInventoryDelta\"",
                "\"addedDlls\"",
                "\"excludedTestTypesupportDlls\"",
                "\"assetCriticalBaseline\"",
                "Ros2ForUnity/Plugins/Windows/x86_64/tf2.dll",
                "Ros2ForUnity/Plugins/Windows/x86_64/tf2_ros.dll",
                "Ros2ForUnity/Plugins/Windows/x86_64/static_transform_broadcaster_node.dll",
                "Ros2ForUnity/Plugins/actionlib_msgs_assembly.dll",
                "Ros2ForUnity/Plugins/stereo_msgs_assembly.dll",
                "Ros2ForUnity/Plugins/rosgraph_msgs_assembly.dll",
            })
            {
                Check(manifest.Contains(token, StringComparison.Ordinal),
                    "161-C-manifest-token: " + token + " is recorded");
            }

            foreach (var stalePath in new[]
            {
                "test_msgs_complex_nested_key__rosidl_typesupport_c_native.dll",
                "test_msgs_keyed_long__rosidl_typesupport_c_native.dll",
                "test_msgs_keyed_string__rosidl_typesupport_c_native.dll",
                "test_msgs_non_keyed_with_nested_key__rosidl_typesupport_c_native.dll",
            })
            {
                Check(manifest.Contains(stalePath, StringComparison.Ordinal),
                    "161-C-excluded-test: " + stalePath + " is named in the excluded test-only set");
                Check(!inventory.Contains(stalePath, StringComparison.Ordinal),
                    "161-C-absent-test: " + stalePath + " is not present in current Jazzy inventory");
            }
        }

        private static void JazzyScriptsArePinnedToHandoffArtifact()
        {
            var sync = ReadRepoText(JazzyScripts + "/sync_r2fu_artifact_to_unity2foxglove.py");
            Check(sync.Contains("EXPECTED_ARTIFACT_SHA256", StringComparison.Ordinal)
                  && sync.Contains(ExpectedSha, StringComparison.Ordinal)
                  && sync.Contains("r2fu-runtime-artifacts", StringComparison.Ordinal),
                "161-D1: Jazzy sync script fail-closes on the pinned artifact under r2fu-runtime-artifacts");

            var build = ReadRepoText(JazzyScripts + "/build_r2fu_runtime_package.py");
            Check(build.Contains("EXPECTED_ARTIFACT_SHA256", StringComparison.Ordinal)
                  && build.Contains(ExpectedSha, StringComparison.Ordinal)
                  && build.Contains("PHASE161_ADDED_DLLS", StringComparison.Ordinal)
                  && build.Contains("V083_EXCLUDED_TEST_TYPESUPPORT_DLLS", StringComparison.Ordinal)
                  && build.Contains("PHASE161_ASSET_CRITICAL_BASELINE", StringComparison.Ordinal)
                  && build.Contains("patch_standalone_environment_bootstrap", StringComparison.Ordinal)
                  && build.Contains("AMENT_PREFIX_PATH", StringComparison.Ordinal)
                  && build.Contains("_wputenv_s", StringComparison.Ordinal),
                "161-D2: Jazzy builder pins the artifact and records named inventory delta/env bootstrap sets");

            var validator = ReadRepoText(JazzyScripts + "/validate_r2fu_runtime_package.py");
            Check(validator.Contains(ExpectedSha, StringComparison.Ordinal)
                  && validator.Contains("Phase161 added DLL paths are present", StringComparison.Ordinal)
                  && validator.Contains("v0.8.3 test-only typesupport DLL paths are absent", StringComparison.Ordinal)
                  && validator.Contains("Phase161 asset-critical baseline paths are present", StringComparison.Ordinal),
                "161-D3: Jazzy validator enforces Phase161 delta and baseline rules");

            var inspect = ReadRepoText(JazzyScripts + "/inspect_r2fu_runtime_artifact.py");
            Check(inspect.Contains("r2fu-runtime-artifacts", StringComparison.Ordinal)
                  && inspect.Contains("Ros2ForUnity_jazzy_standalone_windows_x86_64.zip", StringComparison.Ordinal),
                "161-D4: Jazzy artifact inspection defaults to the repo-local runtime artifact entrypoint");
        }

        private static void AdapterAdoptionManifestRecordsRefreshedJazzyRuntime()
        {
            var manifest = ReadRepoText(AdapterPackage + "/Compliance/ros2-for-unity-adoption-manifest.json");
            var adoption = JObject.Parse(manifest);
            var runtimeManifest = JObject.Parse(ReadRepoText(RuntimePackage + "/RuntimeSupport/runtime-manifest.json"));
            var expectedArtifactSize = (long)runtimeManifest["artifactSize"];
            var expectedInventoryFileCount = (int)runtimeManifest["inventoryFileCount"];
            var currentRuntime = adoption["currentRecommendedRuntime"] as JObject;
            var recordedRuntimes = adoption["supportedRuntimePackages"]
                .OfType<JObject>()
                .Where(runtime => string.Equals((string)runtime["packageName"],
                    "dev.unity2foxglove.ros2forunity.runtime.jazzy.win64", StringComparison.Ordinal))
                .ToArray();

            Check(manifest.Contains(ExpectedSha, StringComparison.Ordinal)
                  && !manifest.Contains("709c7c5ecb693402ab0d3dbb3ec0268e1b7a6db0e18cb694e922278e10cbcb7a", StringComparison.Ordinal),
                "161-C-adoption-sha: adapter adoption manifest records the refreshed Jazzy artifact hash");
            Check(currentRuntime != null
                  && (long)currentRuntime["artifactSize"] == expectedArtifactSize
                  && (int)currentRuntime["inventoryFileCount"] == expectedInventoryFileCount
                  && recordedRuntimes.Length == 1
                  && (long)recordedRuntimes[0]["artifactSize"] == expectedArtifactSize
                  && (int)recordedRuntimes[0]["inventoryFileCount"] == expectedInventoryFileCount,
                "161-C-adoption-inventory: adapter adoption manifest records refreshed Jazzy size and file count");
            Check(Regex.Matches(
                    manifest,
                    "\"packageName\": \"dev\\.unity2foxglove\\.ros2forunity\\.runtime\\.jazzy\\.win64\"").Count == 2,
                "161-C-adoption-package: current and supported runtime entries both name the Jazzy package");
            Check(manifest.Contains("rosgraph_msgs_assembly.dll", StringComparison.Ordinal)
                  && manifest.Contains("rosgraph_msgs__rosidl_typesupport_fastrtps_c.dll", StringComparison.Ordinal)
                  && manifest.Contains("rosgraph_msgs__rosidl_typesupport_fastrtps_cpp.dll", StringComparison.Ordinal),
                "161-C-adoption-baseline: adapter adoption manifest preserves rosgraph asset-critical files");
        }

        private static void UnityProjectResolvesActiveRuntime()
        {
            var manifest = ReadRepoText(UnityManifestPath);
            var lockFile = ReadRepoText(UnityLockPath);
            var manifestRuntimes = RuntimePackageKeys(manifest);
            var lockRuntimes = RuntimePackageKeys(lockFile);

            Check(manifestRuntimes.Length == 1,
                "161-E1: Unity sample project manifest resolves exactly one R2FU runtime package");
            Check(lockRuntimes.Length == 1 && manifestRuntimes.Length == 1 && lockRuntimes[0] == manifestRuntimes[0],
                "161-E2: Unity sample project lock resolves the same single R2FU runtime package");
            if (manifestRuntimes.Length != 1)
                return;

            var activeRuntimePackage = manifestRuntimes[0];
            var lockRoot = JObject.Parse(lockFile);
            var activeLockEntry = lockRoot["dependencies"]?[activeRuntimePackage] as JObject;
            var expectedVersion = "file:../../Packages/" + activeRuntimePackage;
            Check(manifest.Contains(expectedVersion, StringComparison.Ordinal)
                  && activeLockEntry != null
                  && string.Equals((string)activeLockEntry["version"], expectedVersion, StringComparison.Ordinal)
                  && string.Equals((string)activeLockEntry["source"], "local", StringComparison.Ordinal),
                "161-E3: active runtime manifest and lock entry resolve the repository Packages candidate");

            var activeRuntimeManifest = ReadRepoText("Packages/" + activeRuntimePackage + "/RuntimeSupport/runtime-manifest.json");
            Check(RuntimeId(activeRuntimeManifest) == ExpectedRuntimeId(activeRuntimePackage),
                "161-E4: active runtime package identity matches its runtime manifest");
        }

        private static void ValidationRegistryWiresPhase161()
        {
            var registry = ReadRepoText(RegistryPath);
            var project = ReadRepoText(ProjectPath);

            Check(registry.Contains("Ci(\"--phase161\", \"Phase 161: validation for the R2FU Jazzy Win64 runtime refresh\", R2fuJazzyRuntimeRefreshValidation.Validate", StringComparison.Ordinal),
                "161-F1: validation registry wires --phase161");
            Check(project.Contains("R2fuJazzyRuntimeRefreshValidation.cs", StringComparison.Ordinal),
                "161-F2: runtime validation project compiles the 161 validation");
        }

        public static int ValidateNativeBridgeLifecycleGuards(string labelPrefix)
        {
            var passed = 0;
            NativeBridgeLifecycleSourceCache.Clear();

            foreach (var bridge in new[]
            {
                "Ros2ForUnityTransformNativeBridge.cs",
                "Ros2ForUnityPackedPointCloudBridge.cs",
                "Ros2ForUnityImuNativeBridge.cs",
                "Ros2ForUnityCameraNativeBridge.cs",
            })
            {
                var relativePath = AdapterPackage + "/Runtime/Native/" + bridge;
                var path = RepoPath(relativePath);
                CheckLifecycle(File.Exists(path), labelPrefix + "-file: " + relativePath + " exists");
                var source = ReadLifecycleSource(path);
                var sharedGatePath = RepoPath(AdapterPackage + "/Runtime/Native/Ros2ForUnityNativeBridgeLifecycleGate.cs");
                CheckLifecycle(File.Exists(sharedGatePath),
                    labelPrefix + "-shared-gate-file: shared native bridge lifecycle gate exists");
                var lifecycleSource = ReadLifecycleSource(sharedGatePath);

                CheckLifecycle(lifecycleSource.Contains("using UnityEngine.SceneManagement;", StringComparison.Ordinal)
                      && lifecycleSource.Contains("Ros2ForUnityNativeBridgeLifecycleGate", StringComparison.Ordinal)
                      && lifecycleSource.Contains("Temp/__Backupscenes", StringComparison.Ordinal)
                      && lifecycleSource.Contains("scene.name", StringComparison.Ordinal)
                      && lifecycleSource.Contains("EndsWith(\".backup\"", StringComparison.Ordinal),
                    labelPrefix + "-backup-scene: " + bridge + " treats Unity backup scenes as R2FU shutdown windows");
                CheckLifecycle(lifecycleSource.Contains("anyBackupSceneLoaded", StringComparison.Ordinal)
                      && lifecycleSource.Contains("SceneManager.sceneCount", StringComparison.Ordinal)
                      && lifecycleSource.Contains("SceneManager.GetSceneAt", StringComparison.Ordinal),
                    labelPrefix + "-loaded-backup-scene: " + bridge + " blocks ROS2 prewarm while any Unity backup scene is loaded");
                CheckLifecycle(source.Contains("gameObject.scene", StringComparison.Ordinal)
                      && source.Contains("Ros2ForUnityNativeBridgeLifecycleGate.IsShuttingDownForBridge(gameObject.scene)", StringComparison.Ordinal)
                      && lifecycleSource.Contains("IsBridgeSceneUnsafe", StringComparison.Ordinal),
                    labelPrefix + "-owner-backup-scene: " + bridge + " blocks ROS2 prewarm when the bridge object lives in Unity backup scenes");
                CheckLifecycle(source.Contains("Ros2ForUnityNativeBridgeLifecycleGate.CanInitializeNativeRuntimeForBridge(gameObject.scene)", StringComparison.Ordinal)
                      && lifecycleSource.Contains("CanInitializeNativeRuntimeForBridge", StringComparison.Ordinal)
                      && lifecycleSource.Contains("RefreshSceneState();", StringComparison.Ordinal),
                    labelPrefix + "-cold-init-refresh-gate: " + bridge + " refreshes backup-scene state immediately before native ROS2 initialization");
                CheckLifecycle(source.Contains("RuntimeInitializeLoadType.SubsystemRegistration", StringComparison.Ordinal)
                      && source.Contains("RuntimeInitializeLoadType.AfterSceneLoad", StringComparison.Ordinal)
                      && source.Contains("Ros2ForUnityNativeBridgeLifecycleGate.CanBootstrapBridge", StringComparison.Ordinal),
                    labelPrefix + "-after-scene-load-gate: " + bridge + " blocks ROS2 prewarm during Unity Play Mode backup/restore transitions");
                CheckLifecycle(lifecycleSource.Contains("IsStableUserScene", StringComparison.Ordinal)
                      && lifecycleSource.Contains("StartsWith(\"Assets/\"", StringComparison.Ordinal)
                      && lifecycleSource.Contains("StartsWith(\"Packages/\"", StringComparison.Ordinal)
                      && lifecycleSource.Contains("IsStablePlayModeScene", StringComparison.Ordinal),
                    labelPrefix + "-stable-user-scene-gate: " + bridge + " prewarms ROS2 only from stable project scenes");
                CheckLifecycle(lifecycleSource.Contains("EditorApplication.playModeStateChanged", StringComparison.Ordinal)
                      && lifecycleSource.Contains("PlayModeStateChange.EnteredPlayMode", StringComparison.Ordinal)
                      && lifecycleSource.Contains("PlayModeStateChange.ExitingPlayMode", StringComparison.Ordinal)
                      && lifecycleSource.Contains("PlayModeStateChange.EnteredEditMode", StringComparison.Ordinal)
                      && lifecycleSource.Contains("EditorApplication.quitting", StringComparison.Ordinal)
                      && lifecycleSource.Contains("AssemblyReloadEvents.beforeAssemblyReload", StringComparison.Ordinal)
                      && lifecycleSource.Contains("CompilationPipeline.compilationStarted", StringComparison.Ordinal)
                      && lifecycleSource.Contains("EditorApplication.update", StringComparison.Ordinal),
                    labelPrefix + "-editor-play-mode-gate: " + bridge + " blocks ROS2 prewarm until Unity reports stable Play Mode and no editor update/quitting transition");
                var bootstrapBody = MethodBody(source, "private static void Bootstrap()");
                var sharedBootstrapGate = bootstrapBody.Contains("if (!Ros2ForUnityNativeBridgeLifecycleGate.CanBootstrapBridge)", StringComparison.Ordinal)
                    && bootstrapBody.IndexOf("if (!Ros2ForUnityNativeBridgeLifecycleGate.CanBootstrapBridge)", StringComparison.Ordinal)
                       < bootstrapBody.IndexOf("FindFirstObjectByType", StringComparison.Ordinal);
                CheckLifecycle(sharedBootstrapGate
                      && bootstrapBody.Contains("return;", StringComparison.Ordinal),
                    labelPrefix + "-bootstrap-backup-gate: " + bridge + " does not bootstrap native bridges from Unity backup scenes");
                CheckLifecycle(BridgeUpdatePrewarmsRos2FromGuardedPlayMode(source),
                    labelPrefix + "-update-prewarm: " + bridge + " first-initializes ROS2 only from guarded bridge Update");
                CheckLifecycle(BridgeCallbackGetterUsesReadyRuntimeOnly(source),
                    labelPrefix + "-no-callback-lazy-init: " + bridge + " data callbacks never first-initialize ROS2");
            }

            if (!_runningFullValidation)
                ThrowIfFailures();

            return passed;

            void CheckLifecycle(bool condition, string message)
            {
                if (!condition)
                {
                    Failures.Add(message);
                    Console.WriteLine("[FAIL] " + message);
                    return;
                }

                passed++;
                Console.WriteLine("[PASS] " + message);
            }
        }
    }
}
