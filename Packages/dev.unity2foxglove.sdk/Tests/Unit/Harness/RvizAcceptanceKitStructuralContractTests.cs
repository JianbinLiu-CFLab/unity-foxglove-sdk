// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST and structured contracts for Phase 128, 129, and 130 RViz2 acceptance kits.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class RvizAcceptanceKitStructuralContractTests
    {
        private const string EnvDir = "Scripts/smoke/ros2/_ros2_windows_env/";

        [Fact]
        public void Phase129PointCloud2AcceptanceKitContracts()
        {
            var smokeText = ReadRepoFile("Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 PointCloud2 Acceptance/Phase129Rviz2PointCloud2Smoke.cs");
            Assert.Contains("UNITY2FOXGLOVE_ROS2_FOR_UNITY", smokeText, StringComparison.Ordinal);
            var smokeRoot = ParseRvizSampleCSharp(smokeText);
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
            AssertGenericInvocation(ensureEndpoints, "CreatePublisher", "tf2_msgs.msg.TFMessage");
            AssertGenericInvocation(ensureEndpoints, "CreatePublisher", "sensor_msgs.msg.PointCloud2");
            AssertNoIdentifier(smokeClass, "QualityOfServiceProfile");

            var createFrame = GetMethod(smokeClass, "CreateSyntheticFrame");
            AssertInitializerAssignment(createFrame, "PointCloudFrame", "FrameId", "FramePointCloudSensor");
            Assert.Contains(createFrame.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(), oc => oc.Type.ToString() == "PointCloudPoint");
            Assert.Contains(createFrame.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "Intensity"
                     && a.Right.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(b => b.IsKind(SyntaxKind.DivideExpression) && b.Left.ToString() == "index"));
            AssertInvokedMethod(GetMethod(smokeClass, "PublishIfDue"), "Build", receiver: "Phase129PointCloud2MessageBuilder");

            AssertNoIdentifier(smokeClass, "IPhase129PointCloudFrameSource");
            AssertNoMethodStartingWith(smokeClass, "FindObject");
            AssertNoGenericInvocation(smokeClass, "GetComponents");
            Assert.DoesNotContain(smokeClass.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(l => l.IsKind(SyntaxKind.StringLiteralExpression)),
                l => l.Token.ValueText.Contains("provider hook", StringComparison.OrdinalIgnoreCase)
                     || l.Token.ValueText.Contains("source hook", StringComparison.OrdinalIgnoreCase));

            var createStamp = GetMethod(smokeClass, "CreateStamp");
            Assert.Contains(createStamp.DescendantNodes().OfType<CastExpressionSyntax>(),
                c => c.Type.ToString() == "int" && c.Expression.ToString() == "Math.Floor(totalSeconds)");
            Assert.NotNull(GetMethod(smokeClass, "CreateUnixNanoseconds"));
            AssertNoUintSecCast(smokeClass);
            AssertNoStringLiteral(smokeClass, "/clock");
            Assert.Contains("ROS2 Time.sec is int32", smokeText, StringComparison.Ordinal);
            Assert.Contains("Y2038", smokeText, StringComparison.Ordinal);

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

            var builderText = ReadRepoFile("Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 PointCloud2 Acceptance/Phase129PointCloud2MessageBuilder.cs");
            Assert.Contains("UNITY2FOXGLOVE_ROS2_FOR_UNITY", builderText, StringComparison.Ordinal);
            var builderRoot = ParseRvizSampleCSharp(builderText);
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
                i => GetInvokedMethodName(i.Expression) == "Build"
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

            var rvizText = ReadRepoFile("Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 PointCloud2 Acceptance/rviz2_phase129_pointcloud2.rviz");
            AssertRvizFixedFrame(rvizText, "map");
            AssertRvizDisplay(rvizText, "rviz_default_plugins/TF", "/tf");
            AssertRvizDisplay(rvizText, "rviz_default_plugins/PointCloud2", "/points");
            AssertRvizForbids(rvizText, "MarkerArray", "CameraInfo", "rviz_default_plugins/Image", "sensor_msgs/msg/Image", "MCAP", "rosbag2");

            AssertPythonAcceptanceCommon("Scripts/smoke/ros2/phase129_pointcloud2_acceptance.py", "Scripts/smoke/ros2/launch_phase129_rviz2.py",
                "phase129", "unity2foxglove_phase129_pointcloud2", "/tf", "/points", "tf2_msgs/msg/TFMessage", "sensor_msgs/msg/PointCloud2");
            var pyCode = StripPythonComments(ReadRepoFile("Scripts/smoke/ros2/phase129_pointcloud2_acceptance.py"));
            Assert.Contains("EXPECTED_POINT_COUNT = 1000", pyCode, StringComparison.Ordinal);
            Assert.Contains("EXPECTED_ROW_STEP = EXPECTED_POINT_COUNT * EXPECTED_POINT_STEP", pyCode, StringComparison.Ordinal);
            Assert.Contains("probe_node_list", pyCode, StringComparison.Ordinal);
            Assert.Contains("node list did not include", pyCode, StringComparison.Ordinal);
            Assert.Contains("continuing with publisher endpoint and echo checks", pyCode, StringComparison.Ordinal);
            Assert.Contains("topic info -v /tf (diagnostic)", pyCode, StringComparison.Ordinal);
            Assert.Contains("map", pyCode, StringComparison.Ordinal);
            Assert.Contains("base_link", pyCode, StringComparison.Ordinal);
            Assert.Contains("point_cloud_sensor", pyCode, StringComparison.Ordinal);
            Assert.Contains("height: 1", pyCode, StringComparison.Ordinal);
            Assert.Contains("width", pyCode, StringComparison.Ordinal);
            Assert.Contains("fields:", pyCode, StringComparison.Ordinal);
            Assert.Contains("data:", pyCode, StringComparison.Ordinal);
        }

        [Fact]
        public void Phase130MarkerArrayAcceptanceKitContracts()
        {
            var smokeText = ReadRepoFile("Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 MarkerArray Acceptance/Phase130Rviz2MarkerArraySmoke.cs");
            Assert.Contains("UNITY2FOXGLOVE_ROS2_FOR_UNITY", smokeText, StringComparison.Ordinal);
            var smokeRoot = ParseRvizSampleCSharp(smokeText);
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
            AssertGenericInvocation(ensureEndpoints, "CreatePublisher", "visualization_msgs.msg.MarkerArray");
            AssertGenericInvocation(ensureEndpoints, "CreatePublisher", "tf2_msgs.msg.TFMessage");
            Assert.DoesNotContain(ensureEndpoints.DescendantNodes().OfType<GenericNameSyntax>(),
                g => g.Identifier.ValueText == "CreatePublisher"
                     && g.TypeArgumentList.Arguments.Any(a => a.ToString().Contains("sensor_msgs.msg", StringComparison.Ordinal)));
            AssertNoIdentifier(smokeClass, "QualityOfServiceProfile");

            var createStamp = GetMethod(smokeClass, "CreateStamp");
            Assert.Contains(createStamp.DescendantNodes().OfType<CastExpressionSyntax>(),
                c => c.Type.ToString() == "int" && c.Expression.ToString() == "Math.Floor(totalSeconds)");
            AssertNoUintSecCast(smokeClass);
            Assert.Contains("ROS2 Time.sec is int32", smokeText, StringComparison.Ordinal);
            Assert.Contains("Y2038", smokeText, StringComparison.Ordinal);

            AssertHasStringLiteralContaining(smokeClass, "StartExecutor reflection hook was not found");
            AssertHasStringLiteralContaining(smokeClass, "Import ROS2 For Unity");
            AssertHasStringLiteralContaining(smokeClass, " active=");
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

            var builderText = ReadRepoFile("Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 MarkerArray Acceptance/Phase130MarkerArrayMessageBuilder.cs");
            Assert.Contains("UNITY2FOXGLOVE_ROS2_FOR_UNITY", builderText, StringComparison.Ordinal);
            var builderRoot = ParseRvizSampleCSharp(builderText);
            var builderClass = Assert.Single(builderRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Phase130MarkerArrayMessageBuilder");

            AssertConstString(builderClass, "DefaultFrameId", "map");
            AssertConstString(builderClass, "DefaultNamespace", "unity2foxglove");
            AssertFieldExists(builderClass, "FnvOffsetBasis");
            AssertFieldExists(builderClass, "FnvPrime");
            var detId = GetMethod(builderClass, "CreateDeterministicId");
            Assert.Contains(detId.DescendantNodes().OfType<LiteralExpressionSyntax>(), l => l.IsKind(SyntaxKind.NumericLiteralExpression) && l.Token.Text == "0x7fffffffu");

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
                i => GetInvokedMethodName(i.Expression) == "CreateBaseMarker"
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

            var rvizText = ReadRepoFile("Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 MarkerArray Acceptance/rviz2_phase130_markerarray.rviz");
            AssertRvizFixedFrame(rvizText, "map");
            AssertRvizDisplay(rvizText, "rviz_default_plugins/MarkerArray", "/markers");
            AssertRvizForbids(rvizText, "rviz_default_plugins/TF", "LaserScan", "PointCloud2", "CameraInfo", "rviz_default_plugins/Image", "MCAP", "rosbag2");

            AssertPythonAcceptanceCommon("Scripts/smoke/ros2/phase130_markerarray_acceptance.py", "Scripts/smoke/ros2/launch_phase130_rviz2.py",
                "phase130", "unity2foxglove_phase130_markerarray", "/tf", "/markers", "tf2_msgs/msg/TFMessage", "visualization_msgs/msg/MarkerArray");
            var pyCode = StripPythonComments(ReadRepoFile("Scripts/smoke/ros2/phase130_markerarray_acceptance.py"));
            foreach (var token in new[] { "frame_id: map", "child_frame_id: phase130_marker_origin", "ns: unity2foxglove", "type: 1", "action: 0", "sec: 0", "nanosec: 0" })
                Assert.Contains(token, pyCode, StringComparison.Ordinal);
            foreach (var localDef in new[] { "def build_ros_env(", "def validate_ros2_root(", "def run_ros2(", "def probe_node_list(", "def probe_topic_info(", "def wait_for_publisher(", "def echo_once(", "def launch_rviz(" })
                Assert.DoesNotContain(localDef, pyCode, StringComparison.Ordinal);
        }

        [Fact]
        public void Phase128TfLaserScanAcceptanceKitContracts()
        {
            var smokeText = ReadRepoFile("Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 Standard Visualization Acceptance/Phase128Rviz2TfLaserScanSmoke.cs");
            Assert.Contains("UNITY2FOXGLOVE_ROS2_FOR_UNITY", smokeText, StringComparison.Ordinal);
            var smokeRoot = ParseRvizSampleCSharp(smokeText);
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
            AssertGenericInvocation(ensureEndpoints, "CreatePublisher", "tf2_msgs.msg.TFMessage");
            AssertGenericInvocation(ensureEndpoints, "CreatePublisher", "sensor_msgs.msg.LaserScan");
            AssertNoIdentifier(smokeClass, "QualityOfServiceProfile");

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
            AssertInvokedMethod(isFinite, "IsNaN", receiver: "float");
            AssertInvokedMethod(isFinite, "IsInfinity", receiver: "float");

            var createHeader = GetMethod(smokeClass, "CreateHeader");
            AssertInitializerAssignment(createHeader, "Header", "Stamp", "stamp");
            AssertInitializerAssignment(createHeader, "Header", "Frame_id", "frameId");
            AssertInitializerAssignment(createHeader, "Time", "Nanosec", "nanosec");
            Assert.NotNull(GetMethod(smokeClass, "CreateStamp"));
            Assert.Contains("ROS2 Time.sec is int32", smokeText, StringComparison.Ordinal);
            Assert.Contains("Y2038", smokeText, StringComparison.Ordinal);
            AssertNoStringLiteral(smokeClass, "/clock");

            foreach (var field in new[] { "_runtimeRoot", "_runtimeRootIsPackage", "_assetRuntimePresent", "_lastError", "_publishedTfCount", "_publishedScanCount", "_warnedMissingStartExecutor" })
                AssertFieldExists(smokeClass, field);
            AssertHasStringLiteralContaining(smokeClass, "Import ROS2 For Unity");
            AssertInvokedMethod(GetMethod(smokeClass, "WarnMissingDefine"), "LogWarning", receiver: "Debug");
            AssertHasStringLiteralContaining(smokeClass, "StartExecutor reflection hook was not found");
            AssertHasStringLiteralContaining(smokeClass, "continuing without explicit executor start");

            var rvizText = ReadRepoFile("Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 Standard Visualization Acceptance/rviz2_phase128_tf_laserscan.rviz");
            AssertRvizFixedFrame(rvizText, "map");
            AssertRvizDisplay(rvizText, "rviz_default_plugins/TF", "/tf");
            AssertRvizDisplay(rvizText, "rviz_default_plugins/LaserScan", "/scan");
            AssertRvizForbids(rvizText, "PointCloud2", "MarkerArray", "CameraInfo", "rviz_default_plugins/Image", "sensor_msgs/msg/Image");

            AssertPythonAcceptanceCommon("Scripts/smoke/ros2/phase128_rviz2_acceptance.py", "Scripts/smoke/ros2/launch_phase128_rviz2.py",
                "phase128", "unity2foxglove_phase128_rviz2", "/tf", "/scan", "tf2_msgs/msg/TFMessage", "sensor_msgs/msg/LaserScan");
            var pyCode = StripPythonComments(ReadRepoFile("Scripts/smoke/ros2/phase128_rviz2_acceptance.py"));
            foreach (var token in new[] { "probe_node_list", "node list did not include", "continuing with publisher endpoint and echo checks", "topic info -v /tf (diagnostic)", "map", "base_link", "laser", "math.isfinite" })
                Assert.Contains(token, pyCode, StringComparison.Ordinal);
            var envCode = StripPythonComments(ReadRepoFile(EnvDir + "environment.py"));
            foreach (var token in new[] { "rmw_implementation", "discovery_range" })
                Assert.Contains(token, envCode, StringComparison.Ordinal);

            var csproj = ReadRepoFile("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            Assert.Contains("Phase128Validation.cs", csproj, StringComparison.Ordinal);
        }

        private static void AssertPythonAcceptanceCommon(
            string scriptPath,
            string launcherPath,
            string phaseToken,
            string nodeName,
            string tfTopic,
            string dataTopic,
            string tfType,
            string dataType)
        {
            var scriptRaw = ReadRepoFile(scriptPath);
            var launcherRaw = ReadRepoFile(launcherPath);
            var envCode = StripPythonComments(
                ReadRepoFile(EnvDir + "environment.py") + "\n"
                + ReadRepoFile(EnvDir + "foundation.py") + "\n"
                + ReadRepoFile(EnvDir + "process.py") + "\n"
                + ReadRepoFile(EnvDir + "rviz.py"));
            var scriptCode = StripPythonComments(scriptRaw);
            var launcherCode = StripPythonComments(launcherRaw);

            Assert.Contains("# Purpose:", scriptRaw, StringComparison.Ordinal);
            Assert.Contains("# Purpose:", launcherRaw, StringComparison.Ordinal);
            Assert.Contains("import argparse", scriptCode, StringComparison.Ordinal);
            Assert.Contains("import _ros2_windows_env as ros2env", scriptCode, StringComparison.Ordinal);
            Assert.Contains("ros2env.DEFAULT_ROS2_ROOT", scriptCode, StringComparison.Ordinal);
            Assert.Contains(phaseToken, scriptCode, StringComparison.Ordinal);
            Assert.Contains(nodeName, scriptCode, StringComparison.Ordinal);
            Assert.Contains(tfTopic, scriptCode, StringComparison.Ordinal);
            Assert.Contains(dataTopic, scriptCode, StringComparison.Ordinal);
            Assert.Contains(tfType, scriptCode, StringComparison.Ordinal);
            Assert.Contains(dataType, scriptCode, StringComparison.Ordinal);
            Assert.Contains("node_name=NODE_NAME", scriptCode, StringComparison.Ordinal);

            foreach (var flag in new[] { "--launch-rviz", "--rviz-config", "--rmw", "--discovery-range" })
                Assert.Contains(flag, scriptCode, StringComparison.Ordinal);
            Assert.DoesNotContain("\"run\", \"rviz2\"", scriptCode, StringComparison.Ordinal);
            Assert.DoesNotContain("env[\"ROS_AUTOMATIC_DISCOVERY_RANGE\"] = \"SUBNET\"", scriptCode, StringComparison.Ordinal);

            var launchIdx = scriptCode.IndexOf("launch_rviz_before_echo(", scriptCode.IndexOf("def main(", StringComparison.Ordinal), StringComparison.Ordinal);
            var echoIdx = scriptCode.IndexOf("print(\"--- echo /tf ---\")", StringComparison.Ordinal);
            Assert.True(launchIdx >= 0 && echoIdx > launchIdx, "Expected launch_rviz_before_echo() before /tf echo in main().");

            Assert.Contains("import argparse", launcherCode, StringComparison.Ordinal);
            Assert.Contains("--dry-run", launcherCode, StringComparison.Ordinal);

            foreach (var token in new[]
                     {
                         "ros2-script.py", ".pixi", "\"ros2-windows\"", "ros2_{normalized}",
                         "--no-daemon", "\"topic\", \"info\"", "\"-v\"", "\"node\", \"list\"",
                         "Publisher count:", "Node name:", "--once", "--spin-time",
                         "rviz2.exe", "rviz_ogre_vendor", "gz_math_vendor",
                         "subprocess.Popen", "ROS_AUTOMATIC_DISCOVERY_RANGE", "env.get(\"RMW_IMPLEMENTATION\")"
                     })
            {
                Assert.Contains(token, envCode, StringComparison.Ordinal);
            }
        }

        private static string StripPythonComments(string text)
        {
            return string.Join("\n", text.Split('\n').Where(line => !line.TrimStart().StartsWith("#", StringComparison.Ordinal)));
        }

        private static void AssertRvizFixedFrame(string rvizText, string expected)
            => Assert.Contains("Fixed Frame: " + expected, rvizText, StringComparison.Ordinal);

        private static void AssertRvizDisplay(string rvizText, string displayClass, string topicValue)
        {
            Assert.Contains("Class: " + displayClass, rvizText, StringComparison.Ordinal);
            Assert.Contains("Value: " + topicValue, rvizText, StringComparison.Ordinal);
        }

        private static void AssertRvizForbids(string rvizText, params string[] tokens)
        {
            foreach (var token in tokens)
                Assert.DoesNotContain(token, rvizText, StringComparison.OrdinalIgnoreCase);
        }

        private static CompilationUnitSyntax ParseRvizSampleCSharp(string source)
        {
            var options = new CSharpParseOptions(preprocessorSymbols: new[]
            {
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                "UNITY_EDITOR_WIN",
                "UNITY_STANDALONE_WIN"
            });
            return CSharpSyntaxTree.ParseText(source, options).GetCompilationUnitRoot();
        }

        private static string ReadRepoFile(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected file: " + relativePath);
            return File.ReadAllText(fullPath);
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
                root.DescendantNodes().OfType<GenericNameSyntax>(),
                g => g.Identifier.ValueText == methodName
                     && g.TypeArgumentList.Arguments.Count == 1
                     && g.TypeArgumentList.Arguments[0].ToString() == genericArg);
        }

        private static void AssertNoGenericInvocation(SyntaxNode root, string methodName)
            => Assert.DoesNotContain(root.DescendantNodes().OfType<GenericNameSyntax>(), g => g.Identifier.ValueText == methodName);

        private static void AssertInvokedMethod(SyntaxNode root, string methodName, string receiver = null)
        {
            Assert.Contains(
                root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => GetInvokedMethodName(i.Expression) == methodName
                     && (receiver == null
                         || (i.Expression is MemberAccessExpressionSyntax ma && ma.Expression.ToString() == receiver)));
        }

        private static void AssertNoInvokedMethod(SyntaxNode root, string methodName)
            => Assert.DoesNotContain(root.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => GetInvokedMethodName(i.Expression) == methodName);

        private static void AssertNoMethodStartingWith(SyntaxNode root, string prefix)
            => Assert.DoesNotContain(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => GetInvokedMethodName(i.Expression)?.StartsWith(prefix, StringComparison.Ordinal) == true);

        private static void AssertNoIdentifier(SyntaxNode root, string name)
            => Assert.DoesNotContain(root.DescendantNodes().OfType<IdentifierNameSyntax>(), id => id.Identifier.ValueText == name);

        private static void AssertNoStringLiteral(SyntaxNode root, string value)
            => Assert.DoesNotContain(root.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == value);

        private static void AssertHasStringLiteralContaining(SyntaxNode root, string expected)
            => Assert.Contains(root.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText.Contains(expected, StringComparison.Ordinal));

        private static void AssertNoUintSecCast(SyntaxNode root)
            => Assert.DoesNotContain(root.DescendantNodes().OfType<CastExpressionSyntax>(),
                c => c.Type.ToString() == "uint" && c.Expression.ToString() == "sec");

        private static string GetInvokedMethodName(ExpressionSyntax expr) => expr switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText,
            GenericNameSyntax gen => gen.Identifier.ValueText,
            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
            MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText,
            _ => null
        };
    }
}
