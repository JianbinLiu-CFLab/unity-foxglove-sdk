// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class MazeDemoSensorContractTests
    {
        [Fact]
        public void MazeDemoBuilderAndBootstrapSensorUnitExtrinsicAndProfileContracts()
        {
            var editorPath = Path.Combine("Packages", "backends", "dev.terun.foxglove", "Samples~", "Virtual LiDAR Maze Demo", "Editor", "VirtualLidarMazeDemoSceneBuilder.cs");
            var bootstrapPath = Path.Combine("Packages", "backends", "dev.terun.foxglove", "Samples~", "Virtual LiDAR Maze Demo", "VirtualLidarMazeDemoBootstrap.cs");
            var vehiclePath = Path.Combine("Packages", "backends", "dev.terun.foxglove", "Samples~", "Virtual LiDAR Maze Demo", "LidarMazeVehicleController.cs");
            var importedSamplesRoot = Path.Combine(TestSources.RepoRoot, "Unity2Foxglove", "Assets", "Samples", "Unity2Foxglove SDK");
            var importedVersionDir = Assert.Single(
                Directory.GetDirectories(importedSamplesRoot),
                dir => File.Exists(Path.Combine(dir, "Virtual LiDAR Maze Demo", "VirtualLidarMazeDemoBootstrap.cs")));
            var importedEditorPath = Path.GetRelativePath(TestSources.RepoRoot, Path.Combine(importedVersionDir, "Virtual LiDAR Maze Demo", "Editor", "VirtualLidarMazeDemoSceneBuilder.cs"));
            var importedBootstrapPath = Path.GetRelativePath(TestSources.RepoRoot, Path.Combine(importedVersionDir, "Virtual LiDAR Maze Demo", "VirtualLidarMazeDemoBootstrap.cs"));

            var editorRoot = ParsePointCloudSourceFile(editorPath);
            var bootstrapRoot = ParsePointCloudSourceFile(bootstrapPath);
            var vehicleRoot = ParsePointCloudSourceFile(vehiclePath);
            var importedEditorRoot = ParsePointCloudSourceFile(importedEditorPath);
            var importedBootstrapRoot = ParsePointCloudSourceFile(importedBootstrapPath);

            // Phase 138H: Editor demo builder inverts child-to-sensor extrinsics and mounts SensorUnitProfile + PointCloudPublisher on Lidar-IMU-Unit.
            var editorInvocations = editorRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
            Assert.Contains(editorInvocations, call =>
                call.Expression is SimpleNameSyntax n && n.Identifier.ValueText == "ApplySensorChildTransform");
            Assert.Contains(editorInvocations, call =>
                call.Expression is SimpleNameSyntax n && n.Identifier.ValueText == "InvertExtrinsic"
                || call.Expression is MemberAccessExpressionSyntax ma && ma.Name.Identifier.ValueText == "InvertExtrinsic");

            Assert.Contains(vehicleRoot.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                ctor => ctor.Type.ToString() == "GameObject"
                     && ctor.ArgumentList?.Arguments.FirstOrDefault()?.Expression is LiteralExpressionSyntax lit
                     && lit.Token.ValueText == "Lidar-IMU-Unit");
            Assert.Contains(vehicleRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "BuildVehicle" && m.ParameterList.Parameters.Count == 3);

            Assert.Contains(editorInvocations, call =>
                SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("lidarImuUnit.gameObject.AddComponent<SensorUnitProfile>()")));
            Assert.Contains(editorInvocations, call =>
                SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("lidarImuUnit.gameObject.AddComponent<FoxglovePointCloudPublisher>()")));
            Assert.Contains(editorInvocations, call =>
                SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("SetField(publisher, \"_manager\", manager)")));
            Assert.DoesNotContain(editorInvocations, call =>
                SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("mgrGo.AddComponent<FoxglovePointCloudPublisher>()")));
            Assert.Contains(editorRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("sensorUnit.EffectiveLidarToSensor")));
            Assert.Contains(editorRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("sensorUnit.EffectiveImuToSensor")));
            Assert.Contains(editorInvocations, call =>
                SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("SetField(unitPub, \"_childFrameId\", \"os_sensor\")")));
            Assert.Contains(editorInvocations, call =>
                SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("SetField(lidarPub, \"_parentFrameId\", \"os_sensor\")")));
            Assert.Contains(editorInvocations, call =>
                SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("SetField(lidarPub, \"_childFrameId\", \"os_lidar\")")));
            Assert.Contains(editorInvocations, call =>
                SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("SetField(imuPub, \"_parentFrameId\", \"os_sensor\")")));
            Assert.Contains(editorInvocations, call =>
                SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("SetField(imuPub, \"_childFrameId\", \"os_imu\")")));
            Assert.DoesNotContain(editorInvocations, call =>
                SyntaxFactory.AreEquivalent(call.Expression, SyntaxFactory.ParseExpression("imuMount.transform.SetParent"))
                && call.ArgumentList.Arguments.FirstOrDefault()?.Expression is IdentifierNameSyntax id
                && id.Identifier.ValueText == "lidarMount");

            // Imported bootstrap resolves LidarTIlExtrinsic and emits os_sensor TF.
            Assert.Contains(importedBootstrapRoot.DescendantNodes().OfType<UsingDirectiveSyntax>(),
                u => u.Name.ToString() == "Unity.FoxgloveSDK.Sensors.Lidar");
            Assert.Contains(importedBootstrapRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                call => SyntaxFactory.AreEquivalent(call, SyntaxFactory.ParseExpression("SetPrivateField(sensorPublisher, \"_childFrameId\", \"os_sensor\")")));

            // Phase 138I: All 4 demo entry points default to the healthy OS-1-32 1024x10 profile.
            foreach (var demoRoot in new[] { editorRoot, importedEditorRoot, bootstrapRoot, importedBootstrapRoot })
            {
                AssertDefaultMazeProfileAst(demoRoot);
            }
        }

        private static void AssertDefaultMazeProfileAst(SyntaxNode root)
        {
            var literals = root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("OS-1-32", literals);
            Assert.Contains("1024x10", literals);

            var fieldSetters = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(call => call.Expression is SimpleNameSyntax n && n.Identifier.ValueText is "SetField" or "SetPrivateField"
                               && call.ArgumentList.Arguments.Count >= 3)
                .ToArray();

            Assert.Contains(fieldSetters, call =>
                MatchesMazeFieldSetter(call, "lidar", "_columnStep", "1"));
            Assert.Contains(fieldSetters, call =>
                MatchesMazeFieldSetter(call, "lidar", "_maxRaysPerScan", "0"));
            Assert.Contains(fieldSetters, call =>
                MatchesMazeFieldSetter(call, "publisher", "_maxPoints", "DefaultLidarPointCount")
                || MatchesMazeFieldSetter(call, "publisher", "_maxPoints", "32768"));
            Assert.Contains(fieldSetters, call =>
                MatchesMazeFieldSetter(call, "publisher", "_maxPackedBytes", "0"));
            Assert.Contains(fieldSetters, call =>
                call.ArgumentList.Arguments[0].Expression.ToString() == "lidar"
                && call.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax fieldLit
                && fieldLit.Token.ValueText == "_maxRaycastCommandsPerFixedUpdate"
                && call.ArgumentList.Arguments[2].Expression is LiteralExpressionSyntax numLit
                && numLit.IsKind(SyntaxKind.NumericLiteralExpression));

            var memberAccesses = root.DescendantNodes().OfType<MemberAccessExpressionSyntax>().ToArray();
            Assert.Contains(memberAccesses, ma =>
                SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("PointCloudOutputMode.Draco"))
                || SyntaxFactory.AreEquivalent(ma, SyntaxFactory.ParseExpression("PointCloudOutputMode.PackedPointCloud")));
        }

        private static bool MatchesMazeFieldSetter(InvocationExpressionSyntax call, string target, string fieldName, string valueExpr)
            => call.ArgumentList.Arguments[0].Expression.ToString() == target
               && call.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax fieldLit
               && fieldLit.Token.ValueText == fieldName
               && SyntaxFactory.AreEquivalent(call.ArgumentList.Arguments[2].Expression, SyntaxFactory.ParseExpression(valueExpr));

        private static SyntaxNode ParsePointCloudSourceFile(string relativePath)
            => ParseAbsolutePointCloudFile(Path.Combine(TestSources.RepoRoot, relativePath));

        private static SyntaxNode ParseAbsolutePointCloudFile(string absolutePath)
        {
            Assert.True(File.Exists(absolutePath), "Missing source file: " + absolutePath);
            var options = CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN");
            return CSharpSyntaxTree.ParseText(File.ReadAllText(absolutePath), options, absolutePath).GetRoot();
        }
    }
}
