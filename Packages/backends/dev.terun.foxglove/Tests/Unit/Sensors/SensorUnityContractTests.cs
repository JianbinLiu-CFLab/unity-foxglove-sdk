// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Structural negative contracts for Unity-only IMU, LiDAR, Draco, and Camera MonoBehaviour hot paths.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    public sealed class SensorUnityContractTests
    {
        /// <summary>
        /// Enforces that DracoPointCloudNativeEncoder uses pooled XYZ buffers without allocating
        /// <c>new float[checked(pointCount * 3)]</c> or sizing output via <c>xyz.Length * sizeof(float)</c>.
        /// </summary>
        internal static void EnforceDracoEncoderPooledXyzContract()
        {
            var roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/PointCloud/DracoPointCloudNativeEncoder.cs");
            Assert.NotEmpty(roots);
            foreach (var root in roots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(), arr =>
                    string.Equals(arr.Type.ElementType.ToString(), "float", StringComparison.Ordinal)
                    && arr.Type.RankSpecifiers.Any(rs => rs.Sizes.Any(sz =>
                        SyntaxFactory.AreEquivalent(sz, SyntaxFactory.ParseExpression("checked(pointCount * 3)")))));
                Assert.DoesNotContain(root.DescendantNodes().OfType<BinaryExpressionSyntax>(), bin =>
                    bin.IsKind(SyntaxKind.MultiplyExpression)
                    && SyntaxFactory.AreEquivalent(bin.Left, SyntaxFactory.ParseExpression("xyz.Length"))
                    && SyntaxFactory.AreEquivalent(bin.Right, SyntaxFactory.ParseExpression("sizeof(float)")));
            }
        }

        [Fact]
        public void ImuAndLidarUnityKinematicsContractsHold()
        {
            var converter = ParseSingle("Packages/backends/dev.terun.foxglove/Runtime/Components/Utilities/CoordinateConverter.cs");
            var angularMethod = converter.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "UnityToFoxgloveAngularVelocity");
            Assert.Contains(
                angularMethod.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "UnityEngine.Vector3"
                     && o.ArgumentList != null
                     && o.ArgumentList.Arguments.Count == 3
                     && o.ArgumentList.Arguments[0].Expression.ToString() == "-angular.z"
                     && o.ArgumentList.Arguments[1].Expression.ToString() == "angular.x"
                     && o.ArgumentList.Arguments[2].Expression.ToString() == "-angular.y");

            var imuRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Imu/VirtualImu.cs");
            var createSamples = imuRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "CreateSample"))
                .ToArray();
            Assert.NotEmpty(createSamples);
            RoslynNegativeContractAssert.AssertNoInvocation(
                createSamples,
                "UnityToFoxglovePosition",
                inv => inv.ArgumentList.Arguments.Count == 1
                       && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "angularBody", StringComparison.Ordinal));

            var virtualImu = ParseSingle("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Imu/VirtualImu.cs");
            var createSample = virtualImu.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "CreateSample");
            Assert.Contains(
                createSample.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith("UnityToFoxgloveAngularVelocity", StringComparison.Ordinal)
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].Expression.ToString() == "angularBody");
            Assert.Contains(
                virtualImu.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "Update" && m.ParameterList.Parameters.Count == 0);

            var scheduler = ParseSingle("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs");
            Assert.Contains(
                scheduler.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "LidarScanTiming.AcquisitionOffsetSeconds"
                     && i.ArgumentList.Arguments.Any(a => a.ToString().Contains("timeOffset", StringComparison.Ordinal))
                     && i.ArgumentList.Arguments.Any(a => a.ToString().Contains("fixedDeltaTimeSeconds", StringComparison.Ordinal)));
        }

        [Fact]
        public void PointCloudAndLidarUnityHotPathNegativeContractsHold()
        {
            EnforceDracoEncoderPooledXyzContract();

            var dracoPubRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Draco.cs");
            foreach (var root in dracoPubRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<BinaryExpressionSyntax>(), bin =>
                    bin.IsKind(SyntaxKind.LogicalAndExpression)
                    && bin.Right.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().Any(inv =>
                        inv.Expression is IdentifierNameSyntax id
                        && string.Equals(id.Identifier.ValueText, "TryPublishComponentMessagePackDraco", StringComparison.Ordinal)));
            }

            var schedulerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs");
            foreach (var root in schedulerRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(), arr =>
                    string.Equals(arr.Type.ElementType.ToString(), "VirtualLidarPointData", StringComparison.Ordinal)
                    && arr.Type.RankSpecifiers.Any(rs => rs.Sizes.Any(sz =>
                        SyntaxFactory.AreEquivalent(sz, SyntaxFactory.ParseExpression("scanBuffers.EffectiveRayCount")))));
            }

            var lidarRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidar.cs");
            foreach (var root in lidarRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(), arr =>
                    string.Equals(arr.Type.ElementType.ToString(), "VirtualLidarPointData", StringComparison.Ordinal)
                    && arr.Type.RankSpecifiers.Any(rs => rs.Sizes.Any(sz =>
                        SyntaxFactory.AreEquivalent(sz, SyntaxFactory.ParseExpression("_scanBuffers.EffectiveRayCount")))));

                var consumeCalls = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Where(inv => inv.Expression is MemberAccessExpressionSyntax m
                                  && string.Equals(m.Name.Identifier.ValueText, "ConsumePendingScan", StringComparison.Ordinal))
                    .ToArray();
                Assert.NotEmpty(consumeCalls);
                foreach (var call in consumeCalls)
                    RoslynNegativeContractAssert.AssertNoInvocation(new[] { call }, "UseNativePointCloudSnapshotPath");
            }

            var pcPubRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            foreach (var root in pcPubRoots)
            {
                var packedCreations = root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                    .Where(c => c.ArgumentList != null
                                && c.ArgumentList.Arguments.Any(a =>
                                    a.Expression is LiteralExpressionSyntax lit
                                    && lit.IsKind(SyntaxKind.StringLiteralExpression)
                                    && lit.Token.ValueText.StartsWith("[Foxglove] PackedPointCloud native request replaced", StringComparison.Ordinal)))
                    .ToArray();
                Assert.NotEmpty(packedCreations);
                foreach (var creation in packedCreations)
                {
                    Assert.DoesNotContain(creation.ArgumentList.Arguments, a =>
                        SyntaxFactory.AreEquivalent(a.Expression, SyntaxFactory.ParseExpression("Debug.Log")));
                }
            }
        }

        [Fact]
        public void CameraAndLidarUnityNullSemanticsNegativeContractsHold()
        {
            var camPubRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs");
            foreach (var root in camPubRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<BinaryExpressionSyntax>(), bin =>
                    bin.IsKind(SyntaxKind.CoalesceExpression)
                    && SyntaxFactory.AreEquivalent(bin.Left, SyntaxFactory.ParseExpression("_captureResources.SourceCamera"))
                    && SyntaxFactory.AreEquivalent(bin.Right, SyntaxFactory.ParseExpression("GetComponent<Camera>()")));
            }

            var capResRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraCaptureResources.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(capResRoots, "_sourceCameraResolved");

            var camInfoRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraInfoPublisher.cs");
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                camInfoRoots,
                "orthographicSize",
                n => n is MemberAccessExpressionSyntax m && string.Equals(m.Expression.ToString(), "cam", StringComparison.Ordinal));
            foreach (var root in camInfoRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<VariableDeclaratorSyntax>(), v =>
                    string.Equals(v.Identifier.ValueText, "sourceCamera", StringComparison.Ordinal)
                    && v.Initializer != null
                    && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("ResolveSourceCamera()")));
            }

            var lidarRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidar.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(lidarRoots, "_activeConfiguration");
            foreach (var root in lidarRoots)
            {
                Assert.DoesNotContain(root.DescendantNodes().OfType<InvocationExpressionSyntax>(), inv =>
                {
                    var args = inv.ArgumentList.Arguments;
                    for (var i = 0; i + 1 < args.Count; i++)
                    {
                        if (string.Equals(args[i].Expression.ToString(), "_maxRangeMeters", StringComparison.Ordinal)
                            && string.Equals(args[i + 1].Expression.ToString(), "_syntheticIntensity", StringComparison.Ordinal))
                            return true;
                    }

                    return false;
                });
            }
        }

        private static CompilationUnitSyntax ParseSingle(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath)))
                .GetCompilationUnitRoot();
    }
}
