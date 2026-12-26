// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class SensorImuPointCloudAndDemoContractsTests
    {
        private static readonly string P43SpRepoRoot = P43SpFindRepoRoot();

        [Fact]
        public void MazeDemoSampleAndR2fuNativeBridgeContractsHold()
        {
            var sdkSamplesBase = P43SpPath("Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK");
            var versionDirs = Directory.GetDirectories(sdkSamplesBase)
                .Where(d => Directory.Exists(Path.Combine(d, "Virtual LiDAR Maze Demo")))
                .ToArray();
            Assert.Single(versionDirs);
            var versionName = Path.GetFileName(versionDirs[0]);
            var importedDemoRoot = "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK/" + versionName + "/Virtual LiDAR Maze Demo";

            var importedBootstrap = P43SpParse(importedDemoRoot + "/Phase138MazeDemoBootstrap.cs");
            var importedBuilder = P43SpParse(importedDemoRoot + "/Editor/Phase138MazeDemoSceneBuilder.cs");

            foreach (var tree in new[] { importedBootstrap, importedBuilder })
            {
                Assert.Contains(
                    tree.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                    l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == "CartCameraMount");
                Assert.Contains(
                    tree.DescendantNodes().OfType<IdentifierNameSyntax>(),
                    id => id.Identifier.ValueText == "FoxgloveCameraInfoPublisher");
                Assert.Contains(
                    tree.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                    l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == "_imagePublisher");
                Assert.Contains(
                    tree.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                    m => m.ToString() == "PointCloudOutputMode.Draco");
            }

            Assert.Contains(
                importedBootstrap.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "cartCameraMount.gameObject.SetActive"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.Contains(
                importedBootstrap.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.ToString() == "cameraGo.AddComponent<FoxgloveCameraPublisher>()");

            Assert.Contains(
                importedBuilder.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "cartCameraMount.SetActive"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.Contains(
                importedBuilder.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.ToString() == "camGo.AddComponent<FoxgloveCameraPublisher>()");

            var importedReadmePath = P43SpPath(importedDemoRoot + "/README.md");
            Assert.Contains(
                File.ReadLines(importedReadmePath),
                line => line.IndexOf("/unity/sensor/camera/camera_info", StringComparison.Ordinal) >= 0);

            var camMsgBuilder = CSharpSyntaxTree.ParseText(
                File.ReadAllText(P43SpPath("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityCameraMessageBuilder.cs")),
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY2FOXGLOVE_ROS2_FOR_UNITY")).GetCompilationUnitRoot();
            var copySingle = camMsgBuilder.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Copy" && m.ParameterList.Parameters.Count == 1);
            var valuesNullIf = copySingle.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(s => s.Condition.ToString() == "values == null");
            Assert.Contains(
                valuesNullIf.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(),
                r => r.Expression?.ToString() == "Array.Empty<double>()");
            Assert.Contains(
                camMsgBuilder.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "source == null || destination == null");

            var r2fuProvider = CSharpSyntaxTree.ParseText(
                File.ReadAllText(P43SpPath("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/FoxRunRos2TransportProvider.cs")),
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY2FOXGLOVE_ROS2_FOR_UNITY")).GetCompilationUnitRoot();
            Assert.Contains(
                r2fuProvider.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText == "R2FU routes are emitted as generated typed ROS2 bindings, not untyped byte payloads.");
            Assert.Contains(
                r2fuProvider.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "FoxRunTransportPublishResult.Rejected");

            var r2fuBinding = CSharpSyntaxTree.ParseText(
                File.ReadAllText(P43SpPath("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/FoxRunRos2CustomPublisherBinding.cs")),
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY2FOXGLOVE_ROS2_FOR_UNITY")).GetCompilationUnitRoot();
            var mappedNullIf = r2fuBinding.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(s => s.Condition.ToString() == "ReferenceEquals(mapped, null)");
            Assert.Contains(
                mappedNullIf.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>(),
                r => r.Expression?.IsKind(SyntaxKind.FalseLiteralExpression) == true);

            var pcPacked = P43SpParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.PackedPointCloud.cs");
            var publishCompleted = pcPacked.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "PublishCompletedPackedPointCloudPayload");
            Assert.Contains(
                publishCompleted.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "PublishPackedPointCloudFrameReady");

            var csproj = XDocument.Load(P43SpPath("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            Assert.Contains(
                csproj.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => string.Equals((string)e.Attribute("Include"), "Phase163_28Validation.cs", StringComparison.Ordinal));
        }

        [Fact]
        public void ImuSerializerQueueAndPointCloudBudgetVoxelContractsHold()
        {
            var imuBuilder = P43SpParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Builders/ImuMessageBuilder.cs");
            Assert.Contains(
                imuBuilder.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(),
                a => a.Type.ElementType.ToString() == "byte"
                    && a.Type.RankSpecifiers.Any(r => r.Sizes.Any(s => s.ToString().StartsWith("ComputeSerializedSize", StringComparison.Ordinal))));
            Assert.Contains(
                imuBuilder.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith("CheckNoSpaceLeft", StringComparison.Ordinal));

            var virtualImu = P43SpParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Imu/VirtualImu.cs");
            Assert.Contains(
                virtualImu.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ImuMessageBuilder.Serialize");
            var imuIds = virtualImu.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Select(id => id.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("ImuOrientationCovariance", imuIds);
            Assert.Contains("ImuAngularVelocityCovariance", imuIds);
            Assert.Contains("ImuLinearAccelerationCovariance", imuIds);
            Assert.Contains(
                virtualImu.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "ImuSampleQueue.MinCapacity");

            var imuQueue = P43SpParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Imu/ImuSampleQueue.cs");
            Assert.Contains(
                imuQueue.DescendantNodes().OfType<StructDeclarationSyntax>(),
                s => s.Identifier.ValueText == "ImuSample"
                    && P43SpHasExactMods(s, SyntaxKind.InternalKeyword, SyntaxKind.ReadOnlyKeyword));
            var queueClass = imuQueue.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "ImuSampleQueue");
            Assert.True(P43SpHasExactMods(queueClass, SyntaxKind.InternalKeyword, SyntaxKind.SealedKeyword));
            Assert.Contains(
                queueClass.Members.OfType<FieldDeclarationSyntax>(),
                f => P43SpHasExactMods(f, SyntaxKind.InternalKeyword, SyntaxKind.ConstKeyword)
                    && f.Declaration.Type.ToString() == "int"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "MinCapacity"
                        && v.Initializer?.Value.ToString() == "8"));

            var pcMain = P43SpParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            var pcRaw = P43SpParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Raw.cs");
            var pcReducer = P43SpParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudQoSReducer.cs");

            var pcFields = pcMain.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .Select(v => v.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("_voxelSizeMeters", pcFields);
            Assert.Contains("_maxPoints", pcFields);
            Assert.Contains("_maxPackedBytes", pcFields);
            Assert.Contains(
                pcMain.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_qosReducer.PrepareFrameForQoS");
            var dracoIf = pcMain.DescendantNodes().OfType<IfStatementSyntax>()
                .Where(s => s.Condition.ToString() == "_outputMode == PointCloudOutputMode.Draco")
                .ToList();
            Assert.Contains(
                dracoIf,
                s => s.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(i => i.Expression.ToString() == "PublishDracoFrame"
                        && i.ArgumentList.Arguments.Count == 2
                        && i.ArgumentList.Arguments[0].Expression.ToString() == "frame"
                        && i.ArgumentList.Arguments[1].Expression.ToString() == "unixNs"));

            Assert.Contains(
                pcReducer.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "PointCloudSamplingMode.VoxelGrid");
            Assert.Contains(
                pcReducer.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith("BuildVoxelSampleIndices", StringComparison.Ordinal));
            Assert.Contains(
                pcReducer.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "PointCloudQoS.ComputeEffectivePointBudget");

            var publishRaw = pcRaw.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "PublishRawFrame");
            Assert.Contains(
                publishRaw.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "PointCloudMessageBuilder.CreateProtobuf"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "frame");
            Assert.Contains(
                publishRaw.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "protobufMessage.ToByteArray");
            Assert.Contains(
                publishRaw.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "PointCloudMessageBuilder.CreateJson"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "frame");

            var pcBuilder = P43SpParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Builders/PointCloudMessageBuilder.cs");
            Assert.Contains(
                pcBuilder.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "MaxPackedDataBytes");
            var packedBuilder = P43SpParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/PointCloud/PointCloudPackedDataBuilder.cs");
            Assert.Contains(
                packedBuilder.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "ValidatePackedDataBudget");

            var mgrPub = P43SpParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");
            var registerCall = mgrPub.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(i => i.Expression.ToString() == "_runtime.RegisterSchemaChannel")
                .OrderBy(i => i.SpanStart)
                .First();
            var cacheAssign = mgrPub.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Where(a => a.Left.ToString() == "_channelCache[key]" && a.SpanStart > registerCall.SpanStart)
                .ToList();
            Assert.NotEmpty(cacheAssign);
        }

        private static bool P43SpHasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
        {
            var actual = member.Modifiers.Select(m => m.Kind()).OrderBy(k => k).ToArray();
            return actual.SequenceEqual(expected.OrderBy(k => k));
        }

        private static string P43SpPath(string relativePath)
            => Path.Combine(P43SpRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static SyntaxNode P43SpParse(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(P43SpPath(relativePath))).GetRoot();

        private static string P43SpFindRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }

            throw new DirectoryNotFoundException("Repository root not found.");
        }
    }
}
