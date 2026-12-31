// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{
    public sealed class RosPackageDiscoveryContractsTests
    {
        [Theory]
        [InlineData("Packages/ros2/dev.terun.ros2.native/Samples~")]
        [InlineData("Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1")]
        public void VirtualLidarSampleExposesThePackedPointCloudBuilder(string samples)
        {
            const string name = "VirtualLidarPointCloud2MessageBuilder";
            var path = Path.Combine(TestSources.RepoRoot, samples, "Virtual LiDAR PointCloud2 Digital Twin", name + ".cs");
            var root = CSharpSyntaxTree.ParseText(File.ReadAllText(path), CSharpParseOptions.Default
                .WithPreprocessorSymbols("UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR_WIN")).GetRoot();
            var builder = Assert.Single(root.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                node => node.Identifier.ValueText == name);
            Assert.True(builder.Modifiers.Any(SyntaxKind.PublicKeyword) && builder.Modifiers.Any(SyntaxKind.StaticKeyword));
            Assert.Contains(builder.Members.OfType<MethodDeclarationSyntax>(), method => method.Identifier.ValueText == "Build"
                && method.Modifiers.Any(SyntaxKind.PublicKeyword) && method.Modifiers.Any(SyntaxKind.StaticKeyword)
                && SyntaxFactory.AreEquivalent(method.ReturnType, SyntaxFactory.ParseTypeName("sensor_msgs.msg.PointCloud2"))
                && SyntaxFactory.AreEquivalent(method.ParameterList.Parameters.First().Type, SyntaxFactory.ParseTypeName("PackedPointCloudFrame")));
        }

        [Theory]
        [InlineData("Unity2Foxglove/Assets/Ros2ForUnity/Plugins/sample.dll.meta", 0)]
        [InlineData("Unity2Foxglove/Assets/Ros2ForUnity.meta", 0)]
        [InlineData("Unity2Foxglove/Assets/Ros2ForUnityExtra.meta", 1)]
        public void LocalR2fuImportIgnoresOnlyThePackageAndItsMetadata(string path, int expected)
        {
            using var process = Process.Start(new ProcessStartInfo("git")
            {
                WorkingDirectory = TestSources.RepoRoot,
                UseShellExecute = false,
                CreateNoWindow = true,
                ArgumentList = { "-c", "core.excludesFile=", "check-ignore", "--no-index", "-q", "--", path }
            });
            Assert.True(process.WaitForExit(10000));
            Assert.Equal(expected, process.ExitCode);
        }
    }
}
