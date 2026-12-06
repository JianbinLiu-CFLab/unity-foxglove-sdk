// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using NUnit.Framework;
using ROS2;
using UnityEditor;

namespace Unity2Foxglove.Tests.EditMode.Ros2ForUnity
{
    [Category("R2fuExecutorRace")]
    public sealed class R2fuWindowsPlayerImporterTests
    {
        [TestCase("ros2cs_core.dll")]
        [TestCase("Windows/x86_64/rcl.dll")]
        public void RuntimePluginIsEnabledForTheWindows64Player(string relativePath)
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(ROS2UnityCore).Assembly);
            Assert.That(package, Is.Not.Null);
            var path = $"Packages/{package.name}/Runtime/Ros2ForUnity/Plugins/{relativePath}";
            var importer = AssetImporter.GetAtPath(path) as PluginImporter;
            Assert.That(importer, Is.Not.Null, path);
            Assert.That(importer.GetCompatibleWithPlatform(BuildTarget.StandaloneWindows64), Is.True, path);
            Assert.That(importer.GetCompatibleWithPlatform(BuildTarget.StandaloneLinux64), Is.False, path);
        }
    }
}
