// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/TestHelpers
// Purpose: Shared source inspection helpers for runtime validation phases.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class RepositorySourceReaders
    {
        private static readonly string[] FoxgloveSessionSourceFileNames =
        {
            "FoxgloveSession.cs",
            "FoxgloveSession.Lifecycle.cs",
            "FoxgloveSession.Channels.cs",
            "FoxgloveSession.SchemaChannels.cs",
            "FoxgloveSession.Publishing.cs",
            "FoxgloveSession.ServiceRegistration.cs",
            "FoxgloveSession.Broadcast.cs",
            "FoxgloveSession.Encoding.cs",
            "FoxgloveSession.TransportEvents.cs",
        };

        public static string FindRequiredRepoRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "Unity2Foxglove.sln"))
                    || Directory.Exists(Path.Combine(directory.FullName, ".git"))
                    || File.Exists(Path.Combine(directory.FullName, ".git")))
                    return directory.FullName;
                directory = directory.Parent;
            }

            throw new DirectoryNotFoundException(
                "Could not find repository root for source validation from " + AppContext.BaseDirectory);
        }
        public static string RepoPath(string relativePath)
        {
            var root = FindRequiredRepoRoot();
            var path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
                throw new FileNotFoundException("Missing repository file: " + relativePath, path);
            return path;
        }
        public static string ReadRequiredRepoText(string relativePath)
            => ReadRequiredRepoText(FindRequiredRepoRoot(), relativePath);

        public static string ReadRequiredRepoText(string root, string relativePath)
        {
            var normalized = relativePath.Replace('\\', '/');
            if (IsPythonFacadePath(normalized))
                return PythonSourceReaders.ReadSplitPythonSourcePath(Path.Combine(
                    root,
                    normalized.Replace('/', Path.DirectorySeparatorChar)));

            if (string.Equals(
                    normalized,
                    "Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge.cpp",
                    StringComparison.Ordinal))
                return ReadUnity2FoxgloveRos2BridgeSources(root);

            if (string.Equals(
                    normalized,
                    "Tools/ros2_bridge/unity2foxglove_ros2_bridge/test/test_bridge_smoke.cpp",
                    StringComparison.Ordinal))
                return ReadIncludedCppSource(root, normalized);

            if (string.Equals(
                    normalized,
                    "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Replay/McapReplayEngine.cs",
                    StringComparison.Ordinal))
                return ReadMcapReplayEngineSources();
            if (string.Equals(
                    normalized,
                    "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.cs",
                    StringComparison.Ordinal))
                return MediaFoundationSourceReaders.ReadMediaFoundationH264EncoderSidecarSources(root);

            if (string.Equals(
                    normalized,
                    "Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/FoxgloveRuntime.cs",
                    StringComparison.Ordinal))
                return MediaFoundationSourceReaders.ReadFoxgloveRuntimeSources();
            if (string.Equals(
                    normalized,
                    "Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession/FoxgloveSession.cs",
                    StringComparison.Ordinal))
                return ReadFoxgloveSessionSources();
            if (string.Equals(
                    normalized,
                    "Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/ManagedWsBackend/ManagedWsBackend.cs",
                    StringComparison.Ordinal))
                return SplitSourceReaders.ReadManagedWsBackendSources();
            if (string.Equals(
                    normalized,
                    "Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeOutboundScheduler.cs",
                    StringComparison.Ordinal))
                return ReadRos2BridgeOutboundSchedulerSources();
            if (string.Equals(
                    normalized,
                    "Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeWorkerLease/Ros2BridgeWorkerLease.cs",
                    StringComparison.Ordinal))
                return SplitSourceReaders.ReadRos2BridgeRuntimeSources();
            if (string.Equals(
                    normalized,
                    "Packages/ros2/dev.terun.ros2.bridge/Editor/Terun/TerunBridgeSourceEmitter/TerunBridgeSourceEmitter.cs",
                    StringComparison.Ordinal))
                return SplitSourceReaders.ReadRos2CustomCdrEmitterSources();
            if (string.Equals(
                    normalized,
                    "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Terun/TerunRos2SubscriptionHub.cs",
                    StringComparison.Ordinal))
                return ReadRos2ForUnitySubscriptionHubSources();
            if (string.Equals(
                    normalized,
                    "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityTypesupportTransaction.cs",
                    StringComparison.Ordinal))
                return SplitSourceReaders.ReadRos2ForUnityCustomTypesupportSelectionTransactionSources();
            if (string.Equals(
                    normalized,
                    "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeSelection.cs",
                    StringComparison.Ordinal))
                return SplitSourceReaders.ReadRos2ForUnityRuntimeSelectionSources();
            if (string.Equals(
                    normalized,
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/MessagePackInputDispatchEmitter.cs",
                    StringComparison.Ordinal))
                return SplitSourceReaders.ReadRegisteredCSharpSource(
                    normalized,
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/MessagePackInputDispatchEmitter.Core.cs",
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/MessagePackInputDispatchEmitter.Readers.cs",
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/MessagePackInputDispatchEmitter.Shapes.cs");
            if (string.Equals(
                    normalized,
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/PublishDispatchEmitter.cs",
                    StringComparison.Ordinal))
                return SplitSourceReaders.ReadRegisteredCSharpSource(
                    normalized,
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/PublishDispatchEmitter.Dispatch.cs",
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/PublishDispatchEmitter.Json.cs",
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/PublishDispatchEmitter.JsonValues.cs");
            if (string.Equals(
                    normalized,
                    "Packages/backends/dev.terun.foxglove/Editor/Publishers/OpenH264OfficialBinaryInstaller.cs",
                    StringComparison.Ordinal))
                return SplitSourceReaders.ReadRegisteredCSharpSource(
                    normalized,
                    "Packages/backends/dev.terun.foxglove/Editor/Publishers/OpenH264OfficialBinaryInstaller.Download.cs",
                    "Packages/backends/dev.terun.foxglove/Editor/Publishers/OpenH264OfficialBinaryInstaller.Helper.cs");
            if (string.Equals(
                    normalized,
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationModelValidator.cs",
                    StringComparison.Ordinal)
                || string.Equals(
                    normalized,
                    "Packages/ros2/dev.terun.ros2.native/Editor/SourceGenerators/src/Shared/TerunGenerationModelValidator.cs",
                    StringComparison.Ordinal)
                || string.Equals(
                    normalized,
                    "Packages/ros2/dev.terun.ros2.bridge/Editor/SourceGenerators/src/Shared/TerunGenerationModelValidator.cs",
                    StringComparison.Ordinal))
            {
                var dir = normalized.Substring(0, normalized.LastIndexOf('/'));
                return SplitSourceReaders.ReadRegisteredCSharpSource(
                    normalized,
                    dir + "/TerunGenerationModelValidator.Rules.cs",
                    dir + "/TerunGenerationModelValidator.Topology.cs");
            }
            if (string.Equals(
                    normalized,
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationModel.cs",
                    StringComparison.Ordinal))
                return SplitSourceReaders.ReadExplicitCSharpSources(
                    normalized,
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunNormalizedScheduleTuple.cs",
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunEncodingVariantAvailability.cs",
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationType.cs",
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationMember.cs");
            if (string.Equals(
                    normalized,
                    "Packages/ros2/dev.terun.ros2.native/Editor/SourceGenerators/src/Shared/TerunGenerationModel.cs",
                    StringComparison.Ordinal)
                || string.Equals(
                    normalized,
                    "Packages/ros2/dev.terun.ros2.bridge/Editor/SourceGenerators/src/Shared/TerunGenerationModel.cs",
                    StringComparison.Ordinal))
            {
                var dir = normalized.Substring(0, normalized.LastIndexOf('/'));
                return SplitSourceReaders.ReadExplicitCSharpSources(
                    normalized,
                    dir + "/TerunGenerationType.cs",
                    dir + "/TerunGenerationMember.cs");
            }
            if (string.Equals(
                    normalized,
                    "Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.cs",
                    StringComparison.Ordinal))
                return SplitSourceReaders.ReadCameraPublisherEditorSources();
            if (string.Equals(
                    normalized,
                    "Tools/foxglove-extensions/unity-cursor-bridge/src/index.ts",
                    StringComparison.Ordinal))
                return SplitSourceReaders.ReadCursorBridgeSources();

            return ReadGenericCSharpSource(relativePath);
        }
        public static string ReadUnity2FoxgloveRos2BridgeSources()
            => ReadUnity2FoxgloveRos2BridgeSources(FindRequiredRepoRoot());

        public static string ReadUnity2FoxgloveRos2BridgeSources(string root)
        {
            var facadePath = Path.Combine(
                root,
                "Tools",
                "ros2_bridge",
                "unity2foxglove_ros2_bridge",
                "src",
                "unity2foxglove_ros2_bridge.cpp");
            if (!File.Exists(facadePath))
                throw new FileNotFoundException("Missing ROS2 bridge sidecar source: " + facadePath, facadePath);

            var expectedIncludes = new[]
            {
                "unity2foxglove_ros2_bridge/SocketPlatform.inl",
                "unity2foxglove_ros2_bridge/BridgeModels.inl",
                "unity2foxglove_ros2_bridge/PublisherContract.inl",
                "unity2foxglove_ros2_bridge/BridgeOptions.inl",
                "unity2foxglove_ros2_bridge/WireFraming.inl",
                "unity2foxglove_ros2_bridge/PublisherRuntime.inl",
                "unity2foxglove_ros2_bridge/SessionWriter.inl",
                "unity2foxglove_ros2_bridge/ProtocolDispatch.inl",
                "unity2foxglove_ros2_bridge/SessionWorkers.inl",
            };
            var includes = File.ReadLines(facadePath)
                .Select(line => line.Trim())
                .Where(line => line.StartsWith("#include \"unity2foxglove_ros2_bridge/", StringComparison.Ordinal)
                    && line.EndsWith(".inl\"", StringComparison.Ordinal))
                .Select(line => line.Substring(10, line.Length - 11))
                .ToArray();
            var fragmentDirectory = Path.Combine(
                Path.GetDirectoryName(facadePath)!,
                "unity2foxglove_ros2_bridge");
            var actual = Directory.GetFiles(
                    fragmentDirectory,
                    "*.inl",
                    SearchOption.TopDirectoryOnly)
                .Select(path => Path.GetRelativePath(
                    Path.GetDirectoryName(facadePath)!,
                    path).Replace('\\', '/'))
                .ToHashSet(StringComparer.Ordinal);
            if (!expectedIncludes.SequenceEqual(includes) || !actual.SetEquals(expectedIncludes))
            {
                throw new InvalidDataException(
                    "ROS2 bridge source include manifest mismatch. Missing: "
                    + string.Join(", ", expectedIncludes.Except(actual))
                    + "; unexpected: "
                    + string.Join(", ", actual.Except(expectedIncludes)));
            }

            var source = new StringBuilder();
            foreach (var line in File.ReadAllLines(facadePath))
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith(
                        "#include \"unity2foxglove_ros2_bridge/",
                        StringComparison.Ordinal)
                    && trimmed.EndsWith(".inl\"", StringComparison.Ordinal))
                {
                    var include = trimmed.Substring(10, trimmed.Length - 11);
                    var fragmentPath = Path.Combine(
                        Path.GetDirectoryName(facadePath)!,
                        include.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(fragmentPath))
                        throw new FileNotFoundException(
                            "Missing ROS2 bridge sidecar source fragment: " + fragmentPath,
                            fragmentPath);
                    source.Append(File.ReadAllText(fragmentPath).TrimEnd('\r', '\n'));
                    source.AppendLine();
                }
                else
                {
                    source.AppendLine(line);
                }
            }

            return source.ToString();
        }

        public static string ReadIncludedCppSource(string relativePath)
            => ReadIncludedCppSource(FindRequiredRepoRoot(), relativePath);

        public static string ReadIncludedCppSource(string root, string relativePath)
        {
            var facadePath = Path.Combine(
                root,
                relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(facadePath))
                throw new FileNotFoundException("Missing C++ source facade: " + relativePath, facadePath);
            var expectedIncludes = string.Equals(
                    relativePath.Replace('\\', '/'),
                    "Tools/ros2_bridge/unity2foxglove_ros2_bridge/test/test_bridge_smoke.cpp",
                    StringComparison.Ordinal)
                ? new[]
                {
                    "test_bridge_smoke/BridgeSmokeFixtures.inl",
                    "test_bridge_smoke/ProtocolContractTests.inl",
                    "test_bridge_smoke/LifecycleSetup.inl",
                    "test_bridge_smoke/SessionProtocolTests.inl",
                    "test_bridge_smoke/TopicAllowlistTests.inl",
                    "test_bridge_smoke/PublisherContractTests.inl",
                    "test_bridge_smoke/TransportIntegrationTests.inl",
                }
                : Array.Empty<string>();
            var includes = File.ReadLines(facadePath)
                .Select(line => line.Trim())
                .Where(line => line.StartsWith("#include \"", StringComparison.Ordinal)
                    && line.EndsWith(".inl\"", StringComparison.Ordinal))
                .Select(line => line.Substring(10, line.Length - 11))
                .ToArray();
            if (expectedIncludes.Length > 0)
            {
                var fragmentDirectory = Path.Combine(
                    Path.GetDirectoryName(facadePath)!,
                    "test_bridge_smoke");
                var actual = Directory.GetFiles(
                        fragmentDirectory,
                        "*.inl",
                        SearchOption.TopDirectoryOnly)
                    .Select(path => Path.GetRelativePath(
                        Path.GetDirectoryName(facadePath)!,
                        path).Replace('\\', '/'))
                    .ToHashSet(StringComparer.Ordinal);
                if (!expectedIncludes.SequenceEqual(includes)
                    || !actual.SetEquals(expectedIncludes))
                {
                    throw new InvalidDataException(
                        "C++ source include manifest mismatch. Missing: "
                        + string.Join(", ", expectedIncludes.Except(actual))
                        + "; unexpected: "
                        + string.Join(", ", actual.Except(expectedIncludes)));
                }
            }
            var source = new StringBuilder();
            foreach (var line in File.ReadAllLines(facadePath))
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("#include \"", StringComparison.Ordinal)
                    && trimmed.EndsWith(".inl\"", StringComparison.Ordinal))
                {
                    var include = trimmed.Substring(10, trimmed.Length - 11);
                    var fragmentPath = Path.Combine(
                        Path.GetDirectoryName(facadePath)!,
                        include.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(fragmentPath))
                        throw new FileNotFoundException(
                            "Missing C++ source fragment: " + fragmentPath,
                            fragmentPath);
                    source.Append(File.ReadAllText(fragmentPath).TrimEnd('\r', '\n'));
                    source.AppendLine();
                }
                else
                {
                    source.AppendLine(line);
                }
            }
            return source.ToString();
        }

        private static string ReadGenericCSharpSource(string relativePath)
        {
            var facadePath = RepoPath(relativePath);
            if (!relativePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                return File.ReadAllText(facadePath);

            var directory = new DirectoryInfo(
                Path.GetDirectoryName(facadePath)
                    ?? throw new DirectoryNotFoundException(facadePath));
            var stem = Path.GetFileNameWithoutExtension(facadePath);
            string sectionDirectory = null;
            for (var ancestor = directory; ancestor != null; ancestor = ancestor.Parent)
            {
                var relativeDirectory = Path.GetRelativePath(ancestor.FullName, directory.FullName);
                var candidate = Path.Combine(
                    ancestor.FullName,
                    "Decomposed",
                    relativeDirectory,
                    stem);
                if (Directory.Exists(candidate))
                {
                    sectionDirectory = candidate;
                    break;
                }

                if (File.Exists(Path.Combine(ancestor.FullName, ".git"))
                    || Directory.Exists(Path.Combine(ancestor.FullName, ".git")))
                    break;
            }

            if (sectionDirectory == null)
                return File.ReadAllText(facadePath);

            var sectionFiles = Directory.GetFiles(
                sectionDirectory,
                "*.cs",
                SearchOption.AllDirectories);
            var marker = File.ReadLines(facadePath)
                .Select(line => Regex.Match(
                    line,
                    @"^\s*///\s*<remarks>Phase192 source sections:\s*(?<names>[^<]+)</remarks>\s*$",
                    RegexOptions.CultureInvariant))
                .FirstOrDefault(match => match.Success);
            var filesByName = sectionFiles.ToDictionary(
                path => Path.GetRelativePath(sectionDirectory, path).Replace('\\', '/'),
                StringComparer.OrdinalIgnoreCase);
            IEnumerable<string> orderedFiles = sectionFiles.OrderBy(
                path => Path.GetRelativePath(sectionDirectory, path),
                StringComparer.Ordinal);
            if (marker != null)
            {
                var names = marker.Groups["names"].Value
                    .Split(',')
                    .Select(name => name.Trim())
                    .Where(name => name.Length > 0)
                    .ToArray();
                if (names.Length != filesByName.Count
                    || names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length
                    || names.Any(name => !filesByName.ContainsKey(name)))
                    throw new InvalidDataException(
                        "Invalid Phase192 source-section order in " + facadePath);
                orderedFiles = names.Select(name => filesByName[name]);
            }

            var source = new StringBuilder(File.ReadAllText(facadePath));
            foreach (var section in orderedFiles)
            {
                source.Append(Environment.NewLine);
                source.Append(File.ReadAllText(section));
            }
            return source.ToString();
        }
        private static bool IsPythonFacadePath(string normalized)
        {
            if (!normalized.StartsWith("Scripts/", StringComparison.Ordinal)
                || !normalized.EndsWith(".py", StringComparison.Ordinal))
                return false;

            var facadePath = RepoPath(normalized);
            var packagePath = Path.Combine(
                Path.GetDirectoryName(facadePath)
                    ?? throw new DirectoryNotFoundException(facadePath),
                Path.GetFileNameWithoutExtension(facadePath));
            return Directory.Exists(packagePath)
                || Directory.Exists(Path.Combine(
                    Path.GetDirectoryName(facadePath)
                        ?? throw new DirectoryNotFoundException(facadePath),
                    "Decomposed",
                    Path.GetFileNameWithoutExtension(facadePath)));
        }
        public static string ReadFoxgloveSessionSources()
        {
            var root = FindRequiredRepoRoot();
            var sessionRoot = Path.Combine(
                root,
                "Packages",
                "backends", "dev.terun.foxglove",
                "Runtime",
                "Core",
                "Session",
                "FoxgloveSession");
            var paths = FoxgloveSessionSourceFileNames
                .Select(relativePath => Path.Combine(
                    sessionRoot,
                    relativePath.Replace('/', Path.DirectorySeparatorChar)))
                .ToArray();

            foreach (var path in paths)
                if (!File.Exists(path))
                    throw new FileNotFoundException("Missing Foxglove session source: " + path, path);

            var expectedFragments = new HashSet<string>(
                paths.Skip(1).Select(Path.GetFileName),
                StringComparer.Ordinal);
            var actualFragments = new HashSet<string>(
                Directory.GetFiles(sessionRoot, "*.cs", SearchOption.TopDirectoryOnly)
                    .Select(Path.GetFileName)
                    .Where(name => !string.Equals(name, "FoxgloveSession.cs", StringComparison.Ordinal)),
                StringComparer.Ordinal);
            if (!expectedFragments.SetEquals(actualFragments))
                throw new InvalidDataException(
                    "Foxglove session source set mismatch. Expected: "
                    + string.Join(", ", expectedFragments.OrderBy(name => name, StringComparer.Ordinal))
                    + "; actual: "
                    + string.Join(", ", actualFragments.OrderBy(name => name, StringComparer.Ordinal)));

            var chunks = new List<string>
            {
                ReadFoxgloveSessionFacadeBody(paths[0]),
            };
            chunks.AddRange(paths.Skip(1).Select(ReadFoxgloveSessionFragmentBody));
            return string.Join(Environment.NewLine + Environment.NewLine, chunks)
                + Environment.NewLine
                + "    }"
                + Environment.NewLine
                + "}";
        }
        private static string ReadFoxgloveSessionFacadeBody(string path)
        {
            var lines = File.ReadAllLines(path);
            if (lines.Length < 3)
                throw new InvalidDataException("Foxglove session facade is too short: " + path);
            return string.Join(Environment.NewLine, lines.Take(lines.Length - 2));
        }
        private static string ReadFoxgloveSessionFragmentBody(string path)
        {
            var lines = File.ReadAllLines(path);
            var classLine = Array.FindIndex(
                lines,
                line => line.Contains("partial class FoxgloveSession", StringComparison.Ordinal));
            if (classLine < 0)
                throw new InvalidDataException("Foxglove session fragment class is missing: " + path);
            var openBrace = Array.FindIndex(
                lines,
                classLine,
                line => line.Trim() == "{");
            if (openBrace < 0 || lines.Length - openBrace < 4)
                throw new InvalidDataException("Foxglove session fragment is too short: " + path);
            return string.Join(Environment.NewLine, lines.Skip(openBrace + 1).Take(lines.Length - openBrace - 3));
        }
        public static string ReadRos2BridgeOutboundSchedulerSources()
        {
            var root = FindRequiredRepoRoot();
            var paths = new[]
            {
                Path.Combine(root, "Packages", "ros2", "dev.terun.ros2.bridge", "Runtime", "Ros2Bridge", "Ros2BridgeOutboundScheduler.cs"),
                Path.Combine(root, "Packages", "ros2", "dev.terun.ros2.bridge", "Runtime", "Ros2Bridge", "Ros2BridgeOutboundScheduler.Admission.cs"),
                Path.Combine(root, "Packages", "ros2", "dev.terun.ros2.bridge", "Runtime", "Ros2Bridge", "Ros2BridgeOutboundScheduler.Accounting.cs"),
            };

            foreach (var path in paths)
                if (!File.Exists(path))
                    throw new FileNotFoundException("Missing ROS2 Bridge outbound scheduler source: " + path, path);

            return string.Join(Environment.NewLine, paths.Select(File.ReadAllText));
        }
        public static string ReadRos2ForUnitySubscriptionHubSources()
            => Ros2ForUnitySubscriptionHubSourceComposer.Compose(FindRequiredRepoRoot());
        public static string ReadMcapReplayEngineSources()
        {
            var root = FindRequiredRepoRoot();
            var facadePath = Path.Combine(
                root,
                "Packages",
                "backends", "dev.terun.foxglove",
                "Runtime",
                "IO",
                "Mcap",
                "Replay",
                "McapReplayEngine.cs");
            var fragmentPaths = new[]
            {
                Path.Combine(root, "Packages", "backends", "dev.terun.foxglove", "Runtime", "IO", "Mcap", "Replay", "McapReplayEngine.Tick.cs")
            };

            if (!File.Exists(facadePath))
                throw new FileNotFoundException("Missing MCAP replay source: " + facadePath, facadePath);

            foreach (var path in fragmentPaths)
                if (!File.Exists(path))
                    throw new FileNotFoundException("Missing MCAP replay source: " + path, path);

            var chunks = new List<string>
            {
                ReadMcapReplayFacadeBody(facadePath),
            };
            chunks.AddRange(fragmentPaths.Select(ReadMcapReplayFragmentBody));
            return string.Join(Environment.NewLine + Environment.NewLine, chunks)
                + Environment.NewLine
                + "    }"
                + Environment.NewLine
                + "}";
        }
        private static string ReadMcapReplayFacadeBody(string path)
        {
            var lines = File.ReadAllLines(path);
            if (lines.Length < 3)
                throw new InvalidDataException("MCAP replay facade is too short: " + path);
            return string.Join(Environment.NewLine, lines.Take(lines.Length - 2));
        }
        private static string ReadMcapReplayFragmentBody(string path)
        {
            var lines = File.ReadAllLines(path);
            var classLine = Array.FindIndex(
                lines,
                line => line.Contains("partial class McapReplayEngine", StringComparison.Ordinal));
            if (classLine < 0)
                throw new InvalidDataException("MCAP replay fragment class is missing: " + path);
            var openBrace = Array.FindIndex(
                lines,
                classLine,
                line => line.Trim() == "{");
            if (openBrace < 0 || lines.Length - openBrace < 4)
                throw new InvalidDataException("MCAP replay fragment is too short: " + path);
            return string.Join(Environment.NewLine, lines.Skip(openBrace + 1).Take(lines.Length - openBrace - 3));
        }
    }
}
