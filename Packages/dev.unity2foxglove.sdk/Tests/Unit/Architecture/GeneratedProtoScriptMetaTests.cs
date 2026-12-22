// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Unity import-shape checks for generated protobuf runtime scripts.

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{
    [Trait("Phase", "165")]
    [Trait("Domain", "Architecture")]
    public sealed class GeneratedProtoScriptMetaTests
    {
        private const int ExpectedGeneratedProtoScriptMetaCount = 49;

        [Fact]
        public void GeneratedProtoScriptsHaveUnityMonoImporterMetas()
        {
            var root = PathOf("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Generated");
            var metas = Directory.GetFiles(root, "*.cs.meta", SearchOption.AllDirectories)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();

            Assert.Equal(ExpectedGeneratedProtoScriptMetaCount, metas.Length);
            var scripts = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
                .Select(path => Path.GetFileName(path))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            var metaScripts = metas
                .Select(path => Path.GetFileName(path[..^5]))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(scripts, metaScripts);
            var generatedGuidSet = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var metaPath in metas)
            {
                var meta = Text(Relative(metaPath));
                Assert.True(HasValidUnityGuid(meta), Relative(metaPath) + " should have a valid Unity GUID.");
                Assert.True(HasTopLevelYamlKey(meta, "MonoImporter:"), Relative(metaPath) + " should use MonoImporter.");
                Assert.True(meta.EndsWith("\n", StringComparison.Ordinal), Relative(metaPath) + " should end with a newline for Unity YAML import.");
                Assert.True(generatedGuidSet.Add(GuidFromMeta(meta)), Relative(metaPath) + " should have a unique GUID.");
            }
            var assetRoots = new[]
            {
                Path.Combine(RepoRoot, "Packages"),
                Path.Combine(RepoRoot, "Unity2Foxglove", "Assets")
            };
            var allAssetMetaPaths = assetRoots
                .Where(Directory.Exists)
                .SelectMany(rootPath => Directory.EnumerateFiles(rootPath, "*.meta", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                .ToArray();
            var allAssetGuids = allAssetMetaPaths
                .Select(path => GuidFromMeta(File.ReadAllText(path)))
                .Where(guid => guid.Length > 0)
                .GroupBy(guid => guid, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
            Assert.All(generatedGuidSet, guid =>
                Assert.Equal(1, allAssetGuids[guid]));
        }

        [Fact]
        public void ReviewedRuntimeAndDemoScriptsHaveUnityMonoImporterMetas()
        {
            var metas = new[]
            {
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/SessionPlaybackHandler.cs.meta",
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Builders/PointCloudMessageBuilder.cs.meta",
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Registry/ProtobufSchemaRegistry.cs.meta",
                "Unity2Foxglove/Assets/Editor/FoxgloveBuild.cs.meta"
            };

            foreach (var metaPath in metas)
            {
                var meta = Text(metaPath);
                Assert.True(HasValidUnityGuid(meta), metaPath + " should have a valid Unity GUID.");
                Assert.True(HasTopLevelYamlKey(meta, "MonoImporter:"), metaPath + " should use MonoImporter.");
            }
        }

        [Fact]
        public void Ros2CdrGeneratedCodeLivesInLeafAssemblyOutsideRuntimeAndProtoCycles()
        {
            var protoGeneratedAsmdefPath = "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Generated/Unity.FoxgloveSDK.Proto.Generated.asmdef";
            var protoGeneratedAsmdef = Text(protoGeneratedAsmdefPath);
            var protoGeneratedAsmdefMeta = Text(protoGeneratedAsmdefPath + ".meta");
            var generatedAsmdefPath = "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Unity2Foxglove.Ros2Bridge.Generated.asmdef";
            var generatedAsmdefMetaPath = generatedAsmdefPath + ".meta";
            var generatedAsmdef = Text(generatedAsmdefPath);
            var generatedAsmdefMeta = Text(generatedAsmdefMetaPath);
            var runtimeAsmdef = Text("Packages/dev.unity2foxglove.sdk/Runtime/Unity.FoxgloveSDK.asmdef");
            var runtimeAssemblyInfo = Text("Packages/dev.unity2foxglove.sdk/Runtime/AssemblyInfo.cs");
            var protoAsmdef = Text("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Unity.FoxgloveSDK.Proto.asmdef");
            var registry = Text("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/DataLoader/McapDecodeRegistry.cs");
            var ros2Generated = Text("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2CdrGeneratedDeserializers.g.cs");
            var ros2TypedFactoryMeta = Text("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/McapRos2CdrTypedDecoderFactory.cs.meta");
            var ros2BridgePublisherMeta = Text("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgePublisher.cs.meta");

            VerifyAsmdefNameAndReferences(
                protoGeneratedAsmdef,
                "Unity.FoxgloveSDK.Proto.Generated",
                requiredReferences: Array.Empty<string>(),
                forbiddenReferences: Array.Empty<string>(),
                requireEmptyReferences: true);
            Assert.True(HasTopLevelYamlKey(protoGeneratedAsmdefMeta, "AssemblyDefinitionImporter:"));
            VerifyAsmdefNameAndReferences(
                generatedAsmdef,
                "Unity2Foxglove.Ros2Bridge.Generated",
                requiredReferences: new[] { "Unity.FoxgloveSDK", "Unity.FoxgloveSDK.Proto.Generated" },
                forbiddenReferences: new[] { "Unity.FoxgloveSDK.Proto" },
                requireEmptyReferences: false);
            Assert.True(HasTopLevelYamlKey(generatedAsmdefMeta, "AssemblyDefinitionImporter:"));
            Assert.DoesNotContain("Ros2", runtimeAssemblyInfo, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("\"Unity.FoxgloveSDK.Proto\"", runtimeAsmdef, StringComparison.Ordinal);
            Assert.DoesNotContain("\"Unity.FoxgloveSDK.Proto.Messages\"", runtimeAsmdef, StringComparison.Ordinal);
            Assert.Contains("\"Unity.FoxgloveSDK\"", protoAsmdef, StringComparison.Ordinal);
            Assert.Contains("\"Unity.FoxgloveSDK.Proto.Generated\"", protoAsmdef, StringComparison.Ordinal);
            Assert.DoesNotContain("\"Unity2Foxglove.Ros2Bridge.Generated\"", protoAsmdef, StringComparison.Ordinal);
            Assert.Contains("global::Foxglove.", ros2Generated, StringComparison.Ordinal);
            Assert.Contains("MonoImporter:", ros2TypedFactoryMeta, StringComparison.Ordinal);
            Assert.Contains("MonoImporter:", ros2BridgePublisherMeta, StringComparison.Ordinal);
            Assert.DoesNotContain("Ros2", registry, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(PathOf("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/McapRos2CdrTypedDecoderFactory.cs")));
            Assert.True(File.Exists(PathOf("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgePublisher.cs")));
            Assert.False(File.Exists(PathOf("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Generated/Messages/Unity.FoxgloveSDK.Proto.Messages.asmdef")));
            Assert.False(File.Exists(PathOf("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/DataLoader/McapRos2CdrTypedDecoderFactory.cs")));
            Assert.False(File.Exists(PathOf("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Ros2Bridge/Ros2BridgePublisher.cs")));
        }

        [Fact]
        public void FoxgloveManagerEditorPartialClassHasOneUnityLifecycleOwner()
        {
            var dir = PathOf("Packages/dev.unity2foxglove.sdk/Editor/Manager");
            var files = Directory.GetFiles(dir, "FoxgloveManagerEditor*.cs", SearchOption.TopDirectoryOnly)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            var onDisableOwners = files
                .Where(path => CountOccurrences(File.ReadAllText(path), "void OnDisable(") > 0)
                .Select(Relative)
                .ToArray();
            var main = Text("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");

            Assert.Equal(new[] { "Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs" }, onDisableOwners);
            Assert.Contains("_mcapReplayPreflight.Dispose();", main, StringComparison.Ordinal);
            Assert.DoesNotContain("Ros2Bridge", main, StringComparison.Ordinal);
        }

        [Fact]
        public void UnityEditorAssemblyCanCompileGeneratedSchemaAndCameraInspectorFoldouts()
        {
            var editorAsmdef = Text("Packages/dev.unity2foxglove.sdk/Editor/Unity.FoxgloveSDK.Editor.asmdef");
            var cameraEditor = Text("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");

            Assert.Contains("\"Unity.FoxgloveSDK.Proto.Generated\"", editorAsmdef, StringComparison.Ordinal);
            Assert.Contains("\"Provider Payload\"", cameraEditor, StringComparison.Ordinal);
            Assert.DoesNotContain("Ros2", cameraEditor, StringComparison.OrdinalIgnoreCase);
        }

        private static string PathOf(string relativePath)
            => Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static string Text(string relativePath)
        {
            if (string.Equals(
                    relativePath,
                    "Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs",
                    StringComparison.Ordinal))
                return Unity.FoxgloveSDK.UnitTests.Harness.TestSources.Text(relativePath);

            var path = PathOf(relativePath);
            Assert.True(File.Exists(path), relativePath + " not found.");
            return File.ReadAllText(path);
        }

        private static bool HasTopLevelYamlKey(string yaml, string key)
            => yaml.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
                .Any(line => string.Equals(line, key, StringComparison.Ordinal));

        private static void VerifyAsmdefNameAndReferences(
            string json,
            string expectedName,
            string[] requiredReferences,
            string[] forbiddenReferences,
            bool requireEmptyReferences)
        {
            using var doc = JsonDocument.Parse(json);
            Assert.True(doc.RootElement.TryGetProperty("name", out var nameProp));
            Assert.Equal(expectedName, nameProp.GetString());
            Assert.True(doc.RootElement.TryGetProperty("references", out var refsProp));
            Assert.Equal(JsonValueKind.Array, refsProp.ValueKind);
            var refs = refsProp.EnumerateArray().Select(item => item.GetString() ?? string.Empty).ToArray();
            if (requireEmptyReferences)
                Assert.Empty(refs);
            foreach (var req in requiredReferences)
                Assert.True(refs.Any(r => string.Equals(r, req, StringComparison.Ordinal)), $"Missing asmdef reference {req}");
            foreach (var forb in forbiddenReferences)
                Assert.False(refs.Any(r => string.Equals(r, forb, StringComparison.Ordinal)), $"Forbidden asmdef reference {forb}");
        }

        private static string Relative(string absolutePath)
            => Path.GetRelativePath(RepoRoot, absolutePath).Replace(Path.DirectorySeparatorChar, '/');

        private static string GuidFromMeta(string meta)
        {
            const string prefix = "guid:";
            foreach (var rawLine in meta.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var line = rawLine.Trim();
                if (line.StartsWith(prefix, StringComparison.Ordinal))
                    return line.Substring(prefix.Length).Trim();
            }
            return string.Empty;
        }

        private static bool HasValidUnityGuid(string meta)
        {
            const string prefix = "guid:";
            foreach (var rawLine in meta.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var line = rawLine.Trim();
                if (!line.StartsWith(prefix, StringComparison.Ordinal))
                    continue;

                var guid = line.Substring(prefix.Length).Trim();
                return guid.Length == 32 && guid.All(IsHex);
            }

            return false;
        }

        private static bool IsHex(char c)
            => (c >= '0' && c <= '9')
               || (c >= 'a' && c <= 'f')
               || (c >= 'A' && c <= 'F');

        private static int CountOccurrences(string text, string value)
        {
            var count = 0;
            var index = 0;
            while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += value.Length;
            }

            return count;
        }

        private static string RepoRoot
        {
            get
            {
                var dir = new DirectoryInfo(AppContext.BaseDirectory);
                while (dir != null)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                        || Directory.Exists(Path.Combine(dir.FullName, ".git"))
                        || File.Exists(Path.Combine(dir.FullName, ".git")))
                        return dir.FullName;

                    dir = dir.Parent;
                }

                throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
            }
        }
    }
}
