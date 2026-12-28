// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, RViz YAML, and csproj XML structural contracts for Phase 128, 129, and 130 RViz2 acceptance kits.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class RvizAcceptanceKitStructuralContractTests
    {
        private const string ScriptContractTestPath = "Scripts/smoke/ros2/regression_checks/test_rviz_and_r2fu_script_contracts.py";
        private const string ScriptContractTestModule = "Scripts.smoke.ros2.regression_checks.test_rviz_and_r2fu_script_contracts";
        private const string ScriptContractTestSha256 = "12faf95d5edffc1bbae6e9fdf2c7ae3a0d4dca747485cde6f29f815ffbce1eee";
        private const string SampleAndRvizV1ScriptTestPath = "Scripts/smoke/ros2/regression_checks/test_sample_and_rviz_v1_script_contracts.py";
        private const string SampleAndRvizV1ScriptTestModule = "Scripts.smoke.ros2.regression_checks.test_sample_and_rviz_v1_script_contracts";
        private const string SampleAndRvizV1ScriptTestSha256 = "89cdb00450e5c8148d53da1316d9729337b93a29f3a7f905c011863ff50cf46f";

        private static readonly string[] UnguardedR2fuTokens =
        {
            "ROS2",
            "ROS2UnityComponent",
            "ROS2Node",
            "IPublisher",
            "ISubscription",
            "tf2_msgs",
            "sensor_msgs",
            "std_msgs",
            "geometry_msgs",
            "nav_msgs",
            "visualization_msgs",
            "builtin_interfaces"
        };

        [Fact]
        public void Phase129PointCloud2AcceptanceKitContracts()
        {
            const string smokePath = "Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 PointCloud2 Acceptance/Phase129Rviz2PointCloud2Smoke.cs";
            AssertDisabledRos2Modes(smokePath, forbidQosAndClock: true, checkNoSyntheticViolations: true);
            var smokePlayer = ParseRvizSampleCSharp(smokePath, SampleParseMode.WindowsPlayer);
            AssertNoIdentifierToken(smokePlayer, "UnityEditor");
            AssertNoSyntheticViolations(smokePlayer);
            var player129Endpoints = GetMethod(Assert.Single(smokePlayer.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Phase129Rviz2PointCloud2Smoke"), "EnsureEndpoints");
            AssertCreatePublisher(player129Endpoints, "_tfPublisher", "tf2_msgs.msg.TFMessage", "TfTopic");
            AssertCreatePublisher(player129Endpoints, "_pointCloudPublisher", "sensor_msgs.msg.PointCloud2", "PointsTopic");

            var smokeRoot = ParseRvizSampleCSharp(smokePath, SampleParseMode.WindowsEditor);
            AssertHasFeatureDefineDirective(smokeRoot, "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var smokeClass = Assert.Single(smokeRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Phase129Rviz2PointCloud2Smoke");

            AssertConstString(smokeClass, "NodeName", "unity2foxglove_phase129_pointcloud2");
            AssertConstString(smokeClass, "TfTopic", "/tf");
            AssertConstString(smokeClass, "PointsTopic", "/points");
            AssertConstString(smokeClass, "FrameMap", "map");
            AssertConstString(smokeClass, "FrameBaseLink", "base_link");
            AssertConstString(smokeClass, "FramePointCloudSensor", "point_cloud_sensor");
            AssertConstNumeric(smokeClass, "DefaultPointCount", 1000);
            AssertConstNumeric(smokeClass, "DefaultColumns", 50);
            AssertConstNumeric(smokeClass, "DefaultSpacingMeters", 0.08f);
            AssertConstNumeric(smokeClass, "DefaultWaveHeightMeters", 0.35f);

            var createTf = GetMethod(smokeClass, "CreateTfMessage");
            AssertInitializerAssignment(createTf, "TransformStamped", "Child_frame_id", "FrameBaseLink");
            AssertInitializerAssignment(createTf, "TransformStamped", "Child_frame_id", "FramePointCloudSensor");

            var ensureComp = GetMethod(smokeClass, "EnsureRos2UnityComponent");
            AssertGenericInvocation(ensureComp, "GetComponent", "ROS2UnityComponent");
            AssertGenericInvocation(ensureComp, "AddComponent", "ROS2UnityComponent");
            AssertInvokedMethod(GetMethod(smokeClass, "TryEnsureReady"), "Ok");

            var ensureEndpoints = GetMethod(smokeClass, "EnsureEndpoints");
            AssertCreatePublisher(ensureEndpoints, "_tfPublisher", "tf2_msgs.msg.TFMessage", "TfTopic");
            AssertCreatePublisher(ensureEndpoints, "_pointCloudPublisher", "sensor_msgs.msg.PointCloud2", "PointsTopic");
            AssertNoIdentifierToken(smokeClass, "QualityOfServiceProfile");

            var createFrame = GetMethod(smokeClass, "CreateSyntheticFrame");
            AssertInitializerAssignment(createFrame, "PointCloudFrame", "FrameId", "FramePointCloudSensor");
            Assert.Contains(createFrame.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(), oc => oc.Type.ToString() == "PointCloudPoint");
            Assert.Contains(createFrame.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "Intensity"
                     && a.Right.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(
                         b => b.IsKind(SyntaxKind.DivideExpression)
                              && b.Left.ToString() == "index"
                              && b.Right is CastExpressionSyntax denomCast
                              && denomCast.Type.ToString() == "float"
                              && UnwrapParens(denomCast.Expression) is BinaryExpressionSyntax sub
                              && sub.IsKind(SyntaxKind.SubtractExpression)
                              && sub.Left.ToString() == "count"
                              && sub.Right.ToString() == "1"));
            AssertInvokedMethod(GetMethod(smokeClass, "PublishIfDue"), "Build", receiver: "Phase129PointCloud2MessageBuilder");
            AssertNoSyntheticViolations(smokeClass);

            var createStamp = GetMethod(smokeClass, "CreateStamp");
            Assert.Contains(createStamp.DescendantNodes().OfType<CastExpressionSyntax>(),
                c => c.Type.ToString() == "int" && c.Expression.ToString() == "Math.Floor(totalSeconds)");
            Assert.NotNull(GetMethod(smokeClass, "CreateUnixNanoseconds"));
            AssertNoUintSecCast(smokeClass);
            AssertNoStringLiteral(smokeClass, "/clock");
            AssertHasCommentContaining(smokeRoot, "ROS2 Time.sec is int32");
            AssertHasCommentContaining(smokeRoot, "Y2038");

            foreach (var field in new[]
                     {
                         "_publishedTfCount", "_publishedPointCloudCount", "_pointCount", "_pointStep",
                         "_rowStep", "_runtimeRoot", "_runtimeRootIsPackage", "_assetRuntimePresent",
                         "_lastError", "_warnedMissingStartExecutor"
                     })
            {
                AssertFieldExists(smokeClass, field);
            }

            AssertHasStringLiteralContaining(smokeClass, "StartExecutor reflection hook was not found");
            AssertHasStringLiteralContaining(smokeClass, "Import ROS2 For Unity");

            const string builderPath = "Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 PointCloud2 Acceptance/Phase129PointCloud2MessageBuilder.cs";
            AssertDisabledRos2Modes(builderPath, forbidQosAndClock: false, checkNoSyntheticViolations: false);
            var builderPlayer = ParseRvizSampleCSharp(builderPath, SampleParseMode.WindowsPlayer);
            AssertNoIdentifierToken(builderPlayer, "UnityEditor");
            Assert.NotNull(GetMethod(Assert.Single(builderPlayer.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Phase129PointCloud2MessageBuilder"), "Build"));

            var builderRoot = ParseRvizSampleCSharp(builderPath, SampleParseMode.WindowsEditor);
            AssertHasFeatureDefineDirective(builderRoot, "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var builderClass = Assert.Single(builderRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Phase129PointCloud2MessageBuilder");

            AssertConstNumeric(builderClass, "PointFieldInt8", (byte)1);
            AssertConstNumeric(builderClass, "PointFieldUint8", (byte)2);
            AssertConstNumeric(builderClass, "PointFieldInt16", (byte)3);
            AssertConstNumeric(builderClass, "PointFieldUint16", (byte)4);
            AssertConstNumeric(builderClass, "PointFieldInt32", (byte)5);
            AssertConstNumeric(builderClass, "PointFieldUint32", (byte)6);
            AssertConstNumeric(builderClass, "PointFieldFloat32", (byte)7);
            AssertConstNumeric(builderClass, "PointFieldFloat64", (byte)8);

            var build = GetMethod(builderClass, "Build");
            Assert.Contains(build.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "Build")
                     && i.Expression.ToString() == "PointCloudPackedDataBuilder.Build"
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].ToString() == "frame");
            Assert.Contains(build.DescendantNodes().OfType<CheckedExpressionSyntax>(),
                c => c.Expression is CastExpressionSyntax cast && cast.Type.ToString() == "uint" && cast.Expression.ToString() == "frame.Points.Count");
            Assert.Contains(build.DescendantNodes().OfType<CheckedExpressionSyntax>(),
                c => c.Expression is BinaryExpressionSyntax bin && bin.IsKind(SyntaxKind.MultiplyExpression)
                     && bin.Left.ToString() == "pointStep" && bin.Right.ToString() == "width");
            Assert.Contains(build.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression) && b.Left.ToString() == "packed.Data.Length" && b.Right.ToString() == "rowStep");
            AssertInitializerAssignment(build, "PointCloud2", "Height", "1u");
            AssertInitializerAssignment(build, "PointCloud2", "Width", "width");
            AssertInitializerAssignment(build, "PointCloud2", "Is_bigendian", "false");
            AssertInitializerAssignment(build, "PointCloud2", "Point_step", "pointStep");
            AssertInitializerAssignment(build, "PointCloud2", "Row_step", "rowStep");
            AssertInitializerAssignment(build, "PointCloud2", "Data", "packed.Data");
            AssertInitializerAssignment(build, "PointCloud2", "Is_dense", "true");

            AssertInitializerAssignment(GetMethod(builderClass, "CreateFields"), "PointField", "Count", "1u");

            var mapDatatype = GetMethod(builderClass, "MapDatatype");
            var switchStmt = Assert.Single(mapDatatype.DescendantNodes().OfType<SwitchStatementSyntax>());
            foreach (var pair in new[]
                     {
                         ("PointCloudPackedNumericType.Int8", "PointFieldInt8"),
                         ("PointCloudPackedNumericType.Uint8", "PointFieldUint8"),
                         ("PointCloudPackedNumericType.Int16", "PointFieldInt16"),
                         ("PointCloudPackedNumericType.Uint16", "PointFieldUint16"),
                         ("PointCloudPackedNumericType.Int32", "PointFieldInt32"),
                         ("PointCloudPackedNumericType.Uint32", "PointFieldUint32"),
                         ("PointCloudPackedNumericType.Float32", "PointFieldFloat32"),
                         ("PointCloudPackedNumericType.Float64", "PointFieldFloat64")
                     })
            {
                var section = Assert.Single(switchStmt.Sections, s => s.Labels.OfType<CaseSwitchLabelSyntax>().Any(l => l.Value.ToString() == pair.Item1));
                Assert.Contains(section.Statements.OfType<ReturnStatementSyntax>(), r => r.Expression?.ToString() == pair.Item2);
            }

            var defaultSection = Assert.Single(switchStmt.Sections, s => s.Labels.OfType<DefaultSwitchLabelSyntax>().Any());
            var throwStmt = Assert.Single(defaultSection.Statements.OfType<ThrowStatementSyntax>());
            var thrown = Assert.IsType<ObjectCreationExpressionSyntax>(throwStmt.Expression);
            Assert.Equal("NotSupportedException", thrown.Type.ToString());
            var msgArg = Assert.IsType<BinaryExpressionSyntax>(Assert.Single(thrown.ArgumentList.Arguments).Expression);
            Assert.True(msgArg.IsKind(SyntaxKind.AddExpression));
            Assert.Equal("type", msgArg.Right.ToString());
            Assert.True(msgArg.Left is LiteralExpressionSyntax lit && lit.Token.ValueText == "Unsupported PointCloud packed numeric type: ");
            Assert.DoesNotContain(builderClass.DescendantNodes().OfType<CastExpressionSyntax>(),
                c => (c.Type.ToString() == "byte" || c.Type.ToString() == "int") && c.Expression.ToString() == "field.Type");

            var rviz = ParseRvizConfig("Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 PointCloud2 Acceptance/rviz2_phase129_pointcloud2.rviz");
            Assert.Equal("map", rviz.FixedFrame);
            Assert.Contains(rviz.Displays, d => d.Class == "rviz_default_plugins/TF" && d.TopicValue == "/tf");
            Assert.Contains(rviz.Displays, d => d.Class == "rviz_default_plugins/PointCloud2" && d.TopicValue == "/points");
            AssertRvizForbids(rviz, "MarkerArray", "CameraInfo", "rviz_default_plugins/Image", "sensor_msgs/msg/Image", "MCAP", "rosbag2");
            AssertPythonRegressionPinnedAndRegistered(ScriptContractTestPath, ScriptContractTestModule, ScriptContractTestSha256);
        }

        [Fact]
        public void Phase130MarkerArrayAcceptanceKitContracts()
        {
            const string smokePath = "Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 MarkerArray Acceptance/Phase130Rviz2MarkerArraySmoke.cs";
            AssertDisabledRos2Modes(smokePath, forbidQosAndClock: true, checkNoSyntheticViolations: false);
            var smokePlayer = ParseRvizSampleCSharp(smokePath, SampleParseMode.WindowsPlayer);
            AssertNoIdentifierToken(smokePlayer, "UnityEditor");
            var player130Endpoints = GetMethod(Assert.Single(smokePlayer.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Phase130Rviz2MarkerArraySmoke"), "EnsureEndpoints");
            AssertCreatePublisher(player130Endpoints, "_tfPublisher", "tf2_msgs.msg.TFMessage", "TfTopic");
            AssertCreatePublisher(player130Endpoints, "_markerPublisher", "visualization_msgs.msg.MarkerArray", "MarkersTopic");

            var smokeRoot = ParseRvizSampleCSharp(smokePath, SampleParseMode.WindowsEditor);
            AssertHasFeatureDefineDirective(smokeRoot, "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var smokeClass = Assert.Single(smokeRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Phase130Rviz2MarkerArraySmoke");

            AssertConstString(smokeClass, "NodeName", "unity2foxglove_phase130_markerarray");
            AssertConstString(smokeClass, "MarkersTopic", "/markers");
            AssertConstString(smokeClass, "TfTopic", "/tf");
            AssertConstString(smokeClass, "FrameMap", "map");
            AssertConstString(smokeClass, "FrameMarkerOrigin", "phase130_marker_origin");
            AssertFieldExists(smokeClass, "DeleteCycleLength");
            AssertNoStringLiteral(smokeClass, "/clock");

            var ensureComp = GetMethod(smokeClass, "EnsureRos2UnityComponent");
            AssertGenericInvocation(ensureComp, "GetComponent", "ROS2UnityComponent");
            AssertGenericInvocation(ensureComp, "AddComponent", "ROS2UnityComponent");
            AssertInvokedMethod(GetMethod(smokeClass, "TryEnsureReady"), "Ok");

            var ensureEndpoints = GetMethod(smokeClass, "EnsureEndpoints");
            AssertCreatePublisher(ensureEndpoints, "_markerPublisher", "visualization_msgs.msg.MarkerArray", "MarkersTopic");
            AssertCreatePublisher(ensureEndpoints, "_tfPublisher", "tf2_msgs.msg.TFMessage", "TfTopic");
            Assert.DoesNotContain(ensureEndpoints.DescendantNodes().OfType<GenericNameSyntax>(),
                g => g.Identifier.ValueText == "CreatePublisher"
                     && g.TypeArgumentList.Arguments.Any(a => a.ToString().Contains("sensor_msgs.msg", StringComparison.Ordinal)));
            AssertNoIdentifierToken(smokeClass, "QualityOfServiceProfile");

            var createStamp = GetMethod(smokeClass, "CreateStamp");
            Assert.Contains(createStamp.DescendantNodes().OfType<CastExpressionSyntax>(),
                c => c.Type.ToString() == "int" && c.Expression.ToString() == "Math.Floor(totalSeconds)");
            AssertNoUintSecCast(smokeClass);
            AssertHasCommentContaining(smokeRoot, "ROS2 Time.sec is int32");
            AssertHasCommentContaining(smokeRoot, "Y2038");

            AssertHasStringLiteralContaining(smokeClass, "StartExecutor reflection hook was not found");
            AssertHasStringLiteralContaining(smokeClass, "Import ROS2 For Unity");
            Assert.Contains(
                GetMethod(smokeClass, "PublishIfDue").DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.AddExpression)
                     && b.Right.ToString() == "_activeMarkerCount"
                     && b.Left is BinaryExpressionSyntax prev
                     && prev.IsKind(SyntaxKind.AddExpression)
                     && prev.Right is LiteralExpressionSyntax lit
                     && lit.IsKind(SyntaxKind.StringLiteralExpression)
                     && lit.Token.ValueText == " active=");
            foreach (var field in new[]
                     {
                         "_publishedMarkerArrayCount", "_activeMarkerCount", "_lastMarkerId", "_lastAction",
                         "_runtimeRoot", "_runtimeRootIsPackage", "_assetRuntimePresent", "_lastError",
                         "_warnedMissingStartExecutor"
                     })
            {
                AssertFieldExists(smokeClass, field);
            }

            var createMarkerArray = GetMethod(smokeClass, "CreateMarkerArray");
            AssertInvokedMethod(createMarkerArray, "BuildAddOrModify");
            AssertInvokedMethod(createMarkerArray, "BuildDelete");
            AssertInvokedMethod(createMarkerArray, "BuildDeleteAll");
            AssertInitializerAssignment(GetMethod(smokeClass, "CreateTfMessage"), "TransformStamped", "Child_frame_id", "FrameMarkerOrigin");

            const string builderPath = "Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 MarkerArray Acceptance/Phase130MarkerArrayMessageBuilder.cs";
            AssertDisabledRos2Modes(builderPath, forbidQosAndClock: false, checkNoSyntheticViolations: false);
            var builderPlayer = ParseRvizSampleCSharp(builderPath, SampleParseMode.WindowsPlayer);
            AssertNoIdentifierToken(builderPlayer, "UnityEditor");
            Assert.NotNull(GetMethod(Assert.Single(builderPlayer.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Phase130MarkerArrayMessageBuilder"), "BuildAddOrModify"));

            var builderRoot = ParseRvizSampleCSharp(builderPath, SampleParseMode.WindowsEditor);
            AssertHasFeatureDefineDirective(builderRoot, "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var builderClass = Assert.Single(builderRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Phase130MarkerArrayMessageBuilder");

            AssertConstString(builderClass, "DefaultFrameId", "map");
            AssertConstString(builderClass, "DefaultNamespace", "unity2foxglove");
            AssertFieldExists(builderClass, "FnvOffsetBasis");
            AssertFieldExists(builderClass, "FnvPrime");

            var detId = GetMethod(builderClass, "CreateDeterministicId");
            var retStmt = Assert.Single(detId.DescendantNodes().OfType<ReturnStatementSyntax>());
            var uncheckedExpr = Assert.IsType<CheckedExpressionSyntax>(retStmt.Expression);
            Assert.True(uncheckedExpr.IsKind(SyntaxKind.UncheckedExpression));
            var intCast = Assert.IsType<CastExpressionSyntax>(uncheckedExpr.Expression);
            Assert.Equal("int", intCast.Type.ToString());
            var maskedExpr = Assert.IsType<BinaryExpressionSyntax>(UnwrapParens(intCast.Expression));
            Assert.True(maskedExpr.IsKind(SyntaxKind.BitwiseAndExpression));
            var isMaskedHash = (maskedExpr.Left.ToString() == "hash" && IsHexLiteral(maskedExpr.Right, "0x7fffffffu"))
                               || (maskedExpr.Right.ToString() == "hash" && IsHexLiteral(maskedExpr.Left, "0x7fffffffu"));
            Assert.True(isMaskedHash, "CreateDeterministicId must return unchecked((int)(hash & 0x7fffffffu)).");

            var addMarker = GetMethod(builderClass, "CreateAddOrModifyMarker");
            AssertInitializerAssignment(addMarker, "Marker", "Type", "visualization_msgs.msg.Marker.CUBE");
            AssertInitializerAssignment(addMarker, "Marker", "Action", "visualization_msgs.msg.Marker.ADD");
            AssertInitializerAssignment(addMarker, "Marker", "Pose", "CreatePose(position)");
            AssertInitializerAssignment(addMarker, "Marker", "Scale", "CreateScale(scale)");
            AssertInitializerAssignment(addMarker, "Marker", "Color", "CreateColor(color)");
            AssertInitializerAssignment(addMarker, "Marker", "Lifetime", "ZeroLifetime()");
            AssertInitializerAssignment(addMarker, "Marker", "Frame_locked", "false");

            var zeroLifetime = GetMethod(builderClass, "ZeroLifetime");
            AssertInitializerAssignment(zeroLifetime, "Duration", "Sec", "0");
            AssertInitializerAssignment(zeroLifetime, "Duration", "Nanosec", "0u");

            var buildDelete = GetMethod(builderClass, "BuildDelete");
            Assert.Contains(buildDelete.ParameterList.Parameters, p => p.Type?.ToString() == "string" && p.Identifier.ValueText == "stableName");
            Assert.Contains(buildDelete.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "CreateBaseMarker")
                     && i.ArgumentList.Arguments[0].ToString() == "stableName"
                     && i.ArgumentList.Arguments[3].ToString() == "visualization_msgs.msg.Marker.DELETE");
            AssertInvokedMethod(GetMethod(builderClass, "BuildDeleteAll"), "CreateDeleteAllMarker");
            AssertInitializerAssignment(GetMethod(builderClass, "CreateDeleteAllMarker"), "Marker", "Action", "visualization_msgs.msg.Marker.DELETEALL");

            var baseMarker = GetMethod(builderClass, "CreateBaseMarker");
            AssertInitializerAssignment(baseMarker, "Marker", "Ns", "DefaultNamespace");
            AssertInitializerAssignment(baseMarker, "Marker", "Id", "CreateDeterministicId(stableName)");
            AssertInitializerAssignment(baseMarker, "Marker", "Type", "type");
            AssertInitializerAssignment(baseMarker, "Marker", "Action", "action");
            AssertInitializerAssignment(baseMarker, "Marker", "Lifetime", "ZeroLifetime()");
            AssertInitializerAssignment(baseMarker, "Marker", "Frame_locked", "false");

            foreach (var forbidden in new[] { "WithPose", "WithScale", "WithColor", "IdentityPose", "OneScale", "WhiteColor" })
                AssertNoInvokedMethod(builderClass, forbidden);

            var rviz = ParseRvizConfig("Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 MarkerArray Acceptance/rviz2_phase130_markerarray.rviz");
            Assert.Equal("map", rviz.FixedFrame);
            Assert.Contains(rviz.Displays, d => d.Class == "rviz_default_plugins/MarkerArray" && d.TopicValue == "/markers");
            AssertRvizForbids(rviz, "rviz_default_plugins/TF", "LaserScan", "PointCloud2", "CameraInfo", "rviz_default_plugins/Image", "MCAP", "rosbag2");
            AssertPythonRegressionPinnedAndRegistered(ScriptContractTestPath, ScriptContractTestModule, ScriptContractTestSha256);
        }

        [Fact]
        public void Phase128TfLaserScanAcceptanceKitContracts()
        {
            const string smokePath = "Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 Standard Visualization Acceptance/Phase128Rviz2TfLaserScanSmoke.cs";
            AssertDisabledRos2Modes(smokePath, forbidQosAndClock: true, checkNoSyntheticViolations: false);
            var smokePlayer = ParseRvizSampleCSharp(smokePath, SampleParseMode.WindowsPlayer);
            AssertNoIdentifierToken(smokePlayer, "UnityEditor");
            var player128Endpoints = GetMethod(Assert.Single(smokePlayer.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Phase128Rviz2TfLaserScanSmoke"), "EnsureEndpoints");
            AssertCreatePublisher(player128Endpoints, "_tfPublisher", "tf2_msgs.msg.TFMessage", "TfTopic");
            AssertCreatePublisher(player128Endpoints, "_scanPublisher", "sensor_msgs.msg.LaserScan", "ScanTopic");

            var smokeRoot = ParseRvizSampleCSharp(smokePath, SampleParseMode.WindowsEditor);
            AssertHasFeatureDefineDirective(smokeRoot, "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var smokeClass = Assert.Single(smokeRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Phase128Rviz2TfLaserScanSmoke");

            AssertConstString(smokeClass, "NodeName", "unity2foxglove_phase128_rviz2");
            AssertConstString(smokeClass, "TfTopic", "/tf");
            AssertConstString(smokeClass, "ScanTopic", "/scan");
            AssertConstString(smokeClass, "FrameMap", "map");
            AssertConstString(smokeClass, "FrameBaseLink", "base_link");
            AssertConstString(smokeClass, "FrameLaser", "laser");

            var ensureComp = GetMethod(smokeClass, "EnsureRos2UnityComponent");
            AssertGenericInvocation(ensureComp, "GetComponent", "ROS2UnityComponent");
            AssertGenericInvocation(ensureComp, "AddComponent", "ROS2UnityComponent");
            AssertInvokedMethod(GetMethod(smokeClass, "TryEnsureReady"), "Ok");

            var ensureEndpoints = GetMethod(smokeClass, "EnsureEndpoints");
            AssertCreatePublisher(ensureEndpoints, "_tfPublisher", "tf2_msgs.msg.TFMessage", "TfTopic");
            AssertCreatePublisher(ensureEndpoints, "_scanPublisher", "sensor_msgs.msg.LaserScan", "ScanTopic");
            AssertNoIdentifierToken(smokeClass, "QualityOfServiceProfile");

            var createTf = GetMethod(smokeClass, "CreateTfMessage");
            AssertInitializerAssignment(createTf, "TransformStamped", "Child_frame_id", "FrameBaseLink");
            AssertInitializerAssignment(createTf, "TransformStamped", "Child_frame_id", "FrameLaser");

            var createScan = GetMethod(smokeClass, "CreateLaserScan");
            AssertInitializerAssignment(createScan, "LaserScan", "Header", "CreateHeader(FrameLaser, sec, nanosec)");
            AssertInitializerAssignment(createScan, "LaserScan", "Ranges", "_ranges");
            Assert.Contains(createScan.DescendantNodes().OfType<AssignmentExpressionSyntax>(), a => a.Left.ToString() == "Angle_min");
            Assert.Contains(createScan.DescendantNodes().OfType<AssignmentExpressionSyntax>(), a => a.Left.ToString() == "Angle_max");
            Assert.Contains(createScan.DescendantNodes().OfType<AssignmentExpressionSyntax>(), a => a.Left.ToString() == "Angle_increment");

            var isFinite = GetMethod(smokeClass, "IsFiniteRange");
            var retFinite = Assert.Single(isFinite.DescendantNodes().OfType<ReturnStatementSyntax>());
            var andExpr = Assert.IsType<BinaryExpressionSyntax>(UnwrapParens(retFinite.Expression));
            Assert.True(andExpr.IsKind(SyntaxKind.LogicalAndExpression));
            var left = UnwrapParens(andExpr.Left);
            var right = UnwrapParens(andExpr.Right);
            var combinesBoth = (IsNegatedFloatCheck(left, "IsNaN") && IsNegatedFloatCheck(right, "IsInfinity"))
                               || (IsNegatedFloatCheck(left, "IsInfinity") && IsNegatedFloatCheck(right, "IsNaN"));
            Assert.True(combinesBoth, "IsFiniteRange must return !float.IsNaN(value) && !float.IsInfinity(value).");

            var createHeader = GetMethod(smokeClass, "CreateHeader");
            AssertInitializerAssignment(createHeader, "Header", "Stamp", "stamp");
            AssertInitializerAssignment(createHeader, "Header", "Frame_id", "frameId");
            AssertInitializerAssignment(createHeader, "Time", "Nanosec", "nanosec");
            Assert.NotNull(GetMethod(smokeClass, "CreateStamp"));
            AssertHasCommentContaining(smokeRoot, "ROS2 Time.sec is int32");
            AssertHasCommentContaining(smokeRoot, "Y2038");
            AssertNoStringLiteral(smokeClass, "/clock");

            foreach (var field in new[] { "_runtimeRoot", "_runtimeRootIsPackage", "_assetRuntimePresent", "_lastError", "_publishedTfCount", "_publishedScanCount", "_warnedMissingStartExecutor" })
                AssertFieldExists(smokeClass, field);
            AssertHasStringLiteralContaining(smokeClass, "Import ROS2 For Unity");
            AssertInvokedMethod(GetMethod(smokeClass, "WarnMissingDefine"), "LogWarning", receiver: "Debug");
            AssertHasStringLiteralContaining(smokeClass, "StartExecutor reflection hook was not found");
            AssertHasStringLiteralContaining(smokeClass, "continuing without explicit executor start");

            var rviz = ParseRvizConfig("Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 Standard Visualization Acceptance/rviz2_phase128_tf_laserscan.rviz");
            Assert.Equal("map", rviz.FixedFrame);
            Assert.Contains(rviz.Displays, d => d.Class == "rviz_default_plugins/TF" && d.TopicValue == "/tf");
            Assert.Contains(rviz.Displays, d => d.Class == "rviz_default_plugins/LaserScan" && d.TopicValue == "/scan");
            AssertRvizForbids(rviz, "PointCloud2", "MarkerArray", "CameraInfo", "rviz_default_plugins/Image", "sensor_msgs/msg/Image");

            AssertPythonRegressionPinnedAndRegistered(ScriptContractTestPath, ScriptContractTestModule, ScriptContractTestSha256);
        }

        [Fact]
        public void RvizParserIgnoresTwoSpaceBlankLine()
        {
            var lines = new[]
            {
                "Visualization Manager:",
                "  Displays:",
                "    - Class: rviz_default_plugins/TF",
                "      Topic:",
                "        Value: /tf",
                "  ",
                "    - Class: rviz_default_plugins/PointCloud2",
                "      Topic:",
                "        Value: /points",
                "  Global Options:",
                "    Fixed Frame: map"
            };
            var rviz = ParseRvizConfigLines(lines);
            Assert.Equal("map", rviz.FixedFrame);
            Assert.Contains(rviz.Displays, d => d.Class == "rviz_default_plugins/TF" && d.TopicValue == "/tf");
            Assert.Contains(rviz.Displays, d => d.Class == "rviz_default_plugins/PointCloud2" && d.TopicValue == "/points");
        }

        [Fact]
        public void Phase131Rviz2V1KitContracts()
        {
            var rviz = ParseRvizConfig("Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 Standard Visualization v1/rviz2_phase131_standard_visualization.rviz");
            Assert.Equal("map", rviz.FixedFrame);
            Assert.Contains(rviz.Displays, d => d.Class == "rviz_default_plugins/TF" && d.TopicValue == "/tf");
            Assert.Contains(rviz.Displays, d => d.Class == "rviz_default_plugins/LaserScan" && d.TopicValue == "/scan");
            Assert.Contains(rviz.Displays, d => d.Class == "rviz_default_plugins/PointCloud2" && d.TopicValue == "/points");
            Assert.Contains(rviz.Displays, d => d.Class == "rviz_default_plugins/MarkerArray" && d.TopicValue == "/markers");


            var mainCoreRoot = ParseRvizSampleCSharp("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/Program/MainCore.cs", SampleParseMode.NoDefine);
            AssertInvokedMethod(mainCoreRoot, "TryRunRegisteredValidation");
            Assert.Contains(mainCoreRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "PhaseValidationRegistry.FindAll");

            AssertPythonRegressionPinnedAndRegistered(SampleAndRvizV1ScriptTestPath, SampleAndRvizV1ScriptTestModule, SampleAndRvizV1ScriptTestSha256);
        }

        [Fact]
        public void Phase132StandardMessagesKitContracts()
        {
            const string sampleDir = "Packages/dev.unity2foxglove.ros2forunity/Samples~/ROS2 Standard Message Expansion/";
            const string smokePath = sampleDir + "Phase132StandardMessagesSmoke.cs";
            foreach (var phase132File in new[]
                     {
                         smokePath,
                         sampleDir + "Phase132StandardCameraSource.cs",
                         sampleDir + "Phase132StandardImuSource.cs",
                         sampleDir + "Phase132StandardOdometrySource.cs",
                         sampleDir + "Phase132StandardPoseSource.cs",
                         sampleDir + "Phase132StandardNavSatFixSource.cs"
                     })
            {
                AssertDisabledRos2Modes(phase132File, forbidQosAndClock: true, checkNoSyntheticViolations: false);
            }

            var expectedPublishers = new[]
            {
                ("sensor_msgs.msg.CameraInfo", "_cameraInfoTopic", "_cameraInfoPublisher"),
                ("sensor_msgs.msg.Image", "_imageTopic", "_imagePublisher"),
                ("sensor_msgs.msg.Imu", "_imuTopic", "_imuPublisher"),
                ("nav_msgs.msg.Odometry", "_odometryTopic", "_odometryPublisher"),
                ("geometry_msgs.msg.PoseStamped", "_poseTopic", "_posePublisher"),
                ("sensor_msgs.msg.NavSatFix", "_navSatFixTopic", "_navSatFixPublisher")
            };

            var smokePlayer = ParseRvizSampleCSharp(smokePath, SampleParseMode.WindowsPlayer);
            AssertNoIdentifierToken(smokePlayer, "UnityEditor");
            AssertNoIdentifierToken(smokePlayer, "QualityOfServiceProfile");
            AssertNoIdentifierToken(smokePlayer, "tf2_msgs");
            AssertNoIdentifierToken(smokePlayer, "rosgraph_msgs");
            AssertNoStringLiteral(smokePlayer, "/tf");
            AssertNoStringLiteral(smokePlayer, "/clock");
            var playerClass = Assert.Single(smokePlayer.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Phase132StandardMessagesSmoke");
            var playerEndpoints = GetMethod(playerClass, "EnsureEndpoints");
            var playerPublishIfDue = GetMethod(playerClass, "PublishIfDue");
            foreach (var pub in expectedPublishers)
            {
                AssertCreatePublisher(playerEndpoints, pub.Item3, pub.Item1, pub.Item2);
                AssertPublisherNotNullGuarded(playerPublishIfDue, pub.Item3);
            }

            var smokeRoot = ParseRvizSampleCSharp(smokePath, SampleParseMode.WindowsEditor);
            AssertNoIdentifierToken(smokeRoot, "QualityOfServiceProfile");
            AssertNoIdentifierToken(smokeRoot, "tf2_msgs");
            AssertNoIdentifierToken(smokeRoot, "rosgraph_msgs");
            AssertNoStringLiteral(smokeRoot, "/tf");
            AssertNoStringLiteral(smokeRoot, "/clock");
            var smokeClass = Assert.Single(smokeRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Phase132StandardMessagesSmoke");
            var editorEndpoints = GetMethod(smokeClass, "EnsureEndpoints");
            var publishIfDue = GetMethod(smokeClass, "PublishIfDue");
            foreach (var pub in expectedPublishers)
            {
                AssertCreatePublisher(editorEndpoints, pub.Item3, pub.Item1, pub.Item2);
                AssertPublisherNotNullGuarded(publishIfDue, pub.Item3);
            }
            AssertConstNumeric(smokeClass, "DefaultPublishIntervalSeconds", 0.5f);
            var intervalField = Assert.Single(smokeClass.Members.OfType<FieldDeclarationSyntax>(), f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_publishIntervalSeconds"));
            Assert.Contains(intervalField.AttributeLists.SelectMany(l => l.Attributes), a => a.Name.ToString() == "Min" && a.ArgumentList?.Arguments.Single().ToString() == "0.2f");

            var cleanup = GetMethod(smokeClass, "CleanupRuntime");
            var removeNavCall = Assert.Single(cleanup.Body.Statements,
                s => s.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(
                    i => IsInvokedMethodName(i.Expression, "RemovePublisherIfPresent")
                         && i.ArgumentList.Arguments.Any(a => a.RefKindKeyword.IsKind(SyntaxKind.RefKeyword) && a.Expression.ToString() == "_navSatFixPublisher")));
            var removeNodeIf = Assert.Single(cleanup.Body.Statements.OfType<IfStatementSyntax>(),
                s => s.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(
                    i => IsInvokedMethodName(i.Expression, "RemoveNode")
                         && i.ArgumentList.Arguments.Single().ToString() == "_node"));
            Assert.True(cleanup.Body.Statements.IndexOf(removeNavCall) < cleanup.Body.Statements.IndexOf(removeNodeIf));

            var createStamp = GetMethod(smokeClass, "CreateStamp");
            Assert.Contains(createStamp.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_lastStampSeconds" && a.Right.ToString() == "totalSeconds");
            AssertHasCommentContaining(smokeRoot, "monotonic");
            AssertHasCommentContaining(smokeRoot, "ROS2 builtin_interfaces/Time.sec is int32");
            AssertHasCommentContaining(smokeRoot, "Y2038");

            var rviz = ParseRvizConfig("Packages/dev.unity2foxglove.ros2forunity/Samples~/ROS2 Standard Message Expansion/rviz2_phase132_standard_messages.rviz");
            Assert.Equal("map", rviz.FixedFrame);
            Assert.Contains(rviz.Displays, d => d.Class == "rviz_default_plugins/Pose" && d.TopicValue == "/pose");
            Assert.Contains(rviz.Displays, d => d.Class == "rviz_default_plugins/Image" && d.TopicValue == "/camera/image_raw");

            AssertCsprojCompiles("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj", "Phase132Validation.cs");
            AssertPythonRegressionPinnedAndRegistered(SampleAndRvizV1ScriptTestPath, SampleAndRvizV1ScriptTestModule, SampleAndRvizV1ScriptTestSha256);
        }

        [Fact]
        public void AcceptanceAndDemoRvizConfigsEnforceFrameRatesQueuesAndTfQos()
        {
            const string packageRoot = "Packages/dev.unity2foxglove.ros2forunity/Samples~";
            const string importedRoot = "Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1";

            foreach (var relative in new[]
            {
                "RViz2 Standard Visualization Acceptance/rviz2_phase128_tf_laserscan.rviz",
                "RViz2 PointCloud2 Acceptance/rviz2_phase129_pointcloud2.rviz",
                "RViz2 MarkerArray Acceptance/rviz2_phase130_markerarray.rviz",
                "ROS2 Standard Message Expansion/rviz2_phase132_standard_messages.rviz",
            })
            {
                Assert.Equal(10, ParseRvizConfig(packageRoot + "/" + relative).FrameRate);
                Assert.Equal(10, ParseRvizConfig(importedRoot + "/" + relative).FrameRate);
            }

            Assert.Equal(30, ParseRvizConfig(importedRoot + "/RViz2 Standard Visualization v1/rviz2_phase131_standard_visualization.rviz").FrameRate);
            Assert.Equal(30, ParseRvizConfig(importedRoot + "/Virtual LiDAR PointCloud2 Digital Twin/rviz2_phase138c_pointcloud2.rviz").FrameRate);
            foreach (var root in new[] { packageRoot, importedRoot })
            {
                var pcDisplay = Assert.Single(ParseRvizConfig(root + "/RViz2 PointCloud2 Acceptance/rviz2_phase129_pointcloud2.rviz").Displays, d => d.Name == "PointCloud2 /points");
                Assert.True(pcDisplay.TopicDepth == 2 && pcDisplay.QueueSize == 2);
                var markerDisplay = Assert.Single(ParseRvizConfig(root + "/RViz2 MarkerArray Acceptance/rviz2_phase130_markerarray.rviz").Displays, d => d.Name == "MarkerArray /markers");
                Assert.True(markerDisplay.TopicDepth == 2 && markerDisplay.QueueSize == 2);
                var tfDisplay = Assert.Single(ParseRvizConfig(root + "/RViz2 Standard Visualization Acceptance/rviz2_phase128_tf_laserscan.rviz").Displays, d => d.Name == "TF");
                Assert.True(tfDisplay.TopicDepth == 5 && tfDisplay.TopicDurability == "Volatile" && tfDisplay.TopicHistory == "Keep Last" && tfDisplay.TopicReliability == "Reliable" && tfDisplay.TopicValue == "/tf");
                var lidar = ParseRvizConfig(root + "/Virtual LiDAR PointCloud2 Digital Twin/rviz2_phase138c_pointcloud2.rviz");
                Assert.True(lidar.FixedFrame == "os_lidar" && lidar.Displays.Any(d => d.Name == "PointCloud2 /points") && !lidar.Displays.Any(d => d.Class == "rviz_default_plugins/TF" || d.Enabled == false));
            }
        }

        private sealed class RvizDisplayEntry
        {
            public string Class { get; set; }
            public string Name { get; set; }
            public bool? Enabled { get; set; }
            public int? QueueSize { get; set; }
            public string TopicValue { get; set; }
            public int? TopicDepth { get; set; }
            public string TopicDurability { get; set; }
            public string TopicHistory { get; set; }
            public string TopicReliability { get; set; }
            public List<string> Lines { get; } = new List<string>();
        }

        private sealed class RvizConfig
        {
            public string FixedFrame { get; set; }
            public int? FrameRate { get; set; }
            public List<RvizDisplayEntry> Displays { get; } = new List<RvizDisplayEntry>();
            public List<string> AllLines { get; } = new List<string>();
        }

        private static RvizConfig ParseRvizConfig(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected RViz config: " + relativePath);
            return ParseRvizConfigLines(File.ReadAllLines(fullPath));
        }

        private static RvizConfig ParseRvizConfigLines(IEnumerable<string> lines)
        {
            var config = new RvizConfig();
            var inDisplays = false;
            var inTopic = false;
            RvizDisplayEntry current = null;
            foreach (var rawLine in lines)
            {
                config.AllLines.Add(rawLine);
                var trimmed = rawLine.Trim();
                if (trimmed.StartsWith("Fixed Frame:", StringComparison.Ordinal))
                    config.FixedFrame = trimmed.Substring("Fixed Frame:".Length).Trim();
                else if (trimmed.StartsWith("Frame Rate:", StringComparison.Ordinal)
                    && int.TryParse(trimmed.Substring("Frame Rate:".Length).Trim(), out var frameRate))
                    config.FrameRate = frameRate;

                if (rawLine.StartsWith("  Displays:", StringComparison.Ordinal))
                {
                    inDisplays = true;
                    continue;
                }

                if (inDisplays && rawLine.Length >= 3 && rawLine[0] == ' ' && rawLine[1] == ' ' && !char.IsWhiteSpace(rawLine[2]))
                {
                    inDisplays = false;
                    inTopic = false;
                    current = null;
                    continue;
                }

                if (!inDisplays)
                    continue;

                if (rawLine.StartsWith("    - ", StringComparison.Ordinal))
                {
                    current = new RvizDisplayEntry();
                    config.Displays.Add(current);
                    inTopic = false;
                }

                if (current == null)
                    continue;

                current.Lines.Add(rawLine);
                var entryLine = rawLine.StartsWith("    - ", StringComparison.Ordinal) ? rawLine.Substring(6).Trim() : trimmed;
                if (inTopic && !rawLine.StartsWith("        ", StringComparison.Ordinal))
                    inTopic = false;

                if (inTopic)
                {
                    if (entryLine.StartsWith("Depth:", StringComparison.Ordinal)
                        && int.TryParse(entryLine.Substring("Depth:".Length).Trim(), out var depth))
                        current.TopicDepth = depth;
                    else if (entryLine.StartsWith("Durability Policy:", StringComparison.Ordinal))
                        current.TopicDurability = entryLine.Substring("Durability Policy:".Length).Trim();
                    else if (entryLine.StartsWith("History Policy:", StringComparison.Ordinal))
                        current.TopicHistory = entryLine.Substring("History Policy:".Length).Trim();
                    else if (entryLine.StartsWith("Reliability Policy:", StringComparison.Ordinal))
                        current.TopicReliability = entryLine.Substring("Reliability Policy:".Length).Trim();
                    else if (entryLine.StartsWith("Value:", StringComparison.Ordinal))
                        current.TopicValue = entryLine.Substring("Value:".Length).Trim();
                }
                else if (entryLine.StartsWith("Class:", StringComparison.Ordinal))
                    current.Class = entryLine.Substring("Class:".Length).Trim();
                else if (entryLine.StartsWith("Name:", StringComparison.Ordinal))
                    current.Name = entryLine.Substring("Name:".Length).Trim();
                else if (entryLine.StartsWith("Enabled:", StringComparison.Ordinal)
                    && bool.TryParse(entryLine.Substring("Enabled:".Length).Trim(), out var enabled))
                    current.Enabled = enabled;
                else if (entryLine.StartsWith("Queue Size:", StringComparison.Ordinal)
                    && int.TryParse(entryLine.Substring("Queue Size:".Length).Trim(), out var queueSize))
                    current.QueueSize = queueSize;
                else if (entryLine == "Topic:")
                    inTopic = true;
            }

            return config;
        }

        private static void AssertRvizForbids(RvizConfig rviz, params string[] tokens)
        {
            foreach (var token in tokens)
            {
                Assert.DoesNotContain(rviz.AllLines, line => line.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0);
            }
        }

        private static void AssertCsprojCompiles(string relativePath, string include)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected csproj: " + relativePath);
            var doc = XDocument.Load(fullPath);
            Assert.Contains(doc.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => e.Attribute("Include")?.Value == include);
        }

        private enum SampleParseMode
        {
            NoDefine,
            WindowsEditorNoRos2,
            WindowsPlayerNoRos2,
            WindowsEditor,
            WindowsPlayer
        }

        private static void AssertDisabledRos2Modes(string relativePath, bool forbidQosAndClock, bool checkNoSyntheticViolations)
        {
            foreach (var mode in new[] { SampleParseMode.NoDefine, SampleParseMode.WindowsEditorNoRos2, SampleParseMode.WindowsPlayerNoRos2 })
            {
                var root = ParseRvizSampleCSharp(relativePath, mode);
                AssertNoUnguardedR2fuTokens(root);
                if (mode == SampleParseMode.WindowsPlayerNoRos2)
                    AssertNoIdentifierToken(root, "UnityEditor");
                if (forbidQosAndClock)
                {
                    AssertNoIdentifierToken(root, "QualityOfServiceProfile");
                    AssertNoStringLiteral(root, "/clock");
                }
                if (checkNoSyntheticViolations)
                    AssertNoSyntheticViolations(root);
            }
        }

        private static void AssertPythonRegressionPinnedAndRegistered(string relativePath, string moduleName, string expectedLfSha256)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing pinned Python regression test: " + relativePath);
            var normalized = NormalizeLfBytes(File.ReadAllBytes(fullPath));
            using var sha = SHA256.Create();
            var actual = BitConverter.ToString(sha.ComputeHash(normalized)).Replace("-", string.Empty).ToLowerInvariant();
            Assert.Equal(expectedLfSha256, actual);

            var invPath = Path.Combine(TestSources.RepoRoot, "Scripts", "release", "regression_inventory.py");
            Assert.True(File.Exists(invPath), "Missing regression inventory file.");
            var inPortableLane = false;
            var registered = false;
            var expectedEntry = "\"" + moduleName + "\",";
            foreach (var rawLine in File.ReadAllLines(invPath))
            {
                var trimmed = rawLine.Trim();
                if (trimmed == "\"portable-regression-tooling\": (")
                {
                    inPortableLane = true;
                    continue;
                }
                if (!inPortableLane)
                    continue;
                if (trimmed == "),")
                    break;
                if (trimmed == expectedEntry)
                    registered = true;
            }
            Assert.True(registered, $"Module {moduleName} must remain registered in portable-regression-tooling lane.");
        }

        private static byte[] NormalizeLfBytes(byte[] raw)
        {
            var output = new List<byte>(raw.Length);
            for (var i = 0; i < raw.Length; i++)
            {
                if (raw[i] == '\r' && i + 1 < raw.Length && raw[i + 1] == '\n')
                    continue;
                output.Add(raw[i]);
            }
            return output.ToArray();
        }

        private static CompilationUnitSyntax ParseRvizSampleCSharp(string relativePath, SampleParseMode mode)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected C# file: " + relativePath);
            var symbols = mode switch
            {
                SampleParseMode.WindowsEditorNoRos2 => new[] { "UNITY_EDITOR", "UNITY_EDITOR_WIN" },
                SampleParseMode.WindowsPlayerNoRos2 => new[] { "UNITY_STANDALONE", "UNITY_STANDALONE_WIN" },
                SampleParseMode.WindowsEditor => new[] { "UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR", "UNITY_EDITOR_WIN" },
                SampleParseMode.WindowsPlayer => new[] { "UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_STANDALONE", "UNITY_STANDALONE_WIN" },
                _ => Array.Empty<string>()
            };
            var options = new CSharpParseOptions(preprocessorSymbols: symbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static void AssertNoUnguardedR2fuTokens(CompilationUnitSyntax noDefineRoot)
        {
            foreach (var token in UnguardedR2fuTokens)
                AssertNoIdentifierToken(noDefineRoot, token);
        }

        private static void AssertNoSyntheticViolations(SyntaxNode root)
        {
            AssertNoIdentifierToken(root, "IPhase129PointCloudFrameSource");
            Assert.DoesNotContain(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => HasInvokedMethodPrefix(i.Expression, "FindObject"));
            Assert.DoesNotContain(root.DescendantNodes().OfType<GenericNameSyntax>(), g => g.Identifier.ValueText == "GetComponents");
            Assert.DoesNotContain(root.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(l => l.IsKind(SyntaxKind.StringLiteralExpression)),
                l => l.Token.ValueText.Contains("provider hook", StringComparison.OrdinalIgnoreCase)
                     || l.Token.ValueText.Contains("source hook", StringComparison.OrdinalIgnoreCase));
        }

        private static void AssertHasFeatureDefineDirective(CompilationUnitSyntax root, string symbol)
        {
            Assert.Contains(root.DescendantTrivia(descendIntoTrivia: true),
                t => t.IsKind(SyntaxKind.IfDirectiveTrivia) && t.ToString().Contains(symbol, StringComparison.Ordinal));
        }

        private static void AssertHasCommentContaining(CompilationUnitSyntax root, string expected)
        {
            Assert.Contains(root.DescendantTrivia(descendIntoTrivia: true),
                t => t.IsKind(SyntaxKind.SingleLineCommentTrivia) && t.ToString().Contains(expected, StringComparison.Ordinal));
        }

        private static MethodDeclarationSyntax GetMethod(ClassDeclarationSyntax cls, string name)
            => Assert.Single(cls.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == name);

        private static void AssertFieldExists(ClassDeclarationSyntax cls, string name)
            => Assert.Single(cls.Members.OfType<FieldDeclarationSyntax>(), f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));

        private static void AssertConstString(ClassDeclarationSyntax cls, string name, string expected)
        {
            var field = Assert.Single(cls.Members.OfType<FieldDeclarationSyntax>(), f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));
            Assert.True(field.Modifiers.Any(SyntaxKind.ConstKeyword));
            var lit = Assert.IsType<LiteralExpressionSyntax>(field.Declaration.Variables.Single().Initializer?.Value);
            Assert.True(lit.IsKind(SyntaxKind.StringLiteralExpression));
            Assert.Equal(expected, lit.Token.ValueText);
        }

        private static void AssertConstNumeric(ClassDeclarationSyntax cls, string name, object expected)
        {
            var field = Assert.Single(cls.Members.OfType<FieldDeclarationSyntax>(), f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));
            Assert.True(field.Modifiers.Any(SyntaxKind.ConstKeyword));
            var lit = Assert.IsType<LiteralExpressionSyntax>(field.Declaration.Variables.Single().Initializer?.Value);
            Assert.True(lit.IsKind(SyntaxKind.NumericLiteralExpression));
            Assert.Equal(Convert.ToDouble(expected), Convert.ToDouble(lit.Token.Value));
        }

        private static void AssertInitializerAssignment(SyntaxNode root, string typeSimpleName, string memberName, string expectedRhs)
        {
            Assert.Contains(
                root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString().EndsWith(typeSimpleName, StringComparison.Ordinal)
                      && oc.Initializer != null
                      && oc.Initializer.Expressions.OfType<AssignmentExpressionSyntax>()
                          .Any(a => a.Left.ToString() == memberName && a.Right.ToString() == expectedRhs));
        }

        private static void AssertGenericInvocation(SyntaxNode root, string methodName, string genericArg)
        {
            Assert.Contains(
                root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => ExtractGenericName(i.Expression) is GenericNameSyntax g
                     && g.Identifier.ValueText == methodName
                     && g.TypeArgumentList.Arguments.Count == 1
                     && g.TypeArgumentList.Arguments[0].ToString() == genericArg);
        }

        private static void AssertCreatePublisher(SyntaxNode root, string publisherField, string messageType, string topicExpr)
            => Assert.Contains(
                root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == publisherField
                     && a.Right is InvocationExpressionSyntax i
                     && ExtractGenericName(i.Expression) is GenericNameSyntax g
                     && g.Identifier.ValueText == "CreatePublisher"
                     && g.TypeArgumentList.Arguments.Count == 1
                     && g.TypeArgumentList.Arguments[0].ToString() == messageType
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].Expression.ToString() == topicExpr);

        private static void AssertPublisherNotNullGuarded(MethodDeclarationSyntax method, string publisherField)
        {
            var publishCall = Assert.Single(
                method.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression is MemberAccessExpressionSyntax ma
                     && ma.Expression.ToString() == publisherField
                     && ma.Name.Identifier.ValueText == "Publish");
            Assert.Contains(
                publishCall.Ancestors().OfType<IfStatementSyntax>(),
                s => s.Statement.Span.Contains(publishCall.Span)
                     && CollectAndConjuncts(s.Condition).Any(c => IsNotNullCheckFor(c, publisherField)));
        }

        private static IEnumerable<ExpressionSyntax> CollectAndConjuncts(ExpressionSyntax expr)
        {
            var unwrapped = UnwrapParens(expr);
            if (unwrapped is BinaryExpressionSyntax bin && bin.IsKind(SyntaxKind.LogicalAndExpression))
            {
                foreach (var item in CollectAndConjuncts(bin.Left))
                    yield return item;
                foreach (var item in CollectAndConjuncts(bin.Right))
                    yield return item;
                yield break;
            }

            yield return unwrapped;
        }

        private static bool IsNotNullCheckFor(ExpressionSyntax expr, string fieldName)
            => expr is BinaryExpressionSyntax bin
               && bin.IsKind(SyntaxKind.NotEqualsExpression)
               && ((bin.Left.ToString() == fieldName && bin.Right.IsKind(SyntaxKind.NullLiteralExpression))
                   || (bin.Right.ToString() == fieldName && bin.Left.IsKind(SyntaxKind.NullLiteralExpression)));

        private static GenericNameSyntax ExtractGenericName(ExpressionSyntax expr) => expr switch
        {
            GenericNameSyntax gen => gen,
            MemberAccessExpressionSyntax ma => ma.Name as GenericNameSyntax,
            MemberBindingExpressionSyntax mb => mb.Name as GenericNameSyntax,
            _ => null
        };

        private static void AssertInvokedMethod(SyntaxNode root, string methodName, string receiver = null)
        {
            Assert.Contains(
                root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName)
                     && (receiver == null
                         || (i.Expression is MemberAccessExpressionSyntax ma && ma.Expression.ToString() == receiver)));
        }

        private static void AssertNoInvokedMethod(SyntaxNode root, string methodName)
            => Assert.DoesNotContain(root.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => IsInvokedMethodName(i.Expression, methodName));

        private static void AssertNoIdentifierToken(SyntaxNode root, string name)
            => Assert.DoesNotContain(root.DescendantTokens(), t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == name);

        private static void AssertNoStringLiteral(SyntaxNode root, string value)
            => Assert.DoesNotContain(root.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == value);

        private static void AssertHasStringLiteralContaining(SyntaxNode root, string expected)
            => Assert.Contains(root.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText.Contains(expected, StringComparison.Ordinal));

        private static void AssertNoUintSecCast(SyntaxNode root)
            => Assert.DoesNotContain(root.DescendantNodes().OfType<CastExpressionSyntax>(),
                c => c.Type.ToString() == "uint" && c.Expression.ToString() == "sec");

        private static bool IsHexLiteral(ExpressionSyntax expr, string text)
            => expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.NumericLiteralExpression) && lit.Token.Text == text;

        private static bool IsNegatedFloatCheck(ExpressionSyntax expr, string methodName)
            => expr is PrefixUnaryExpressionSyntax unary
               && unary.IsKind(SyntaxKind.LogicalNotExpression)
               && UnwrapParens(unary.Operand) is InvocationExpressionSyntax inv
               && inv.Expression is MemberAccessExpressionSyntax ma
               && ma.Expression.ToString() == "float"
               && ma.Name.Identifier.ValueText == methodName
               && inv.ArgumentList.Arguments.Count == 1
               && inv.ArgumentList.Arguments[0].ToString() == "value";

        private static ExpressionSyntax UnwrapParens(ExpressionSyntax expr)
        {
            while (expr is ParenthesizedExpressionSyntax p)
                expr = p.Expression;
            return expr;
        }

        private static bool IsInvokedMethodName(ExpressionSyntax expr, string expected) => expr switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText == expected,
            GenericNameSyntax gen => gen.Identifier.ValueText == expected,
            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText == expected,
            MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText == expected,
            _ => false
        };

        private static bool HasInvokedMethodPrefix(ExpressionSyntax expr, string prefix) => expr switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText.StartsWith(prefix, StringComparison.Ordinal),
            GenericNameSyntax gen => gen.Identifier.ValueText.StartsWith(prefix, StringComparison.Ordinal),
            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText.StartsWith(prefix, StringComparison.Ordinal),
            MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText.StartsWith(prefix, StringComparison.Ordinal),
            _ => false
        };
    }
}
