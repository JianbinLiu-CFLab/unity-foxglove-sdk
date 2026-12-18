// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Executable MSBuild evaluation contract tests for the Runtime test compile surface.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class RuntimeTestSurfaceMsBuildContractTests
    {
        private const string RuntimeProjectRelativePath =
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj";
        private const string R2fuRuntimePrefix =
            "Packages/dev.unity2foxglove.ros2forunity/Runtime/";
        private const string R2fuNativePrefix =
            "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/";
        private const string R2fuNativeFoxRunPrefix =
            "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/";
        private const string AdapterAllowedNativeRoutePath =
            "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/FoxRunRos2Route.cs";
        private const string JazzyPluginsPrefix =
            "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Plugins/";
        private const int MsBuildEvaluationTimeoutMilliseconds = 60_000;

        private static readonly string[] JazzyReferenceNames =
        {
            "ros2cs_common",
            "ros2cs_core",
            "builtin_interfaces_assembly",
            "std_msgs_assembly",
            "geometry_msgs_assembly",
            "sensor_msgs_assembly"
        };

        private static readonly string[] NativeAllowlistedNonFoxRunPaths =
        {
            "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityCompressedImageInboundBridge.cs",
            "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityImuInboundBridge.cs",
            "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityInboundTimestamp.cs",
            "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityNativeBridgeLifecycleGate.cs",
            "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityNativeBridgeRecovery.cs",
            "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityNativeRuntimeIdentity.cs",
            "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityPointCloud2InboundBridge.cs"
        };

        [Fact]
        public void DefaultLaneExcludesOptionalR2fuRuntimeSourcesAndJazzyReferences()
        {
            var evaluation = EvaluateRuntimeProjectSurface();

            Assert.Equal("false", evaluation.IncludeAdapter);
            Assert.Equal("false", evaluation.IncludeNative);
            Assert.DoesNotContain("UNITY2FOXGLOVE_ROS2_FOR_UNITY", evaluation.DefineConstants);
            Assert.DoesNotContain("UNITY2FOXGLOVE_R2FU_VALIDATION", evaluation.DefineConstants);

            Assert.Contains(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase108Validation.cs",
                evaluation.CompilePaths);
            Assert.Contains(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase134_32Validation.cs",
                evaluation.CompilePaths);

            var r2fuSources = evaluation.CompilePaths
                .Where(path => path.StartsWith(R2fuRuntimePrefix, StringComparison.Ordinal))
                .ToList();
            Assert.Empty(r2fuSources);

            foreach (var referenceName in JazzyReferenceNames)
                Assert.False(evaluation.ReferenceHintPaths.ContainsKey(referenceName));
        }

        [Fact]
        public void AdapterLaneCompilesFacadeAndExcludesUnallowedNativeSources()
        {
            var evaluation = EvaluateRuntimeProjectSurface("-p:IncludeRos2ForUnityAdapter=true");

            Assert.Equal("true", evaluation.IncludeAdapter);
            Assert.Equal("false", evaluation.IncludeNative);
            Assert.Contains("UNITY2FOXGLOVE_R2FU_VALIDATION", evaluation.DefineConstants);
            Assert.DoesNotContain("UNITY2FOXGLOVE_ROS2_FOR_UNITY", evaluation.DefineConstants);

            var expectedFacadeSources = EnumerateRepoCSharpFiles(evaluation.RepoRoot, R2fuRuntimePrefix)
                .Where(path => !path.StartsWith(R2fuNativePrefix, StringComparison.Ordinal))
                .ToList();
            Assert.NotEmpty(expectedFacadeSources);

            var actualFacadeSources = evaluation.CompilePaths
                .Where(path => path.StartsWith(R2fuRuntimePrefix, StringComparison.Ordinal)
                    && !path.StartsWith(R2fuNativePrefix, StringComparison.Ordinal))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToList();
            Assert.Equal(expectedFacadeSources, actualFacadeSources);

            var adapterNativeSources = evaluation.CompilePaths
                .Where(path => path.StartsWith(R2fuNativePrefix, StringComparison.Ordinal))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToList();
            Assert.Equal(new[] { AdapterAllowedNativeRoutePath }, adapterNativeSources);

            foreach (var referenceName in JazzyReferenceNames)
                Assert.False(evaluation.ReferenceHintPaths.ContainsKey(referenceName));
        }

        [Fact]
        public void NativeLaneCompilesAllowlistedNativeSurfaceJazzyReferencesAndSymbols()
        {
            var evaluation = EvaluateRuntimeProjectSurface("-p:IncludeRos2ForUnityNative=true");

            Assert.Equal("true", evaluation.IncludeAdapter);
            Assert.Equal("true", evaluation.IncludeNative);
            Assert.Contains("UNITY2FOXGLOVE_ROS2_FOR_UNITY", evaluation.DefineConstants);
            Assert.Contains("UNITY_EDITOR_WIN", evaluation.DefineConstants);
            Assert.Contains("UNITY2FOXGLOVE_R2FU_VALIDATION", evaluation.DefineConstants);

            var expectedFacadeSources = EnumerateRepoCSharpFiles(evaluation.RepoRoot, R2fuRuntimePrefix)
                .Where(path => !path.StartsWith(R2fuNativePrefix, StringComparison.Ordinal))
                .ToList();
            Assert.NotEmpty(expectedFacadeSources);

            var actualFacadeSources = evaluation.CompilePaths
                .Where(path => path.StartsWith(R2fuRuntimePrefix, StringComparison.Ordinal)
                    && !path.StartsWith(R2fuNativePrefix, StringComparison.Ordinal))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToList();
            Assert.Equal(expectedFacadeSources, actualFacadeSources);

            var expectedFoxRunSources = EnumerateRepoCSharpFiles(evaluation.RepoRoot, R2fuNativeFoxRunPrefix);
            Assert.NotEmpty(expectedFoxRunSources);

            var actualFoxRunSources = evaluation.CompilePaths
                .Where(path => path.StartsWith(R2fuNativeFoxRunPrefix, StringComparison.Ordinal))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToList();
            Assert.Equal(expectedFoxRunSources, actualFoxRunSources);

            var actualNonFoxRunNativeSources = evaluation.CompilePaths
                .Where(path => path.StartsWith(R2fuNativePrefix, StringComparison.Ordinal)
                    && !path.StartsWith(R2fuNativeFoxRunPrefix, StringComparison.Ordinal))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToList();
            Assert.Equal(NativeAllowlistedNonFoxRunPaths, actualNonFoxRunNativeSources);

            foreach (var referenceName in JazzyReferenceNames)
            {
                Assert.True(
                    evaluation.ReferenceHintPaths.TryGetValue(referenceName, out var resolvedHintPath),
                    "Missing Jazzy reference: " + referenceName);
                var expectedHintPath = JazzyPluginsPrefix + referenceName + ".dll";
                Assert.Equal(expectedHintPath, resolvedHintPath);
                Assert.True(
                    File.Exists(Path.Combine(evaluation.RepoRoot, expectedHintPath)),
                    "Expected Jazzy reference DLL on disk: " + expectedHintPath);
            }
        }

        private static RuntimeProjectSurfaceEvaluation EvaluateRuntimeProjectSurface(params string[] extraArguments)
        {
            var repoRoot = LocateRuntimeSurfaceRepoRoot();
            var projectPath = Path.Combine(repoRoot, RuntimeProjectRelativePath);
            var dotnetHost = ResolveDotnetHostExecutable();

            var startInfo = new ProcessStartInfo(dotnetHost)
            {
                WorkingDirectory = repoRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add("msbuild");
            startInfo.ArgumentList.Add(projectPath);
            startInfo.ArgumentList.Add("-nologo");
            startInfo.ArgumentList.Add("-getProperty:IncludeRos2ForUnityAdapter");
            startInfo.ArgumentList.Add("-getProperty:IncludeRos2ForUnityNative");
            startInfo.ArgumentList.Add("-getProperty:DefineConstants");
            startInfo.ArgumentList.Add("-getItem:Compile");
            startInfo.ArgumentList.Add("-getItem:Reference");
            foreach (var argument in extraArguments)
                startInfo.ArgumentList.Add(argument);

            startInfo.Environment.Remove("IncludeRos2ForUnityAdapter");
            startInfo.Environment.Remove("IncludeRos2ForUnityNative");

            using var process = Process.Start(startInfo);
            Assert.NotNull(process);

            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(MsBuildEvaluationTimeoutMilliseconds))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                throw new TimeoutException("dotnet msbuild evaluation timed out for FoxgloveSdk.Tests.csproj.");
            }

            Task.WaitAll(stdoutTask, stderrTask);
            var stdout = stdoutTask.GetAwaiter().GetResult();
            var stderr = stderrTask.GetAwaiter().GetResult();
            Assert.True(
                process.ExitCode == 0,
                $"dotnet msbuild failed (exit {process.ExitCode}): {stderr}\n{stdout}");

            return ParseRuntimeProjectEvaluationJson(repoRoot, stdout);
        }

        private static RuntimeProjectSurfaceEvaluation ParseRuntimeProjectEvaluationJson(string repoRoot, string json)
        {
            var normalizedRoot = NormalizeRootPrefix(repoRoot);
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var properties = root.GetProperty("Properties");
            var includeAdapter = (properties.GetProperty("IncludeRos2ForUnityAdapter").GetString() ?? string.Empty).Trim();
            var includeNative = (properties.GetProperty("IncludeRos2ForUnityNative").GetString() ?? string.Empty).Trim();
            var defineConstantsRaw = properties.GetProperty("DefineConstants").GetString() ?? string.Empty;
            var defineConstants = new HashSet<string>(
                defineConstantsRaw
                    .Split(new[] { ';', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries),
                StringComparer.Ordinal);

            var items = root.GetProperty("Items");
            var compilePaths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in items.GetProperty("Compile").EnumerateArray())
            {
                var fullPath = (item.GetProperty("FullPath").GetString() ?? string.Empty).Replace('\\', '/');
                compilePaths.Add(ToRepoRelativePath(normalizedRoot, fullPath));
            }

            var referenceHintPaths = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var item in items.GetProperty("Reference").EnumerateArray())
            {
                var identity = (item.GetProperty("Identity").GetString() ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(identity))
                    continue;
                var hintPath = item.TryGetProperty("HintPath", out var hintElement)
                    ? (hintElement.GetString() ?? string.Empty).Trim()
                    : string.Empty;
                var definingDir = item.TryGetProperty("DefiningProjectDirectory", out var dirElement)
                    ? (dirElement.GetString() ?? string.Empty).Trim()
                    : Path.Combine(repoRoot, "Packages/dev.unity2foxglove.sdk/Tests/Runtime");
                var resolvedHint = string.IsNullOrEmpty(hintPath)
                    ? string.Empty
                    : ToRepoRelativePath(
                        normalizedRoot,
                        Path.GetFullPath(Path.Combine(definingDir, hintPath)).Replace('\\', '/'));
                referenceHintPaths[identity] = resolvedHint;
            }

            return new RuntimeProjectSurfaceEvaluation(
                repoRoot,
                includeAdapter,
                includeNative,
                defineConstants,
                compilePaths,
                referenceHintPaths);
        }

        private static List<string> EnumerateRepoCSharpFiles(string repoRoot, string relativeDirectory)
        {
            var normalizedRoot = NormalizeRootPrefix(repoRoot);
            var fullDirectory = Path.Combine(repoRoot, relativeDirectory);
            return Directory.GetFiles(fullDirectory, "*.cs", SearchOption.AllDirectories)
                .Select(path => ToRepoRelativePath(normalizedRoot, Path.GetFullPath(path).Replace('\\', '/')))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToList();
        }

        private static string NormalizeRootPrefix(string repoRoot)
            => Path.GetFullPath(repoRoot).Replace('\\', '/').TrimEnd('/') + "/";

        private static string ToRepoRelativePath(string normalizedRootPrefix, string normalizedFullPath)
            => normalizedFullPath.StartsWith(normalizedRootPrefix, StringComparison.OrdinalIgnoreCase)
                ? normalizedFullPath.Substring(normalizedRootPrefix.Length)
                : normalizedFullPath;

        private static string ResolveDotnetHostExecutable()
        {
            var hostPath = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
            return !string.IsNullOrEmpty(hostPath) && File.Exists(hostPath) ? hostPath : "dotnet";
        }

        private static string LocateRuntimeSurfaceRepoRoot()
        {
            foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
            {
                if (string.IsNullOrWhiteSpace(start))
                    continue;
                var directory = new DirectoryInfo(start);
                while (directory != null)
                {
                    if (File.Exists(Path.Combine(directory.FullName, RuntimeProjectRelativePath)))
                        return directory.FullName;
                    directory = directory.Parent;
                }
            }

            throw new DirectoryNotFoundException(
                "Unable to locate repository root containing " + RuntimeProjectRelativePath);
        }

        private sealed class RuntimeProjectSurfaceEvaluation
        {
            public RuntimeProjectSurfaceEvaluation(
                string repoRoot,
                string includeAdapter,
                string includeNative,
                HashSet<string> defineConstants,
                HashSet<string> compilePaths,
                Dictionary<string, string> referenceHintPaths)
            {
                RepoRoot = repoRoot;
                IncludeAdapter = includeAdapter;
                IncludeNative = includeNative;
                DefineConstants = defineConstants;
                CompilePaths = compilePaths;
                ReferenceHintPaths = referenceHintPaths;
            }

            public string RepoRoot { get; }
            public string IncludeAdapter { get; }
            public string IncludeNative { get; }
            public HashSet<string> DefineConstants { get; }
            public HashSet<string> CompilePaths { get; }
            public Dictionary<string, string> ReferenceHintPaths { get; }
        }
    }
}
