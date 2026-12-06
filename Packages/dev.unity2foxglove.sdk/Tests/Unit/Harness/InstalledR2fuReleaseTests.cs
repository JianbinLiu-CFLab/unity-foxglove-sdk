// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class InstalledR2fuReleaseTests
    {
        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void InstalledRuntimeAgreesWithItsAdoptedRelease(string distro)
        {
            var packageName = $"dev.unity2foxglove.ros2forunity.runtime.{distro}.win64";
            var package = $"Packages/{packageName}/";
            using var adoption = JsonDocument.Parse(TestSources.Text(
                "Packages/dev.unity2foxglove.ros2forunity/Compliance/ros2-for-unity-adoption-manifest.json"));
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
                Assert.Equal(files.Length, (int)plugins.Attribute("runtime_file_count"));
                Assert.All(files, file => Assert.False(Path.IsPathRooted(file)));
            }
        }
    }
}
