// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class SampleHotPathContractsTests
    {
        /// <summary>
        /// Verifies sample demos and ROS2 bridge sample controller keep hot-path UTF-8, Camera,
        /// wander-direction, capacity, and status snapshot caches.
        /// </summary>
        [Fact]
        public void SampleDemosAndBridgeControllerKeepCaches()
        {
            var setup = ParseTree("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs");
            var strictUtf8 = FindFieldDeclarator(setup, "StrictUtf8");
            var strictDecl = Assert.IsType<FieldDeclarationSyntax>(strictUtf8.Parent.Parent);
            Assert.Contains(strictDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(strictDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Contains(strictDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.Equal("UTF8Encoding", strictDecl.Declaration.Type.ToString());
            Assert.NotNull(strictUtf8.Initializer);
            Assert.True(SyntaxFactory.AreEquivalent(strictUtf8.Initializer.Value, SyntaxFactory.ParseExpression("new UTF8Encoding(false, true)")));
            Assert.True(HasCall(setup, "StrictUtf8.GetString", "payload", "0", "count"));

            var mouse = ParseTree("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/MouseDragCube.cs");
            VerifyInstanceField(mouse, "_camera", "Camera", SyntaxKind.PrivateKeyword);
            Assert.Contains(mouse.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_camera"
                    && a.Right.ToString() == "Camera.main");
            var mouseUpdate = FindMethod(mouse, "Update");
            Assert.Contains(mouseUpdate.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "cam" && v.Initializer?.Value.ToString() == "_camera");
            Assert.Contains(mouseUpdate.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_camera"
                    && a.Right.ToString() == "cam");

            var controller = ParseTree("Packages/backends/dev.terun.foxglove/Samples~/Virtual LiDAR Maze Demo/LidarMazeVehicleController.cs");
            Assert.True(HasCall(controller, "SetWanderDirection", "Vector3.forward"));
            Assert.True(HasCall(controller, "SetWanderDirection", "Quaternion.Euler(0f, angle, 0f) * _wanderDirection"));
            Assert.True(HasCall(controller, "SetWanderDirection", "Quaternion.Euler(0f, jitter, 0f) * _wanderDirection"));
            var autoWander = FindMethod(controller, "ComputeAutoWander");
            Assert.Contains(autoWander.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "worldVelocity"
                    && a.Right.ToString() == "_wanderDirection * _moveSpeed");

            foreach (var rel in new[]
            {
                "Unity2Foxglove/Assets/Scripts/PointCloud/PointCloudSmokeSource.cs",
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/DracoPointCloudFanoutSource.cs",
            })
            {
                var tree = ParseTree(rel);
                Assert.Contains(tree.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                        && a.Left.ToString() == "frame.Points.Capacity"
                        && a.Right.ToString() == "count");
            }

            var sampleCtrl = ParseTree("Packages/ros2/dev.terun.ros2.bridge/Samples~/Ros2BridgeSample/Scripts/Ros2BridgeSampleController.cs");
            VerifyInstanceField(sampleCtrl, "_lastProviderEnabled", "bool", SyntaxKind.PrivateKeyword);
            VerifyInstanceField(sampleCtrl, "_hasStatusSnapshot", "bool", SyntaxKind.PrivateKeyword);
            var updateStatus = sampleCtrl.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "UpdateStatusIfChanged"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                    && m.ReturnType.ToString() == "void"
                    && m.ParameterList.Parameters.Count == 2
                    && m.ParameterList.Parameters[0].Type?.ToString() == "Ros2BridgeStatsSnapshot"
                    && m.ParameterList.Parameters[0].Identifier.ValueText == "stats"
                    && m.ParameterList.Parameters[1].Type?.ToString() == "bool"
                    && m.ParameterList.Parameters[1].Identifier.ValueText == "providerEnabled");
            var ctrlUpdate = FindMethod(sampleCtrl, "Update");
            Assert.True(HasCall(ctrlUpdate, "UpdateStatusIfChanged", "stats", "_provider.isActiveAndEnabled"));
            Assert.Contains(updateStatus.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_status"
                    && a.Right is InterpolatedStringExpressionSyntax interp
                    && interp.ToString().StartsWith("$\"ROS2 Bridge Provider", StringComparison.Ordinal));
        }

        /// <summary>
        /// Verifies C# hot-path allocation and caching contracts for demo, ROS2 bridge sample,
        /// and OpenH264 probe publishers.
        /// </summary>
        [Fact]
        public void CSharpSampleAndProbeHotPathContractsHold()
        {
            var demoRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                demoRoots,
                "GetString",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Expression is ObjectCreationExpressionSyntax creation
                    && string.Equals(creation.Type.ToString(), "UTF8Encoding", StringComparison.Ordinal));

            var lidarRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Samples~/Virtual LiDAR Maze Demo/LidarMazeVehicleController.cs");
            var autoWander = lidarRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "ComputeAutoWander"))
                .ToArray();
            Assert.NotEmpty(autoWander);
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                autoWander,
                "normalized",
                node => node is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "_wanderDirection", StringComparison.Ordinal));

            var bridgeSampleRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.bridge/Samples~/Ros2BridgeSample/Scripts/Ros2BridgeSampleController.cs");
            var bridgeUpdates = bridgeSampleRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "Update"))
                .Where(m => m.ParameterList.Parameters.Count == 0)
                .ToArray();
            Assert.NotEmpty(bridgeUpdates);
            foreach (var update in bridgeUpdates)
            {
                Assert.False(
                    update.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(assign =>
                        string.Equals(assign.Left.ToString(), "_status", StringComparison.Ordinal)
                        && assign.Right is InterpolatedStringExpressionSyntax interp
                        && interp.Contents.Count > 0
                        && interp.Contents[0] is InterpolatedStringTextSyntax text
                        && text.TextToken.ValueText.StartsWith("ROS2 Bridge Provider", StringComparison.Ordinal)),
                    "Ros2BridgeSampleController.Update must not unconditionally format _status every frame.");
            }

            var probeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbePublisher.cs");
            var readbacks = probeRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "OnReadbackComplete"))
                .ToArray();
            Assert.NotEmpty(readbacks);
            RoslynNegativeContractAssert.AssertNoInvocation(readbacks, "ToArray");
            foreach (var method in readbacks)
            {
                Assert.False(
                    method.DescendantNodes().OfType<ArrayCreationExpressionSyntax>().Any(arr =>
                        string.Equals(arr.Type.ElementType.ToString(), "byte", StringComparison.Ordinal)
                        && arr.Type.RankSpecifiers.Any(rs =>
                            rs.Sizes.Any(s => string.Equals(s.ToString(), "i420Bytes", StringComparison.Ordinal)))),
                    "OpenH264ProbePublisher.OnReadbackComplete must reuse buffers instead of allocating new byte[i420Bytes].");
            }

            var ensures = probeRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "EnsureCaptureResources"))
                .ToArray();
            Assert.NotEmpty(ensures);
            RoslynNegativeContractAssert.AssertNoInvocation(
                ensures,
                "CopyFrom",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "_captureCamera", StringComparison.Ordinal));
        }

        private static void VerifyInstanceField(SyntaxNode root, string fieldName, string expectedType, params SyntaxKind[] requiredModifiers)
        {
            var declarator = FindFieldDeclarator(root, fieldName);
            var decl = Assert.IsType<FieldDeclarationSyntax>(declarator.Parent.Parent);
            Assert.Equal(expectedType, decl.Declaration.Type.ToString());
            Assert.DoesNotContain(decl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            foreach (var modifier in requiredModifiers)
                Assert.Contains(decl.Modifiers, m => m.IsKind(modifier));
        }

        private static bool HasCall(SyntaxNode root, string expressionText, params string[] expectedArgs)
        {
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText
                    && i.ArgumentList.Arguments.Count == expectedArgs.Length
                    && expectedArgs.Select((arg, idx) => i.ArgumentList.Arguments[idx].ToString() == arg).All(ok => ok));
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);
        }

        private static VariableDeclaratorSyntax FindFieldDeclarator(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);
        }

        private static CompilationUnitSyntax ParseTree(string relativePath)
        {
            return CSharpSyntaxTree.ParseText(File.ReadAllText(ResolveFile(relativePath))).GetCompilationUnitRoot();
        }

        private static string ResolveFile(string relativePath)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(candidate))
                    return candidate;
                dir = dir.Parent;
            }

            throw new FileNotFoundException($"Could not locate repository file '{relativePath}'.");
        }
    }
}
