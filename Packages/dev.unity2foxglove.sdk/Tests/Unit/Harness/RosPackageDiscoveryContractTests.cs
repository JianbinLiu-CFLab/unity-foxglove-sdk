// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class RosPackageDiscoveryContractTests
    {
        [Theory]
        [InlineData("R2fuActiveRuntimeSelectorValidation")]
        [InlineData("R2fuHumbleRuntimePackageValidation")]
        [InlineData("R2fuJazzyRuntimeRefreshValidation")]
        [InlineData("R2fuLyricalRuntimePackageValidation")]
        public void RuntimePackageValidatorsResolveFromTheSharedRoot(string validator)
        {
            var runtime = Path.Combine(TestSources.RepoRoot, "Packages/dev.unity2foxglove.sdk/Tests/Runtime");
            var paths = Directory.GetFiles(Path.Combine(runtime, "Decomposed", validator), "*.cs", SearchOption.AllDirectories)
                .Append(Path.Combine(runtime, validator + ".cs"));
            var methods = paths.SelectMany(path => CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot()
                .DescendantNodes().OfType<ClassDeclarationSyntax>().Where(node => node.Identifier.ValueText == validator)
                .SelectMany(node => node.Members.OfType<MethodDeclarationSyntax>())).ToArray();
            var resolver = Assert.Single(methods, method => method.Identifier.ValueText == "RepoPath");
            var combine = Assert.IsType<InvocationExpressionSyntax>(resolver.ExpressionBody.Expression);
            Assert.True(SyntaxFactory.AreEquivalent(combine.Expression, SyntaxFactory.ParseExpression("Path.Combine")));
            var root = combine.ArgumentList.Arguments.First().Expression;
            Assert.True(SyntaxFactory.AreEquivalent(root, SyntaxFactory.ParseExpression("Phase16Validation.FindRepoRoot()"))
                || SyntaxFactory.AreEquivalent(root, SyntaxFactory.ParseExpression("PhaseValidationSourceHelpers.FindRequiredRepoRoot()")));
            Assert.DoesNotContain(methods.SelectMany(method => method.DescendantNodes().OfType<InvocationExpressionSyntax>()),
                call => call.ArgumentList.Arguments.Count >= 5
                    && SyntaxFactory.AreEquivalent(call.ArgumentList.Arguments.First().Expression,
                        SyntaxFactory.ParseExpression("AppContext.BaseDirectory"))
                    && call.ArgumentList.Arguments.Skip(1).Take(4)
                        .All(arg => arg.Expression is LiteralExpressionSyntax literal && literal.Token.ValueText == ".."));
        }

        [Theory]
        [InlineData("Packages/dev.unity2foxglove.ros2forunity/Samples~")]
        [InlineData("Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1")]
        public void VirtualLidarSampleExposesThePackedPointCloudBuilder(string samples)
        {
            const string name = "Phase138CPointCloud2MessageBuilder";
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
