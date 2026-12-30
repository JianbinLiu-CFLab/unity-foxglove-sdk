// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

using Unity.FoxgloveSDK.UnitTests.Harness;
namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    public sealed class InstalledR2fuReleaseTests
    {
        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void InstalledRuntimeAgreesWithItsAdoptedRelease(string distro)
        {
            var packageName = $"dev.terun.ros2.runtime.{distro}.win64";
            var package = $"Packages/ros2/runtimes/{packageName}/";
            using var pkgJson = JsonDocument.Parse(TestSources.Text(package + "package.json"));
            Assert.Equal(packageName, pkgJson.RootElement.GetProperty("name").GetString());
            Assert.Equal($"r2fu-{distro}-win64", pkgJson.RootElement.GetProperty("unity2foxgloveRuntimeId").GetString());

            Assert.True(File.Exists(RepoPath($"Packages/ros2/dev.terun.ros2.native/Compliance/r2fu-{distro}-win64-runtime-inventory.json")));
            if (distro == "lyrical")
                Assert.True(File.Exists(RepoPath("Packages/ros2/dev.terun.ros2.native/Compliance/r2fu-lyrical-win64-runtime-notices.md")));

            using var adoption = JsonDocument.Parse(TestSources.Text(
                "Packages/ros2/dev.terun.ros2.native/Compliance/ros2-for-unity-adoption-manifest.json"));
            var record = adoption.RootElement.GetProperty("supportedRuntimePackages").EnumerateArray()
                .Single(entry => entry.GetProperty("packageName").GetString() == packageName);
            using var manifest = JsonDocument.Parse(TestSources.Text(package + "RuntimeSupport/runtime-manifest.json"));
            var runtime = manifest.RootElement;
            using var inventory = JsonDocument.Parse(TestSources.Text(package + runtime.GetProperty("inventoryFile").GetString()));
            var inputs = inventory.RootElement;
            Assert.Equal(distro, runtime.GetProperty("rosDistro").GetString());
            Assert.Equal($"r2fu-{distro}-win64", runtime.GetProperty("runtimeId").GetString());
            Assert.Equal(record.GetProperty("artifactSha256").GetString(), runtime.GetProperty("artifactSha256").GetString());
            Assert.Equal(record.GetProperty("artifactSha256").GetString(), inputs.GetProperty("sha256").GetString());
            Assert.Equal(record.GetProperty("artifactSize").GetInt64(), inputs.GetProperty("artifactSize").GetInt64());
            Assert.Equal(record.GetProperty("artifactSize").GetInt64(), runtime.GetProperty("artifactSize").GetInt64());
            var count = inputs.GetProperty("files").GetArrayLength();
            Assert.Equal(count, inputs.GetProperty("fileCount").GetInt32());
            Assert.Equal(count, record.GetProperty("inventoryFileCount").GetInt32());
            Assert.Equal(count, runtime.GetProperty("inventoryFileCount").GetInt32());

            var release = record.GetProperty("release");
            var installedRelease = runtime.GetProperty("release");
            foreach (var name in new[] { "releaseTag", "ros2ForUnitySha", "ros2csSha" })
                Assert.Equal(release.GetProperty(name).GetString(), installedRelease.GetProperty(name).GetString());
            var sources = package + "Runtime/Ros2ForUnity/";
            var inventoryHashes = inputs.GetProperty("files").EnumerateArray().ToDictionary(
                row => row.GetProperty("path").GetString(),
                row => row.GetProperty("sha256").GetString(),
                StringComparer.Ordinal);
            var sdk = XElement.Parse(TestSources.Text(sources + "metadata_ros2_for_unity.xml"));
            Assert.Equal(distro, (string)sdk.Element("ros2"));
            Assert.Equal(release.GetProperty("ros2ForUnitySha").GetString(), (string)sdk.Element("version").Element("sha"));
            Assert.Equal(release.GetProperty("releaseTag").GetString(), (string)sdk.Element("version").Element("desc"));
            foreach (var folder in new[] { "Plugins/", "Plugins/Windows/x86_64/" })
            {
                var native = XElement.Parse(TestSources.Text(sources + folder + "metadata_ros2cs.xml"));
                Assert.Equal(distro, (string)native.Element("ros2"));
                Assert.Equal(release.GetProperty("ros2csSha").GetString(), (string)native.Element("version").Element("sha"));
                Assert.Equal(release.GetProperty("releaseTag").GetString(), (string)native.Element("version").Element("desc"));
                var plugins = native.Element("plugins");
                Assert.Equal(".", (string)plugins.Attribute("root"));
                var files = plugins.Elements("file").Select(element => element.Value).ToArray();
                Assert.NotEmpty(files);
                var unique = files.ToHashSet(StringComparer.Ordinal);
                Assert.Equal(files.Length, (int)plugins.Attribute("runtime_file_count"));
                Assert.Equal(files.Length, unique.Count);
                Assert.All(files, file =>
                {
                    Assert.False(Path.IsPathRooted(file));
                    Assert.True(inventoryHashes.ContainsKey("Ros2ForUnity/Plugins/" + file), $"Missing inventory entry: {file}");
                    Assert.True(File.Exists(RepoPath(sources + "Plugins/" + file)), $"Missing plugin file: {file}");
                });
                if (distro == "jazzy")
                {
                    Assert.Contains("Windows/x86_64/rosidl_dynamic_typesupport_fastrtps.dll", unique);
                    Assert.Contains("Windows/x86_64/libcrypto-3-x64.dll", unique);
                    Assert.Contains("Windows/x86_64/libssl-3-x64.dll", unique);
                }
            }

            if (distro == "jazzy")
            {
                using var compliance = JsonDocument.Parse(TestSources.Text(
                    "Packages/ros2/dev.terun.ros2.native/Compliance/r2fu-jazzy-win64-runtime-inventory.json"));
                var complianceHashes = compliance.RootElement.GetProperty("files").EnumerateArray().ToDictionary(
                    row => row.GetProperty("path").GetString(),
                    row => row.GetProperty("sha256").GetString(),
                    StringComparer.Ordinal);
                foreach (var name in new[] { "libcrypto-3-x64.dll", "libssl-3-x64.dll" })
                {
                    var relative = "Windows/x86_64/" + name;
                    using var stream = File.OpenRead(RepoPath(sources + "Plugins/" + relative));
                    var actualHash = Convert.ToHexString(SHA256.HashData(stream));
                    Assert.True(complianceHashes.TryGetValue("Ros2ForUnity/Plugins/" + relative, out var expectedHash)
                                && string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase),
                        $"Compliance inventory SHA-256 mismatch for {relative}");
                }
            }

            var nativePluginRoot = RepoPath(sources + "Plugins/Windows/x86_64");
            var zenohPresent = File.Exists(Path.Combine(nativePluginRoot, "rmw_zenoh_cpp.dll"));
            Assert.Equal(distro == "lyrical", zenohPresent);

            var xmlWithAbsoluteWindowsPaths = Directory.GetFiles(RepoPath(package), "*.xml", SearchOption.AllDirectories)
                .Where(XmlContainsAbsoluteWindowsDrivePath)
                .ToArray();
            Assert.Empty(xmlWithAbsoluteWindowsPaths);

            var dllMetas = Directory.GetFiles(nativePluginRoot, "*.dll.meta", SearchOption.TopDirectoryOnly);
            Assert.True(dllMetas.Length > 900, $"{distro} expected > 900 native DLL metas, found {dllMetas.Length}.");
            Assert.Empty(dllMetas.Where(path => !NativePluginSupportsWin64(File.ReadAllLines(path))).Select(Path.GetFileName));

            if (distro == "humble")
            {
                foreach (var script in new[]
                {
                    "inspect_r2fu_runtime_artifact.py",
                    "build_r2fu_runtime_package.py",
                    "sync_r2fu_artifact_to_unity2foxglove.py",
                    "validate_r2fu_runtime_package.py",
                    "validate_ros2forunity_package.py",
                    "phase160_r2fu_humble_windows_build.py",
                })
                {
                    Assert.True(File.Exists(RepoPath("Scripts/ros2forunity/windows/humble/" + script)), script);
                }
            }

            if (distro == "lyrical")
            {
                foreach (var relative in new[]
                {
                    sources + "Plugins/Windows/x86_64/share/rmw_zenoh_cpp/config/DEFAULT_RMW_ZENOH_SESSION_CONFIG.json5",
                    sources + "StreamingAssets/Ros2ForUnity/share/rmw_zenoh_cpp/config/DEFAULT_RMW_ZENOH_SESSION_CONFIG.json5",
                })
                {
                    Assert.True(ZenohSessionDefaultsMatch(TestSources.Text(relative)), relative);
                }
            }
        }

        [Fact]
        public void NativePluginMetaCheckRejectsInvalidWin64Metadata()
        {
            var valid = new[]
            {
                "fileFormatVersion: 2",
                "PluginImporter:",
                "  platformData:",
                "  - first:",
                "      Editor: Editor",
                "    second:",
                "      enabled: 1",
                "      settings:",
                "        CPU: x86_64",
                "        OS: Windows",
                "  - first:",
                "      Standalone: Win64",
                "    second:",
                "      enabled: 1",
                "      settings:",
                "        CPU: x86_64",
            };
            Assert.True(NativePluginSupportsWin64(valid));
            Assert.False(NativePluginSupportsWin64(new[] { "TextScriptImporter:" }.Concat(valid).ToArray()));
            Assert.False(NativePluginSupportsWin64(valid.Select(l => l == "      enabled: 1" ? "      enabled: 0" : l).ToArray()));
            Assert.False(NativePluginSupportsWin64(valid.Select(l => l.Replace("x86_64", "ARM64", StringComparison.Ordinal)).ToArray()));
            Assert.False(NativePluginSupportsWin64(valid.Take(10).ToArray()));
            Assert.Throws<FormatException>(() => NativePluginSupportsWin64(valid.Concat(new[] { "fileFormatVersion: 2" }).ToArray()));
        }

        private static bool NativePluginSupportsWin64(string[] lines)
        {
            var root = StructuredYamlContract.ParseYamlMappingLines(lines);
            AssertNoDuplicateKeys(root);
            if (root.TryGetNode("TextScriptImporter", out _))
                return false;

            var platforms = root.GetMapping("PluginImporter")?.GetSequence("platformData");
            if (platforms == null)
                return false;

            var editor = false;
            var standalone = false;
            foreach (var item in platforms.Items.OfType<StructuredYamlMapping>())
            {
                var first = item.GetMapping("first");
                var second = item.GetMapping("second");
                var settings = second?.GetMapping("settings");
                if (first == null || second == null || settings == null
                    || second.GetScalar("enabled") != "1"
                    || settings.GetScalar("CPU") != "x86_64")
                    continue;

                editor |= first.GetScalar("Editor") == "Editor" && settings.GetScalar("OS") == "Windows";
                standalone |= first.GetScalar("Standalone") == "Win64";
            }

            return editor && standalone;
        }

        private static void AssertNoDuplicateKeys(StructuredYamlNode node)
        {
            if (node is StructuredYamlMapping map)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var entry in map.Entries)
                {
                    if (!seen.Add(entry.Key))
                        throw new FormatException("Duplicate YAML mapping key: " + entry.Key);
                    AssertNoDuplicateKeys(entry.Value);
                }
            }
            else if (node is StructuredYamlSequence seq)
            {
                foreach (var item in seq.Items)
                    AssertNoDuplicateKeys(item);
            }
        }

        private static bool ZenohSessionDefaultsMatch(string text)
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

        private static bool XmlContainsAbsoluteWindowsDrivePath(string xmlPath)
        {
            var doc = XDocument.Load(xmlPath);
            return doc.Descendants().Any(el =>
                (!el.HasElements && el.Value.Contains("D:\\", StringComparison.Ordinal))
                || el.Attributes().Any(attr => attr.Value.Contains("D:\\", StringComparison.Ordinal)));
        }

        private static string RepoPath(string relativePath)
            => Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
    }
}
