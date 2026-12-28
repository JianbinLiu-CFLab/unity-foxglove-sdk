// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class R2fuSmokeLifecycleTests
    {
        [Theory]
        [InlineData("RViz2 Standard Visualization Acceptance/Phase128Rviz2TfLaserScanSmoke.cs")]
        [InlineData("RViz2 PointCloud2 Acceptance/Phase129Rviz2PointCloud2Smoke.cs")]
        [InlineData("RViz2 MarkerArray Acceptance/Phase130Rviz2MarkerArraySmoke.cs")]
        [InlineData("ROS2 Standard Message Expansion/Phase132StandardMessagesSmoke.cs")]
        public void SmokeSamplesReleaseBackgroundLeaseAndRetryEndpointsSeparately(string file)
        {
            foreach (var root in new[]
            {
                "Packages/dev.unity2foxglove.ros2forunity/Samples~",
                "Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1"
            })
            {
                var path = Path.Combine(TestSources.RepoRoot, root, file);
                var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(path),
                    CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR_WIN"));
                var sample = Assert.Single(tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>(),
                    type => type.Identifier.ValueText == Path.GetFileNameWithoutExtension(file));
                var methods = sample.Members.OfType<MethodDeclarationSyntax>().ToArray();
                var enable = Assert.Single(methods, method => method.Identifier.ValueText == "OnEnable");
                var disable = Assert.Single(methods, method => method.Identifier.ValueText == "OnDisable");
                Assert.Contains(enable.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    assignment => SyntaxFactory.AreEquivalent(assignment.Left, SyntaxFactory.ParseExpression("_runInBackgroundLease"))
                        && assignment.Right is InvocationExpressionSyntax acquire
                        && SyntaxFactory.AreEquivalent(acquire.Expression, SyntaxFactory.ParseExpression("RunInBackgroundLease.Acquire")));
                Assert.Contains(disable.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("_runInBackgroundLease.Release()")));

                AssertSmokeRetryGate(methods, "TryEnsureReady", "_readyInitializationBlocked", "_nextReadyRetryTime");
                AssertSmokeRetryGate(methods, "TryEnsurePostReadySetup", "_postReadyInitializationBlocked", "_nextPostReadyRetryTime");
                var warning = Assert.Single(methods, method => method.Identifier.ValueText == "WarnCleanupFailure");
                Assert.Contains(warning.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    call => SyntaxFactory.AreEquivalent(call.Expression, SyntaxFactory.ParseExpression("Debug.LogWarning")));
                var cleanup = Assert.Single(methods, method => method.Identifier.ValueText == "CleanupRuntime");
                Assert.Contains(cleanup.DescendantNodes().OfType<CatchClauseSyntax>(),
                    handler => handler.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(call =>
                        call.Expression is IdentifierNameSyntax name && name.Identifier.ValueText == "WarnCleanupFailure"));

                if (sample.Identifier.ValueText is "Phase129Rviz2PointCloud2Smoke" or "Phase130Rviz2MarkerArraySmoke")
                {
                    var check = Assert.Single(methods, method => method.Identifier.ValueText == "IsPackageRuntimeRoot");
                    var predicate = Assert.Single(check.DescendantNodes().OfType<ReturnStatementSyntax>());
                    Assert.True(SyntaxFactory.AreEquivalent(predicate.Expression, SyntaxFactory.ParseExpression(
                        "normalized.Contains(\"/packages/dev.unity2foxglove.ros2forunity.runtime.\") && normalized.Contains(\"/runtime/ros2forunity\") && !normalized.Contains(\"/unity2foxglove/assets/ros2forunity\")")));
                }
            }
        }

        private static void AssertSmokeRetryGate(MethodDeclarationSyntax[] methods, string name, string blocked, string deadline)
        {
            var update = Assert.Single(methods, method => method.Identifier.ValueText == "Update");
            Assert.Contains(update.DescendantNodes().OfType<IfStatementSyntax>(),
                gate => gate.Statement is ReturnStatementSyntax && SyntaxFactory.AreEquivalent(gate.Condition, SyntaxFactory.ParseExpression($"!{name}()")));
            var setup = Assert.Single(methods, method => method.Identifier.ValueText == name);
            var guard = Assert.IsType<IfStatementSyntax>(setup.Body.Statements.First());
            Assert.True(SyntaxFactory.AreEquivalent(guard.Condition, SyntaxFactory.ParseExpression($"{blocked} && Time.time < {deadline}")));
            var handler = Assert.Single(setup.DescendantNodes().OfType<CatchClauseSyntax>());
            var assignments = handler.DescendantNodes().OfType<AssignmentExpressionSyntax>().ToArray();
            Assert.Contains(assignments, item => SyntaxFactory.AreEquivalent(item, SyntaxFactory.ParseExpression($"{blocked} = true")));
            Assert.Contains(assignments, item => SyntaxFactory.AreEquivalent(item.Left, SyntaxFactory.ParseExpression(deadline))
                && item.Right is BinaryExpressionSyntax delay && delay.IsKind(SyntaxKind.AddExpression)
                && SyntaxFactory.AreEquivalent(delay.Left, SyntaxFactory.ParseExpression("Time.time")));
        }

        [Theory]
        [InlineData("ROS2 For Unity External Adapter/Phase110Ros2ForUnityStringSmoke.cs")]
        [InlineData("RViz2 Standard Visualization Acceptance/Phase128Rviz2TfLaserScanSmoke.cs")]
        [InlineData("RViz2 PointCloud2 Acceptance/Phase129Rviz2PointCloud2Smoke.cs")]
        [InlineData("RViz2 MarkerArray Acceptance/Phase130Rviz2MarkerArraySmoke.cs")]
        [InlineData("ROS2 Standard Message Expansion/Phase132StandardMessagesSmoke.cs")]
        [InlineData("Virtual LiDAR PointCloud2 Digital Twin/Phase138VirtualLidarPointCloud2Smoke.cs")]
        public void SmokeSamplesDisposePublishedRos2Messages(string file)
        {
            foreach (var root in new[]
            {
                "Packages/dev.unity2foxglove.ros2forunity/Samples~",
                "Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1"
            })
            {
                var path = Path.Combine(TestSources.RepoRoot, root, file);
                var tree = CSharpSyntaxTree.ParseText(
                    File.ReadAllText(path),
                    CSharpParseOptions.Default.WithPreprocessorSymbols(
                        "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                        "UNITY_EDITOR_WIN"));
                var sample = Assert.Single(
                    tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>(),
                    type => type.Identifier.ValueText == Path.GetFileNameWithoutExtension(file));
                var publishCalls = sample.DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Where(call =>
                        call.Expression is MemberAccessExpressionSyntax access
                        && access.Name.Identifier.ValueText is "Publish" or "TryPublish")
                    .ToArray();

                Assert.NotEmpty(publishCalls);
                foreach (var call in publishCalls)
                {
                    Assert.True(
                        call.ArgumentList.Arguments.Count >= 1,
                        $"{root}/{file}: publish call '{call}' must pass a message argument.");
                    var messageExpression = call.ArgumentList.Arguments[0].Expression;
                    var identifier = Assert.IsType<IdentifierNameSyntax>(messageExpression);
                    Assert.True(
                        IsDeclaredWithUsing(call, identifier.Identifier.ValueText),
                        $"{root}/{file}: published ROS 2 message '{identifier.Identifier.ValueText}' in '{call}' must be disposed with a using statement or using declaration.");
                }
            }
        }

        [Theory]
        [InlineData("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase106Ros2ForUnityAcceptance.cs")]
        [InlineData("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase109Ros2ForUnityStringSmoke.cs")]
        [InlineData("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase127R2FURealProjectSmoke.cs")]
        public void ManualAcceptanceRos2SmokeScriptsDisposePublishedMessages(string relativePath)
        {
            var path = Path.Combine(TestSources.RepoRoot, relativePath);
            var tree = CSharpSyntaxTree.ParseText(
                File.ReadAllText(path),
                CSharpParseOptions.Default.WithPreprocessorSymbols(
                    "UNITY_EDITOR",
                    "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                    "UNITY_EDITOR_WIN"));
            var publishCalls = tree.GetRoot()
                .DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .Where(call =>
                    call.Expression is MemberAccessExpressionSyntax access
                    && access.Name.Identifier.ValueText is "Publish" or "TryPublish")
                .ToArray();

            Assert.NotEmpty(publishCalls);
            foreach (var call in publishCalls)
            {
                Assert.True(
                    call.ArgumentList.Arguments.Count >= 1,
                    $"{relativePath}: publish call '{call}' must pass a message argument.");
                var identifier = Assert.IsType<IdentifierNameSyntax>(call.ArgumentList.Arguments[0].Expression);
                Assert.True(
                    IsDeclaredWithUsing(call, identifier.Identifier.ValueText),
                    $"{relativePath}: published ROS 2 message '{identifier.Identifier.ValueText}' in '{call}' must be disposed with a using statement or using declaration.");
            }
        }

        private static bool IsDeclaredWithUsing(SyntaxNode call, string variableName)
        {
            foreach (var ancestor in call.Ancestors())
            {
                if (ancestor is UsingStatementSyntax usingStatement
                    && usingStatement.Declaration?.Variables.Any(
                        variable => variable.Identifier.ValueText == variableName) == true)
                {
                    return true;
                }

                if (ancestor is BlockSyntax block)
                {
                    var precedingDeclaration = block.Statements
                        .OfType<LocalDeclarationStatementSyntax>()
                        .Where(statement =>
                            statement.Span.End <= call.SpanStart
                            && statement.Declaration.Variables.Any(
                                variable => variable.Identifier.ValueText == variableName))
                        .LastOrDefault();
                    if (precedingDeclaration != null)
                        return precedingDeclaration.UsingKeyword.IsKind(SyntaxKind.UsingKeyword);
                }

                if (ancestor is MethodDeclarationSyntax
                    or LocalFunctionStatementSyntax
                    or AnonymousFunctionExpressionSyntax)
                {
                    return false;
                }
            }

            return false;
        }
    }
}
