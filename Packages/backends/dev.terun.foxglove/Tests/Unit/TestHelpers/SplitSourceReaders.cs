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
    internal static class SplitSourceReaders
    {
        private static readonly string[] ManagedWsBackendSourceFileNames =
        {
            "ManagedWsBackend.cs",
            "ManagedWsBackend.Handshake.cs",
            "ManagedWsBackend.Admission.cs",
            "ManagedWsBackend.Lifecycle.cs",
            "ManagedWsBackend.Messaging.cs",
            "ManagedWsBackend.Publication.cs",
            "ManagedWsBackend.Receive.cs",
            "ManagedWsBackend.Disconnect.cs",
        };
        private static readonly string[] Ros2BridgeRuntimeSourceFileNames =
        {
            "Ros2BridgeWorkerLease/Ros2BridgeWorkerLease.cs",
            "Ros2BridgeWorkerLease/Ros2BridgeWorkerLease.Control.cs",
            "Ros2BridgeWorkerLease/Ros2BridgeWorkerLease.WorkerLoop.cs",
            "Ros2BridgeWorkerLease/Ros2BridgeWorkerLease.Handshake.cs",
            "Ros2BridgeWorkerLease/Ros2BridgeWorkerLease.Preparation.cs",
            "Ros2BridgeWorkerLease/Ros2BridgeWorkerLease.Retirement.cs",
            "Ros2BridgeWorkerLease/Ros2BridgeWorkerLease.Disposal.cs",
            "Ros2BridgeWorkerLease/Ros2BridgeWorkerLease.ValueTypes.cs",
        };
        private static readonly string[] Ros2CustomCdrEmitterSourceFileNames =
        {
            "TerunBridgeSourceEmitter/TerunBridgeSourceEmitter.cs",
            "TerunBridgeSourceEmitter/TerunBridgeSourceEmitter.Dispatch.cs",
            "TerunBridgeSourceEmitter/TerunBridgeSourceEmitter.CdrReaders.cs",
            "TerunBridgeSourceEmitter/TerunBridgeSourceEmitter.CdrWriters.cs",
            "TerunBridgeSourceEmitter/TerunBridgeSourceEmitter.Shapes.cs",
            "TerunBridgeSourceEmitter/TerunBridgeSourceEmitter.Naming.cs",
            "TerunBridgeSourceEmitter/TerunBridgeSourceEmitter.DataModels.cs",
        };

        public static string ReadRegisteredCSharpSource(
            string facadeRelativePath,
            params string[] fragmentRelativePaths)
        {
            if (string.IsNullOrWhiteSpace(facadeRelativePath))
                throw new ArgumentException("Facade path is required.", nameof(facadeRelativePath));

            var allRelativePaths = new[] { facadeRelativePath }
                .Concat(fragmentRelativePaths ?? Array.Empty<string>())
                .ToArray();
            var allPaths = allRelativePaths
                .Select(RepositorySourceReaders.RepoPath)
                .ToArray();
            var fragmentPaths = allPaths.Skip(1).ToArray();
            var facadeDirectory = Path.GetDirectoryName(allPaths[0]);
            var facadeStem = Path.GetFileNameWithoutExtension(allPaths[0]);
            foreach (var group in fragmentPaths.GroupBy(Path.GetDirectoryName))
            {
                var expected = new HashSet<string>(
                    group.Select(path => Path.GetRelativePath(group.Key, path)),
                    StringComparer.OrdinalIgnoreCase);
                var sameDirectoryAsFacade = string.Equals(group.Key, facadeDirectory, StringComparison.OrdinalIgnoreCase);
                var actual = new HashSet<string>(
                    (sameDirectoryAsFacade
                        ? Directory.GetFiles(group.Key, facadeStem + ".*.cs", SearchOption.TopDirectoryOnly)
                        : Directory.GetFiles(group.Key, "*.cs", SearchOption.AllDirectories))
                        .Select(path => Path.GetRelativePath(group.Key, path)),
                    StringComparer.OrdinalIgnoreCase);
                if (!expected.SetEquals(actual))
                    throw new InvalidDataException(
                        "Registered C# source set mismatch in " + group.Key
                        + ". Expected: " + string.Join(", ", expected.OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
                        + "; actual: " + string.Join(", ", actual.OrderBy(name => name, StringComparer.OrdinalIgnoreCase)));
            }

            return string.Join(Environment.NewLine, allPaths.Select(File.ReadAllText));
        }

        public static string ReadExplicitCSharpSources(params string[] relativePaths)
        {
            if (relativePaths == null || relativePaths.Length == 0)
                throw new ArgumentException("At least one path is required.", nameof(relativePaths));
            return string.Join(
                Environment.NewLine,
                relativePaths.Select(RepositorySourceReaders.RepoPath).Select(File.ReadAllText));
        }
        public static string ReadTerunRos2SubscriptionBindingSources()
        {
            return ReadTerunRos2SubscriptionBindingSources(RepositorySourceReaders.FindRequiredRepoRoot());
        }
        public static string ReadTerunRos2SubscriptionBindingSources(string root)
        {
            const string facade =
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Terun/TerunRos2SubscriptionBinding/TerunRos2SubscriptionBinding.cs";
            var facadePath = Path.Combine(root, facade.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(facadePath))
                throw new FileNotFoundException("Missing ROS2 for Unity subscription binding source: " + facadePath, facadePath);

            var fragmentDirectory = Path.Combine(
                root,
                "Packages",
                "ros2", "dev.terun.ros2.native",
                "Runtime",
                "Native",
                "Terun",
                "TerunRos2SubscriptionBinding");
            var expectedFragments = new[]
            {
                "TerunRos2SubscriptionBinding.Registration.cs",
                "TerunRos2SubscriptionBinding.Application.cs",
                "TerunRos2SubscriptionBinding.Acceptance.cs",
                "TerunRos2SubscriptionBinding.Lifecycle.cs",
                "TerunRos2SubscriptionBinding.Cleanup.cs",
            };
            if (!Directory.Exists(fragmentDirectory))
                throw new DirectoryNotFoundException("ROS2 for Unity subscription binding fragment directory was not found: " + fragmentDirectory);

            var actualFragments = Directory.GetFiles(fragmentDirectory, "*.cs", SearchOption.AllDirectories)
                .Where(path => !string.Equals(Path.GetFullPath(path), Path.GetFullPath(facadePath), StringComparison.OrdinalIgnoreCase))
                .Select(path => Path.GetRelativePath(fragmentDirectory, path).Replace('\\', '/'))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            if (!expectedFragments.OrderBy(path => path, StringComparer.Ordinal).SequenceEqual(actualFragments, StringComparer.Ordinal))
                throw new InvalidDataException(
                    "ROS2 for Unity subscription binding source set mismatch. Expected: "
                    + string.Join(", ", expectedFragments)
                    + "; actual: " + string.Join(", ", actualFragments));

            var fragmentPaths = expectedFragments.Select(name => Path.Combine(fragmentDirectory, name));
            return string.Join(Environment.NewLine, new[] { facadePath }.Concat(fragmentPaths).Select(File.ReadAllText));
        }

        public static string ReadTerunRos2CustomPublisherHubSources()
        {
            return ReadTerunRos2CustomPublisherHubSources(RepositorySourceReaders.FindRequiredRepoRoot());
        }

        public static string ReadTerunRos2CustomPublisherHubSources(string root)
        {
            const string facade =
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Terun/TerunRos2CustomPublisherHub.cs";
            var facadePath = Path.Combine(root, facade.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(facadePath))
                throw new FileNotFoundException("Missing ROS2 for Unity custom publisher hub facade: " + facadePath, facadePath);

            var fragmentDirectory = Path.Combine(
                root,
                "Packages",
                "ros2", "dev.terun.ros2.native",
                "Runtime",
                "Native",
                "Terun");
            var expectedFragments = new[]
            {
                "TerunRos2CustomPublisherHub.Application.cs",
                "TerunRos2CustomPublisherHub.Bindings.cs",
                "TerunRos2CustomPublisherHub.Cleanup.cs",
                "TerunRos2CustomPublisherHub.Registration.cs",
                "TerunRos2CustomPublisherSessionTracker.cs",
            };
            if (!Directory.Exists(fragmentDirectory))
                throw new DirectoryNotFoundException("ROS2 for Unity custom publisher hub fragment directory was not found: " + fragmentDirectory);

            var actualFragments = Directory.GetFiles(fragmentDirectory, "TerunRos2CustomPublisherHub.*.cs", SearchOption.TopDirectoryOnly)
                .Concat(new[] { Path.Combine(fragmentDirectory, "TerunRos2CustomPublisherSessionTracker.cs") }.Where(File.Exists))
                .Select(path => Path.GetRelativePath(fragmentDirectory, path).Replace('\\', '/'))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            if (!expectedFragments.OrderBy(path => path, StringComparer.Ordinal).SequenceEqual(actualFragments, StringComparer.Ordinal))
                throw new InvalidDataException(
                    "ROS2 for Unity custom publisher hub source set mismatch. Expected: "
                    + string.Join(", ", expectedFragments)
                    + "; actual: " + string.Join(", ", actualFragments));

            var fragmentPaths = expectedFragments.Select(name => Path.Combine(fragmentDirectory, name));
            return string.Join(Environment.NewLine, new[] { facadePath }.Concat(fragmentPaths).Select(File.ReadAllText));
        }

        public static string ReadRos2ForUnityCustomTypesupportSelectionTransactionSources()
        {
            return ReadRos2ForUnityCustomTypesupportSelectionTransactionSources(RepositorySourceReaders.FindRequiredRepoRoot());
        }

        public static string ReadRos2ForUnityCustomTypesupportSelectionTransactionSources(string root)
        {
            const string facade =
                "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityTypesupportTransaction.cs";
            var facadePath = Path.Combine(root, facade.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(facadePath))
                throw new FileNotFoundException("Missing R2FU typesupport selection facade: " + facadePath, facadePath);

            var fragmentDirectory = Path.Combine(
                root,
                "Packages",
                "ros2", "dev.terun.ros2.native",
                "Editor");
            var expectedFragments = new[]
            {
                "Ros2ForUnityTypesupportTransaction.Discovery.cs",
                "Ros2ForUnityTypesupportTransaction.Manifest.cs",
                "Ros2ForUnityTypesupportTransaction.Models.cs",
                "Ros2ForUnityTypesupportTransaction.NativeIdentity.cs",
            };
            if (!Directory.Exists(fragmentDirectory))
                throw new DirectoryNotFoundException("R2FU typesupport selection fragment directory was not found: " + fragmentDirectory);

            var actualFragments = Directory.GetFiles(fragmentDirectory, "Ros2ForUnityTypesupportTransaction.*.cs", SearchOption.TopDirectoryOnly)
                .Select(path => Path.GetRelativePath(fragmentDirectory, path).Replace('\\', '/'))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            if (!expectedFragments.OrderBy(path => path, StringComparer.Ordinal).SequenceEqual(actualFragments, StringComparer.Ordinal))
                throw new InvalidDataException(
                    "R2FU typesupport selection source set mismatch. Expected: "
                    + string.Join(", ", expectedFragments)
                    + "; actual: " + string.Join(", ", actualFragments));

            var fragmentPaths = expectedFragments.Select(name => Path.Combine(fragmentDirectory, name));
            return string.Join(Environment.NewLine, new[] { facadePath }.Concat(fragmentPaths).Select(File.ReadAllText));
        }

        public static string ReadRos2ForUnityRuntimeSelectionSources()
        {
            return ReadRos2ForUnityRuntimeSelectionSources(RepositorySourceReaders.FindRequiredRepoRoot());
        }

        public static string ReadRos2ForUnityRuntimeSelectionSources(string root)
        {
            const string facade =
                "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeSelection.cs";
            var facadePath = Path.Combine(root, facade.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(facadePath))
                throw new FileNotFoundException("Missing R2FU runtime selection facade: " + facadePath, facadePath);

            var editorDirectory = Path.Combine(
                root,
                "Packages",
                "ros2", "dev.terun.ros2.native",
                "Editor");
            var expectedFragments = new[]
            {
                "Ros2ForUnityRuntimeSelection.Communication.cs",
                "Ros2ForUnityRuntimeSelection.Discovery.cs",
                "Ros2ForUnityRuntimeSelection.Manifest.cs",
                "Ros2ForUnityRuntimeSelection.RestartPolicy.cs",
            };
            var helperNames = new[]
            {
                "Ros2ForUnityEditorEnvironmentLease.cs",
            };
            if (!Directory.Exists(editorDirectory))
                throw new DirectoryNotFoundException("R2FU runtime selection directory was not found: " + editorDirectory);

            var actualFragments = Directory.GetFiles(editorDirectory, "Ros2ForUnityRuntimeSelection.*.cs", SearchOption.TopDirectoryOnly)
                .Select(path => Path.GetRelativePath(editorDirectory, path).Replace('\\', '/'))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            if (!expectedFragments.OrderBy(path => path, StringComparer.Ordinal).SequenceEqual(actualFragments, StringComparer.Ordinal))
                throw new InvalidDataException(
                    "R2FU runtime selection source set mismatch. Expected: "
                    + string.Join(", ", expectedFragments)
                    + "; actual: " + string.Join(", ", actualFragments));

            var helperPaths = helperNames.Select(name => Path.Combine(editorDirectory, name)).ToArray();
            foreach (var helperPath in helperPaths)
                if (!File.Exists(helperPath))
                    throw new FileNotFoundException("Missing R2FU runtime selection helper: " + helperPath, helperPath);

            var fragmentPaths = expectedFragments.Select(name => Path.Combine(editorDirectory, name));
            return string.Join(
                Environment.NewLine,
                new[] { facadePath }.Concat(fragmentPaths).Concat(helperPaths).Select(File.ReadAllText));
        }

        public static string ReadCameraPublisherSources()
        {
            var root = RepositorySourceReaders.FindRequiredRepoRoot();

            var dir = Path.Combine(
                root,
                "Packages",
                "backends", "dev.terun.foxglove",
                "Runtime",
                "Schemas",
                "Proto",
                "Publishers");
            if (!Directory.Exists(dir))
                throw new DirectoryNotFoundException("Camera publisher directory was not found.");

            var files = Directory.GetFiles(dir, "FoxgloveCameraPublisher*.cs")
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();

            var source = new StringBuilder();
            foreach (var file in files)
            {
                if (source.Length > 0)
                    source.Append(Environment.NewLine);
                source.Append(File.ReadAllText(file));
            }

            return source.ToString();
        }
        public static string ReadCameraPublisherEditorSources()
        {
            return ReadCameraPublisherEditorSources(RepositorySourceReaders.FindRequiredRepoRoot());
        }

        public static string ReadCameraPublisherEditorSources(string root)
        {
            var directory = Path.Combine(
                root,
                "Packages",
                "backends", "dev.terun.foxglove",
                "Editor",
                "Publishers");
            var fileNames = new[]
            {
                "FoxgloveCameraPublisherEditor.cs",
                "FoxgloveCameraPublisherEditor.Sections.cs",
                "FoxgloveCameraPublisherEditor.Paths.cs",
                "FoxgloveCameraPublisherEditor.Windows.cs",
            };
            var expected = new HashSet<string>(fileNames, StringComparer.Ordinal);
            var actual = Directory.GetFiles(
                    directory,
                    "FoxgloveCameraPublisherEditor*.cs",
                    SearchOption.TopDirectoryOnly)
                .Select(Path.GetFileName)
                .ToHashSet(StringComparer.Ordinal);
            if (!expected.SetEquals(actual))
                throw new InvalidDataException(
                    "Camera editor source set mismatch. Expected: "
                    + string.Join(", ", expected.OrderBy(name => name, StringComparer.Ordinal))
                    + "; actual: " + string.Join(", ", actual.OrderBy(name => name, StringComparer.Ordinal)));

            return string.Join(
                Environment.NewLine,
                fileNames.Select(name => File.ReadAllText(Path.Combine(directory, name))));
        }

        public static string ReadCursorBridgeSources()
        {
            return ReadCursorBridgeSources(RepositorySourceReaders.FindRequiredRepoRoot());
        }

        public static string ReadCursorBridgeSources(string root)
        {
            var directory = Path.Combine(
                root,
                "Tools",
                "foxglove-extensions",
                "unity-cursor-bridge",
                "src");
            var expected = new[]
            {
                "index.ts",
                "helpers.ts",
                "panel.ts",
                "panel_dom.ts",
            };
            var actualAll = Directory.GetFiles(directory, "*.ts", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(directory, path).Replace('\\', '/'))
                .ToHashSet(StringComparer.Ordinal);
            var knownTestFiles = new HashSet<string>(
                new[] { "index.test.ts" },
                StringComparer.Ordinal);
            var unexpectedTestFiles = actualAll
                .Where(name => name.EndsWith(".test.ts", StringComparison.OrdinalIgnoreCase)
                               && !knownTestFiles.Contains(name))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            if (unexpectedTestFiles.Length > 0)
                throw new InvalidDataException(
                    "Cursor bridge source set contains unknown test files: "
                    + string.Join(", ", unexpectedTestFiles));
            var actual = actualAll
                .Except(knownTestFiles, StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            if (!expected.OrderBy(name => name, StringComparer.Ordinal).SequenceEqual(actual, StringComparer.Ordinal))
                throw new InvalidDataException(
                    "Cursor bridge source set mismatch. Expected: "
                    + string.Join(", ", expected)
                    + "; actual: " + string.Join(", ", actual));

            return string.Join(
                Environment.NewLine,
                expected.Select(name => File.ReadAllText(Path.Combine(directory, name))));
        }
        public static string ReadManagedWsBackendSources()
        {
            var root = RepositorySourceReaders.FindRequiredRepoRoot();
            var transportRoot = Path.Combine(
                root,
                "Packages",
                "backends", "dev.terun.foxglove",
                "Runtime",
                "Transport",
                "WebSocket",
                "ManagedWsBackend");
            if (!Directory.Exists(transportRoot))
                throw new DirectoryNotFoundException("Managed WebSocket directory was not found.");

            var files = ManagedWsBackendSourceFileNames
                .Select(relativePath => Path.Combine(
                    transportRoot,
                    relativePath.Replace('/', Path.DirectorySeparatorChar)))
                .ToArray();
            foreach (var file in files)
                if (!File.Exists(file))
                    throw new FileNotFoundException("Missing Managed WebSocket source: " + file, file);

            var expectedFragments = new HashSet<string>(
                ManagedWsBackendSourceFileNames.Skip(1).Select(Path.GetFileName),
                StringComparer.Ordinal);
            var actualFragments = new HashSet<string>(
                Directory.GetFiles(transportRoot, "*.cs", SearchOption.TopDirectoryOnly)
                    .Select(Path.GetFileName)
                    .Where(name => !string.Equals(name, "ManagedWsBackend.cs", StringComparison.Ordinal)),
                StringComparer.Ordinal);
            if (!expectedFragments.SetEquals(actualFragments))
                throw new InvalidDataException("Managed WebSocket source fragment set does not match the expected files.");

            var source = new StringBuilder();
            foreach (var file in files)
            {
                if (source.Length > 0)
                    source.Append(Environment.NewLine);
                source.Append(File.ReadAllText(file));
            }

            return source.ToString();
        }
        public static string ReadRos2BridgeRuntimeSources()
            => ReadRos2BridgeRuntimeSources(RepositorySourceReaders.FindRequiredRepoRoot());
        public static string ReadRos2BridgeRuntimeSources(string root)
        {
            var runtimeRoot = Path.Combine(
                root,
                "Packages",
                "ros2", "dev.terun.ros2.bridge",
                "Runtime",
                "Ros2Bridge");
            var paths = Ros2BridgeRuntimeSourceFileNames
                .Select(relativePath => Path.Combine(
                    runtimeRoot,
                    relativePath.Replace('/', Path.DirectorySeparatorChar)))
                .ToArray();
            foreach (var path in paths)
                if (!File.Exists(path))
                    throw new FileNotFoundException("Missing ROS2 Bridge runtime source: " + path, path);

            var actualRootSiblings = Directory.GetFiles(
                    runtimeRoot,
                    "*.cs",
                    SearchOption.TopDirectoryOnly)
                .Where(path => !string.Equals(
                    Path.GetFullPath(path),
                    Path.GetFullPath(paths[0]),
                    StringComparison.OrdinalIgnoreCase))
                .Where(path => ContainsPartialClassDeclaration(path, "Ros2BridgeWorkerLease"))
                .Select(Path.GetFileName)
                .ToHashSet(StringComparer.Ordinal);
            if (actualRootSiblings.Count != 0)
                throw new InvalidDataException(
                    "ROS2 Bridge runtime root contains unregistered sibling partials: "
                    + string.Join(", ", actualRootSiblings.OrderBy(name => name, StringComparer.Ordinal)));

            var fragmentDirectory = Path.Combine(
                runtimeRoot,
                "Ros2BridgeWorkerLease");
            if (!Directory.Exists(fragmentDirectory))
                throw new DirectoryNotFoundException(
                    "ROS2 Bridge runtime directory was not found: " + fragmentDirectory);
            var expectedFragments = new HashSet<string>(
                paths.Skip(1)
                    .Select(path => Path.GetRelativePath(fragmentDirectory, path).Replace('\\', '/')),
                StringComparer.Ordinal);
            var actualFragments = Directory.GetFiles(
                    fragmentDirectory,
                    "*.cs",
                    SearchOption.AllDirectories)
                .Where(path => !string.Equals(
                    Path.GetFullPath(path),
                    Path.GetFullPath(paths[0]),
                    StringComparison.OrdinalIgnoreCase))
                .Select(path => Path.GetRelativePath(fragmentDirectory, path).Replace('\\', '/'))
                .ToHashSet(StringComparer.Ordinal);
            if (!expectedFragments.SetEquals(actualFragments))
                throw new InvalidDataException(
                    "ROS2 Bridge runtime source set mismatch. Expected: "
                    + string.Join(", ", expectedFragments.OrderBy(name => name, StringComparer.Ordinal))
                    + "; actual: "
                    + string.Join(", ", actualFragments.OrderBy(name => name, StringComparer.Ordinal)));

            var source = new StringBuilder();
            foreach (var path in paths)
            {
                if (source.Length > 0)
                    source.Append(Environment.NewLine);
                source.Append(File.ReadAllText(path));
            }
            return source.ToString();
        }
        public static string ReadRos2CustomCdrEmitterSources()
            => ReadRos2CustomCdrEmitterSources(RepositorySourceReaders.FindRequiredRepoRoot());
        public static string ReadRos2CustomCdrEmitterSources(string root)
        {
            var emitterRoot = Path.Combine(
                root,
                "Packages",
                "ros2", "dev.terun.ros2.bridge",
                "Editor",
                "Terun");
            var paths = Ros2CustomCdrEmitterSourceFileNames
                .Select(relativePath => Path.Combine(
                    emitterRoot,
                    relativePath.Replace('/', Path.DirectorySeparatorChar)))
                .ToArray();
            foreach (var path in paths)
                if (!File.Exists(path))
                    throw new FileNotFoundException(
                        "Missing ROS2 custom CDR emitter source: " + path,
                        path);

            var fragmentDirectory = Path.Combine(
                emitterRoot,
                "TerunBridgeSourceEmitter");
            var expectedFragments = new HashSet<string>(
                paths.Skip(1)
                    .Select(path => Path.GetRelativePath(fragmentDirectory, path).Replace('\\', '/')),
                StringComparer.Ordinal);
            var actualFragments = Directory.Exists(fragmentDirectory)
                ? new HashSet<string>(
                    Directory.GetFiles(
                        fragmentDirectory,
                        "*.cs",
                        SearchOption.AllDirectories)
                        .Select(path => Path.GetRelativePath(fragmentDirectory, path).Replace('\\', '/'))
                        .Where(name => !string.Equals(name, "TerunBridgeSourceEmitter.cs", StringComparison.Ordinal)),
                    StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
            if (!expectedFragments.SetEquals(actualFragments))
                throw new InvalidDataException(
                    "ROS2 custom CDR emitter source set does not match the expected files. Missing: "
                    + string.Join(
                        ", ",
                        expectedFragments
                            .Except(actualFragments)
                            .OrderBy(name => name, StringComparer.Ordinal))
                    + "; unexpected: "
                    + string.Join(
                        ", ",
                        actualFragments
                            .Except(expectedFragments)
                            .OrderBy(name => name, StringComparer.Ordinal)));

            var chunks = new List<string>
            {
                ReadRos2CustomCdrEmitterFacadeBody(paths[0]),
            };
            chunks.AddRange(
                paths.Skip(1).Select(ReadRos2CustomCdrEmitterFragmentBody));
            return string.Join(Environment.NewLine + Environment.NewLine, chunks)
                + Environment.NewLine
                + "    }"
                + Environment.NewLine
                + "}";
        }
        private static string ReadRos2CustomCdrEmitterFacadeBody(string path)
        {
            var lines = File.ReadAllLines(path);
            var end = FindRos2CustomCdrEmitterBodyEnd(lines, 0, path);
            return string.Join(Environment.NewLine, lines.Take(end));
        }
        private static string ReadRos2CustomCdrEmitterFragmentBody(string path)
        {
            var lines = File.ReadAllLines(path);
            var classLine = Array.FindIndex(
                lines,
                line => line.Contains(
                    "partial class TerunBridgeSourceEmitter",
                    StringComparison.Ordinal));
            if (classLine < 0)
                throw new InvalidDataException(
                    "ROS2 custom CDR emitter fragment class is missing: " + path);
            var openBrace = Array.FindIndex(
                lines,
                classLine,
                line => line.Trim() == "{");
            if (openBrace < 0 || lines.Length - openBrace < 3)
                throw new InvalidDataException(
                    "ROS2 custom CDR emitter fragment is too short: " + path);
            var end = FindRos2CustomCdrEmitterBodyEnd(lines, openBrace + 1, path);
            return string.Join(
                Environment.NewLine,
                lines.Skip(openBrace + 1).Take(end - openBrace - 1));
        }
        private static bool ContainsPartialClassDeclaration(string path, string className)
        {
            var source = File.ReadAllText(path);
            var directiveSymbols = CSharpSyntaxTree.ParseText(source).GetRoot()
                .DescendantNodes(descendIntoTrivia: true)
                .OfType<ConditionalDirectiveTriviaSyntax>()
                .SelectMany(directive => directive.Condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
                .Select(name => name.Identifier.ValueText)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            var allSymbols = new[]
                {
                    "UNITY_EDITOR",
                    "UNITY_EDITOR_WIN",
                    "UNITY_STANDALONE_WIN",
                }
                .Concat(directiveSymbols)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            const int maxEnumeratedSymbols = 12;
            if (allSymbols.Length > maxEnumeratedSymbols)
                throw new InvalidDataException(
                    "Too many preprocessor symbols to enumerate in " + path + ": " + allSymbols.Length);

            var symbolSets = new List<string[]>();
            var combinations = 1 << allSymbols.Length;
            for (var mask = 0; mask < combinations; mask++)
            {
                symbolSets.Add(
                    allSymbols
                        .Where((symbol, index) => (mask & (1 << index)) != 0)
                        .ToArray());
            }
            foreach (var symbols in symbolSets)
            {
                var options = CSharpParseOptions.Default.WithPreprocessorSymbols(symbols);
                if (ContainsPartialClassDeclaration(CSharpSyntaxTree.ParseText(source, options), className))
                    return true;
            }

            return false;
        }
        private static bool ContainsPartialClassDeclaration(SyntaxTree tree, string className)
            => tree.GetRoot()
                .DescendantNodes()
                .OfType<ClassDeclarationSyntax>()
                .Any(declaration =>
                    string.Equals(declaration.Identifier.ValueText, className, StringComparison.Ordinal)
                    && declaration.Modifiers.Any(modifier => modifier.IsKind(SyntaxKind.PartialKeyword)));
        private static int FindRos2CustomCdrEmitterBodyEnd(
            string[] lines,
            int minimumExclusive,
            string path)
        {
            var end = lines.Length;
            while (end > minimumExclusive && string.IsNullOrWhiteSpace(lines[end - 1]))
                end--;
            for (var brace = 0; brace < 2; brace++)
            {
                if (end <= minimumExclusive || lines[end - 1].Trim() != "}")
                    throw new InvalidDataException(
                        "ROS2 custom CDR emitter outer brace is missing: " + path);
                end--;
                while (end > minimumExclusive && string.IsNullOrWhiteSpace(lines[end - 1]))
                    end--;
            }
            return end;
        }
        public static string ReadMcapDataLoaderSources()
        {
            var root = RepositorySourceReaders.FindRequiredRepoRoot();

            var dir = Path.Combine(
                root,
                "Packages",
                "backends", "dev.terun.foxglove",
                "Runtime",
                "IO",
                "Mcap",
                "DataLoader");
            if (!Directory.Exists(dir))
                throw new DirectoryNotFoundException("MCAP DataLoader directory was not found.");

            var main = Path.Combine(dir, "McapDataLoader.cs");
            if (!File.Exists(main))
                throw new FileNotFoundException("Missing MCAP DataLoader facade.", main);

            var files = new[] { main }
                .Concat(Directory.GetFiles(dir, "McapDataLoader.*.cs")
                    .OrderBy(path => path, StringComparer.Ordinal))
                .ToArray();

            var source = new StringBuilder();
            foreach (var file in files)
            {
                if (source.Length > 0)
                    source.Append(Environment.NewLine);
                source.Append(File.ReadAllText(file));
            }

            return source.ToString();
        }
    }
}
