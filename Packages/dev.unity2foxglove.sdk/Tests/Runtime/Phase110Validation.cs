// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 110 ROS2 For Unity external adapter sample validation.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase110Validation.
    /// </summary>
    public static partial class Phase110Validation
    {
        private const string Define = "UNITY2FOXGLOVE_ROS2_FOR_UNITY";
        private const string OptionalPackage = "Packages/dev.unity2foxglove.ros2forunity";
        private const string RuntimePackage = "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64";
        private const string OptionalRuntime = OptionalPackage + "/Runtime";
        private const string OptionalRuntimeNative = OptionalRuntime + "/Native";
        private const string SampleName = "ROS2 For Unity External Adapter";
        private const string SamplePath = OptionalPackage + "/Samples~/ROS2 For Unity External Adapter";
        private const string FactoryPath = SamplePath + "/Phase110Ros2ForUnityContextFactory.cs";
        private const string ContextPath = SamplePath + "/Phase110Ros2ForUnityContext.cs";
        private const string SmokePath = SamplePath + "/Phase110Ros2ForUnityStringSmoke.cs";
        private const string DefineInstallerPath = OptionalPackage + "/Editor/Ros2ForUnityRuntimeDefineInstaller.cs";
        private const string SampleReadmePath = SamplePath + "/README.md";
        private const string StringSmokeBatchPath =
            "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase110StringSmokeBatchAcceptance.cs";
        private const string StringSmokeRos2ScriptPath =
            "Scripts/smoke/ros2/phase110_string_smoke_acceptance.py";
        private const string RuntimePackageName = "dev.unity2foxglove.ros2forunity.runtime.jazzy.win64";
        private const string OutTopic = "/unity2foxglove/ros2forunity/string/out";
        private const string InTopic = "/unity2foxglove/ros2forunity/string/in";
        private static readonly string[] OptionalRuntimeForbiddenTokenList =
        {
            "UnityEngine",
            "GameObject",
            "using ROS2;",
            "namespace ROS2",
            "ROS2UnityComponent",
            "ROS2Node",
            "IPublisher<",
            "ISubscription<",
            "std_msgs",
            "ros2cs"
        };
        private static readonly string[] CoreProductionForbiddenTokenList =
        {
            "using ROS2;",
            "ROS2UnityComponent",
            "ROS2Node",
            "std_msgs.msg",
            "Ros2ForUnity"
        };
        private static readonly string[] R2fuReferenceTokens =
        {
            "using ROS2;",
            "ROS2UnityComponent",
            "ROS2Node",
            "IPublisher<",
            "ISubscription<",
            "std_msgs"
        };

        private static int _passed;
        private static string _repoRoot;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 110: ROS2 For Unity External Productization Gate ===");
            _passed = 0;

            VerifyPackageMetadata();
            VerifySampleFiles();
            VerifySampleAdapter();
            VerifyFacadeBoundary();
            VerifyPackageBoundaries();
            VerifyComplianceManifest();
            VerifyDocs();
            VerifyTrackedAssetBoundary();
            VerifyStringSmokeBatchAcceptance();
            VerifyStringSmokeRos2AcceptanceScript();
            VerifyValidationWiring();

            Console.WriteLine($"Phase 110: {_passed} checks passed.");
        }

        private static void VerifyPackageMetadata()
        {
            using var document = JsonDocument.Parse(ReadRepoText(OptionalPackage + "/package.json"));
            var root = document.RootElement;
            Check(root.TryGetProperty("samples", out var samples) && samples.ValueKind == JsonValueKind.Array,
                "110-B1: optional package declares package samples");

            JsonElement? sample = null;
            foreach (var entry in samples.EnumerateArray())
            {
                if (entry.TryGetProperty("displayName", out var displayName)
                    && displayName.GetString() == SampleName)
                {
                    sample = entry;
                    break;
                }
            }

            Check(sample.HasValue, "110-B2: optional package sample entry exists for ROS2 For Unity External Adapter");
            var value = sample.Value;
            Check(value.TryGetProperty("path", out var path)
                  && path.GetString() == "Samples~/ROS2 For Unity External Adapter",
                "110-B3: optional package sample entry points at the external adapter sample");
            Check(value.TryGetProperty("description", out var description)
                  && (description.GetString() ?? string.Empty).Contains("ROS2 For Unity runtime package or external runtime", StringComparison.Ordinal),
                "110-B4: optional package sample description names the runtime package or external R2FU boundary");
        }

        private static void VerifySampleFiles()
        {
            foreach (var path in new[] { SampleReadmePath, FactoryPath, ContextPath, SmokePath, DefineInstallerPath })
                Check(RepoFileExists(path), "110-C1: sample file exists: " + path);
        }

        private static void VerifySampleAdapter()
        {
            var factory = ReadRepoText(FactoryPath);
            var context = ReadRepoText(ContextPath);
            var smoke = ReadRepoText(SmokePath);
            var combined = factory + "\n" + context + "\n" + smoke;

            var factoryGuarded = AllR2fuReferencesAreGuarded(factory, out var factoryGuardError);
            var contextGuarded = AllR2fuReferencesAreGuarded(context, out var contextGuardError);
            var smokeGuarded = AllR2fuReferencesAreGuarded(smoke, out var smokeGuardError);
            Check(factoryGuarded && contextGuarded && smokeGuarded,
                "110-D2: sample R2FU references stay inside compile guard"
                + FirstGuardError(factoryGuardError, contextGuardError, smokeGuardError));
            Check(!combined.Contains("SpinOnce", StringComparison.Ordinal)
                  && !combined.Contains("QualityOfServiceProfile", StringComparison.Ordinal),
                "110-D6: sample adapter does not manually spin or construct QoS");

            var defineInstaller = ReadRepoText(DefineInstallerPath);
            var runtimeSelection = ReadRepoText(OptionalPackage + "/Editor/Ros2ForUnityRuntimeSelection.cs");
            Check(!runtimeSelection.Contains(RuntimePackageName, StringComparison.Ordinal)
                  && !defineInstaller.Contains("RuntimeCompileSymbols", StringComparison.Ordinal)
                  && !defineInstaller.Contains("using ROS2;", StringComparison.Ordinal)
                  && !defineInstaller.Contains("ROS2UnityComponent", StringComparison.Ordinal),
                "110-D12: adapter keeps define installer free of hardcoded runtime symbols and ROS2 references");
        }

        private static void VerifyFacadeBoundary()
        {
            var factory = ReadRepoText(OptionalRuntime + "/Unity2FoxgloveRos2ContextFactory.cs");
            Check(!factory.Contains("GameObject", StringComparison.Ordinal)
                  && !factory.Contains("UnityEngine", StringComparison.Ordinal),
                "110-E1: optional Runtime factory remains host-agnostic and unavailable by default");

            var offenders = TextFiles(OptionalRuntime)
                .SelectMany(path =>
                {
                    var text = File.ReadAllText(path);
                    return OptionalRuntimeForbiddenTokenList
                        .Where(token =>
                            text.Contains(token, StringComparison.Ordinal)
                            && !IsAllowedRuntimeToken(
                                path,
                                token,
                                text))
                        .Select(token => Rel(path) + " -> " + token);
                })
                .ToList();

            Check(offenders.Count == 0,
                "110-E2: optional Runtime isolates Provider-owned Unity serialization and upstream ROS2 references"
                + (offenders.Count == 0 ? string.Empty : " (" + string.Join(", ", offenders) + ")"));
        }

        private static void VerifyPackageBoundaries()
        {
            var coreProductionFiles = new[]
            {
                "Packages/dev.unity2foxglove.sdk/Runtime",
                "Packages/dev.unity2foxglove.sdk/Editor",
                "Packages/dev.unity2foxglove.sdk/Samples~",
                "Packages/dev.unity2foxglove.sdk/package.json"
            };

            var coreHits = coreProductionFiles
                .SelectMany(ExistingTextFilesOrSingleFile)
                .SelectMany(path =>
                {
                    var text = File.ReadAllText(path);
                    var forbidden = Path.GetExtension(path).Equals(".cs", StringComparison.OrdinalIgnoreCase)
                        ? PhaseRos2ForUnityValidationHelpers.FindHardR2fuCSharpIdentifiers(text, CoreProductionForbiddenTokenList)
                        : CoreProductionForbiddenTokenList.Where(token => text.Contains(token, StringComparison.Ordinal));
                    return forbidden
                        .Select(token => Rel(path) + " -> " + token);
                })
                .ToList();

            Check(coreHits.Count == 0,
                "110-F1: core SDK production surface has no hard R2FU dependency"
                + (coreHits.Count == 0 ? string.Empty : " (" + string.Join(", ", coreHits) + ")"));
        }

        private static void VerifyComplianceManifest()
        {
            using var document = JsonDocument.Parse(ReadRepoText(OptionalPackage + "/Compliance/ros2-for-unity-adoption-manifest.json"));
            var root = document.RootElement;
            Check(root.TryGetProperty("bundleStatus", out var bundleStatus)
                  && bundleStatus.GetString() == "not_bundled",
                "110-G1: manifest keeps bundleStatus not_bundled");
            Check(root.TryGetProperty("adapterStatus", out var adapterStatus)
                  && adapterStatus.GetString() == "external_assets_sample",
                "110-G2: manifest records external asset sample adapter status");
            Check(root.TryGetProperty("distributionPolicy", out var distributionPolicy)
                  && distributionPolicy.GetString() == "runtime_artifacts_live_in_separate_runtime_packages",
                "110-G3: manifest records runtime-package distribution policy");
            Check(root.TryGetProperty("currentRecommendedRuntime", out var currentRuntime)
                  && currentRuntime.TryGetProperty("packageName", out var packageName)
                  && packageName.GetString() == "dev.unity2foxglove.ros2forunity.runtime.jazzy.win64"
                  && currentRuntime.TryGetProperty("rosDistro", out var rosDistro)
                  && rosDistro.GetString() == "jazzy"
                  && currentRuntime.TryGetProperty("distributionLevel", out var distributionLevel)
                  && distributionLevel.GetString() == "BundleCandidate",
                "110-G4: manifest records Jazzy runtime package candidate");
            Check(root.TryGetProperty("packageComposition", out var composition)
                  && composition.TryGetProperty("adapterAlone", out _)
                  && composition.TryGetProperty("runtimeAlone", out _)
                  && composition.TryGetProperty("adapterPlusRuntime", out _),
                "110-G5: manifest records standalone and combined package composition");
        }

        private static void VerifyDocs()
        {
            var readme = ReadRepoText(OptionalPackage + "/README.md");
            var sampleReadme = ReadRepoText(SampleReadmePath);
            var combined = readme + "\n" + sampleReadme;

            Check(readme.Contains("external ROS2 For Unity", StringComparison.OrdinalIgnoreCase)
                  && readme.Contains("ROS2 For Unity External Adapter", StringComparison.Ordinal)
                  && readme.Contains("not_bundled", StringComparison.Ordinal),
                "110-H1: optional README documents external-R2FU productization status");
            Check(sampleReadme.Contains(RuntimePackageName, StringComparison.Ordinal)
                  && sampleReadme.Contains("UNITY2FOXGLOVE_ROS2_FOR_UNITY", StringComparison.Ordinal)
                  && sampleReadme.Contains("Windows ROS2 Jazzy", StringComparison.Ordinal)
                  && sampleReadme.Contains("topic echo --once " + OutTopic, StringComparison.Ordinal)
                  && sampleReadme.Contains("topic pub --once " + InTopic, StringComparison.Ordinal),
                "110-H2: sample README gives concrete setup and live smoke commands");
            Check(combined.Contains("Windows Firewall", StringComparison.Ordinal)
                  && combined.Contains("WSL2", StringComparison.Ordinal),
                "110-H3: docs explain Windows Firewall root cause, not WSL2 NAT");
            Check(combined.Contains("standard ROS2 visualization", StringComparison.OrdinalIgnoreCase)
                  && combined.Contains("external R2FU path is stable", StringComparison.Ordinal),
                "110-H4: docs defer standard ROS2 visualization mapping");
        }

        private static void VerifyTrackedAssetBoundary()
        {
            var forbiddenTracked = PhaseRos2ForUnityValidationHelpers.GitLsFiles(RepoRoot())
                .Where(path => !IsAllowedRuntimePackageFile(path))
                .Where(path => path.Contains("/Assets/Ros2ForUnity/", StringComparison.Ordinal)
                               || path.StartsWith("Unity2Foxglove/Assets/Ros2ForUnity", StringComparison.Ordinal)
                               || IsForbiddenR2fuArtifact(path)
                               || IsOptionalPackageRuntimeBinary(path))
                .ToList();

            Check(forbiddenTracked.Count == 0,
                "110-I1: tracked files contain no R2FU assets, raw artifacts, or adapter runtime binaries outside runtime packages"
                + (forbiddenTracked.Count == 0 ? string.Empty : " (" + string.Join(", ", forbiddenTracked) + ")"));
        }

        private static string RepoRoot()
        {
            if (_repoRoot != null)
                return _repoRoot;
            var root = Phase16Validation.FindRepoRoot();
            if (string.IsNullOrEmpty(root))
                throw new DirectoryNotFoundException("Could not find repository root for Phase110 validation.");
            _repoRoot = root;
            return _repoRoot;
        }
}
}
