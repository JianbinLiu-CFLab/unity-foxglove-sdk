// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, JSON, and script-pin structural contracts for cart camera and packed PointCloud2 pipelines.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class CameraAndLidarPipelineStructuralContractTests
    {
        private const string ScriptTestPath = "Scripts/smoke/ros2/regression_checks/test_schema_and_timeline_script_contracts.py";
        private const string ScriptTestModule = "Scripts.smoke.ros2.regression_checks.test_schema_and_timeline_script_contracts";
        private const string ScriptTestSha256 = "041a58d5f04ef57c707f1f290ad8e5c0c46c74ee1d8190bca5405ec35191134f";

        private static readonly string[] R2fuEditorSymbols =
        {
            "UNITY_5_3_OR_NEWER",
            "UNITY_EDITOR",
            "UNITY_EDITOR_WIN",
            "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
        };

        [Fact]
        public void CartCameraPipelineAndSampleContracts()
        {
            var profile = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/SensorUnitProfile.cs", null);
            RequireFieldLiteral(profile, "_cameraFrameId", "os_camera");
            RequireFieldLiteral(profile, "_cameraImageTopic", "/unity/sensor/camera/image/compressed");
            RequireFieldLiteral(profile, "_cameraInfoTopic", "/unity/sensor/camera/camera_info");
            RequirePublicProperty(profile, "CameraFrameId", "string");
            RequirePublicProperty(profile, "CameraImageTopic", "string");
            RequirePublicProperty(profile, "CameraInfoTopic", "string");
            RequirePublicProperty(profile, "ModelCameraToSensor", "LidarTIlExtrinsic");
            RequirePublicProperty(profile, "EffectiveCameraToSensor", "LidarTIlExtrinsic");
            RequirePublicProperty(profile, "EffectiveCameraToImu", "LidarTIlExtrinsic");
            RequireMethod(profile, "CopyModelCameraToSensorToOverride");

            var camEditor = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs", null);
            var camEditorStrings = CollectStrings(camEditor);
            RequireLiteralPresent(camEditorStrings, "Provider Payload");
            RequireLiteralPresent(camEditorStrings, "Sensor Unit Profile");
            RequireLiteralPresent(camEditorStrings, "Use Shared Sensor Clock");

            var info = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraInfoPublisher.cs", null);
            RequireMethod(info, "BuildSensorCameraInfoFrame");
            Assert.Contains(info.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "SensorCameraInfoFrame");
            var infoIds = CollectIdentifiers(info);
            Assert.Contains("SensorCameraInfoReady", infoIds);
            Assert.Contains("_sensorUnitProfile", infoIds);
            Assert.Contains("_imagePublisher", infoIds);
            Assert.Contains("SensorCameraCaptureWidth", infoIds);
            Assert.Contains("SensorCameraCaptureHeight", infoIds);
            Assert.Contains("ResolveCameraPoseInParent", infoIds);
            Assert.Contains(info.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_manager.GetSharedSensorClockUnixTime"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "Time.fixedTimeAsDouble");
            Assert.Contains(info.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.Expression.ToString() == "NumericQuaternion"
                    && ma.Name.Identifier.ValueText == "Inverse");

            var infoEditor = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraInfoPublisherEditor.cs", null);
            var infoEditorStrings = CollectStrings(infoEditor);
            foreach (var label in new[]
            {
                "Standalone CameraInfo",
                "Advanced Camera Calibration",
                "Optional TF Anchor",
                "Image Publisher",
                "Use Shared Sensor Clock",
                "Publish Camera TF Anchor",
                "Advanced Transport",
            })
            {
                RequireLiteralPresent(infoEditorStrings, label);
            }

            var pubBase = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisherBase.cs", null);
            var pubBaseIds = CollectIdentifiers(pubBase);
            Assert.Contains("SupportsJsonEncoding", pubBaseIds);
            Assert.Contains("SupportsProtobufEncoding", pubBaseIds);
            Assert.Contains("SupportsMsgPackEncoding", pubBaseIds);

            var pc = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs", null);
            Assert.Contains("PackedPointCloudFrameReady", CollectIdentifiers(pc));

            VerifyNativeAsmdef("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Unity2Foxglove.Ros2ForUnity.Native.asmdef");

            var camBridge = ParseTree("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityCameraNativeBridge.cs", R2fuEditorSymbols);
            var camBridgeInvocations = camBridge.DescendantNodes().OfType<InvocationExpressionSyntax>().ToList();
            Assert.Contains(camBridgeInvocations,
                inv => IsSingleGenericTypeArgumentCall(inv, "FindObjectsByType", "FoxgloveCameraPublisher"));
            Assert.Contains(camBridgeInvocations,
                inv => IsSingleGenericTypeArgumentCall(inv, "FindObjectsByType", "FoxgloveCameraInfoPublisher"));
            Assert.Contains(camBridge.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.Expression.ToString() == "Ros2NativeOutputPolicy"
                    && ma.Name.Identifier.ValueText == "Enabled");
            Assert.Contains(camBridge.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "NormalizeTopic"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "publisher.SensorCameraImageTopic"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "DefaultCompressedImageTopic");
            Assert.Contains(camBridge.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "NormalizeTopic"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "publisher.SensorCameraRawImageTopic"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "DefaultRawImageTopic");
            Assert.Contains(camBridge.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "NormalizeTopic"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "publisher.SensorCameraInfoTopic"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "DefaultCameraInfoTopic");

            var policy = ParseTree("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2NativeOutputPolicy.cs", R2fuEditorSymbols);
            var policyIds = CollectIdentifiers(policy);
            Assert.Contains("FoxRunRos2TransportProvider", policyIds);
            Assert.Contains(policy.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.Expression.ToString() == "_provider"
                    && ma.Name.Identifier.ValueText == "isActiveAndEnabled");

            var camBuilder = ParseTree("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityCameraMessageBuilder.cs", R2fuEditorSymbols);
            RequireMethodWithFirstParam(camBuilder, "BuildCompressedImage", "SensorCompressedImageFrame", "frame");
            RequireMethodWithFirstParam(camBuilder, "BuildCameraInfo", "SensorCameraInfoFrame", "frame");
            Assert.Contains(camBuilder.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "Data" && a.Right.ToString() == "frame.Data");

            var sampleRoot = "Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo";
            var sdkSamplesBase = RepoPath("Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK");
            var versionDirs = Directory.GetDirectories(sdkSamplesBase)
                .Where(d => Directory.Exists(Path.Combine(d, "Virtual LiDAR Maze Demo")))
                .ToArray();
            Assert.Single(versionDirs);
            var versionName = Path.GetFileName(versionDirs[0]);
            var importedRoot = "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK/" + versionName + "/Virtual LiDAR Maze Demo";

            VerifyMazeBootstrap(sampleRoot + "/Phase138MazeDemoBootstrap.cs", checkTopics: true);
            VerifyMazeBuilder(sampleRoot + "/Editor/Phase138MazeDemoSceneBuilder.cs", checkTopics: true);
            VerifyMazeBootstrap(importedRoot + "/Phase138MazeDemoBootstrap.cs", checkTopics: false);
            VerifyMazeBuilder(importedRoot + "/Editor/Phase138MazeDemoSceneBuilder.cs", checkTopics: false);

            var readmeLines = File.ReadAllLines(RepoPath(sampleRoot + "/README.md"));
            Assert.True(readmeLines.Any(l => l.IndexOf("/unity/sensor/camera/image/compressed", StringComparison.Ordinal) >= 0));
            Assert.True(readmeLines.Any(l => l.IndexOf("/unity/sensor/camera/camera_info", StringComparison.Ordinal) >= 0));
            Assert.True(readmeLines.Any(l => l.IndexOf("companion transport packages", StringComparison.Ordinal) >= 0));

            var importedReadmeLines = File.ReadAllLines(RepoPath(importedRoot + "/README.md"));
            Assert.True(importedReadmeLines.Any(l => l.IndexOf("/unity/sensor/camera/camera_info", StringComparison.Ordinal) >= 0));
        }

        [Fact]
        public void PackedPointCloudPipelineAndBridgeContracts()
        {
            VerifyScriptContractPin();

            var mode = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudOutputMode.cs", null);
            var modeIds = CollectIdentifiers(mode);
            Assert.Contains("PackedPointCloudTopic", modeIds);
            Assert.Contains("PackedPointCloudSchema", modeIds);

            var pc = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs", null);
            var pcPacked = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.PackedPointCloud.cs", null);
            var worker = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudWorkerEncoders.cs", null);
            var lidar = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidar.cs", null);
            var lidarPub = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarScanFramePublisher.cs", null);
            var buffers = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarScanBuffers.cs", null);
            var pcEditor = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs", null);

            var pcIds = CollectIdentifiers(pc);
            Assert.Contains("EncodePackedPointCloudRequest", pcIds);
            Assert.Contains("PublishCompletedPackedPointCloudPayload", pcIds);
            Assert.Contains("CanQueueVirtualLidarPackedPointCloudFrame", pcIds);
            Assert.Contains(pc.DescendantNodes().OfType<EventFieldDeclarationSyntax>(),
                ev => ev.Declaration.Type.ToString() == "Action<PackedPointCloudFrame>"
                    && ev.Declaration.Variables.Any(v => v.Identifier.ValueText == "PackedPointCloudFrameReady"));
            Assert.Contains(pc.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression)
                    && b.Left.ToString() == "PackedPointCloudFrameReady"
                    && b.Right.IsKind(SyntaxKind.NullLiteralExpression));
            Assert.Contains(pcPacked.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryQueueVirtualLidarPackedPointCloudFrame");
            Assert.Contains(pcPacked.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "QueueVirtualLidarPackedPointCloud"
                    && m.ParameterList.Parameters.Any(p => p.Identifier.ValueText == "publishNativeFrame"
                        && p.Type.ToString() == "bool"));
            Assert.DoesNotContain(pc.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "QueueVirtualLidarDracoEncode"
                    && m.ParameterList.Parameters.Any(p => p.Identifier.ValueText == "publishNativeFrame"));

            var workerIds = CollectIdentifiers(worker);
            Assert.Contains("BuildPackedPointCloudFrame", workerIds);
            Assert.Contains("BuildVirtualLidarFullStridePooled", workerIds);
            foreach (var namedFlag in new[] { "useAcquisitionFrameCoordinates", "preserveSourcePointCount", "preferPooledBufferRetention" })
            {
                Assert.Contains(worker.DescendantNodes().OfType<ArgumentSyntax>(),
                    a => a.NameColon != null
                        && a.NameColon.Name.Identifier.ValueText == namedFlag
                        && a.Expression.IsKind(SyntaxKind.TrueLiteralExpression));
            }

            Assert.Contains("UseNativePointCloudSnapshotPath", CollectIdentifiers(lidar));
            Assert.Contains("TryPublishNativePackedPointCloudScan", CollectIdentifiers(lidarPub));
            RequireLiteralPresent(CollectStrings(pcEditor), "Packed Provider Frame");

            RequirePublicProperty(pc, "IsPackedPointCloudOutput", "bool");
            RequirePublicProperty(pc, "PackedPointCloudTopic", "string");
            RequirePublicProperty(pc, "PointCloudFrameId", "string");
            RequirePublicProperty(pc, "PublishPackedPointCloudTfAnchor", "bool");
            RequirePublicProperty(pc, "PackedPointCloudTfParentFrame", "string");
            RequirePublicProperty(pc, "PackedPointCloudTfChildFrame", "string");
            Assert.Contains(pc.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword))
                    && f.Declaration.Type.ToString() == "bool"
                    && f.Declaration.Variables.Any(v =>
                        v.Identifier.ValueText == "_publishPackedPointCloudTfAnchor"
                        && (v.Initializer == null || v.Initializer.Value.IsKind(SyntaxKind.FalseLiteralExpression))));
            Assert.DoesNotContain("EnsurePackedPointCloudTfAnchorInitialized", CollectIdentifiers(pc));

            var pcEditorStrings = CollectStrings(pcEditor);
            foreach (var label in new[] { "Optional TF Anchor", "Publish PackedPointCloud TF Anchor", "TF Parent Frame", "TF Child Frame" })
            {
                RequireLiteralPresent(pcEditorStrings, label);
            }

            VerifyNativeAsmdef("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Unity2Foxglove.Ros2ForUnity.Native.asmdef");

            var bridge = ParseTree("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityPackedPointCloudBridge.cs", R2fuEditorSymbols);
            var bridgeIds = CollectIdentifiers(bridge);
            foreach (var token in new[]
            {
                "RuntimeInitializeOnLoadMethod",
                "FindFirstObjectByType",
                "Ros2ForUnityPackedPointCloudBridge",
                "GetComponentsInChildren",
                "CreateSensorPublisher",
                "PublishTfAnchor",
                "ResolveDynamicTfAnchor",
                "OnApplicationQuitting",
                "IsShuttingDown",
                "_ros2RuntimeWasReady",
                "BeginShutdown",
            })
            {
                Assert.Contains(token, bridgeIds);
            }
            Assert.Contains(bridge.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                    && a.Left.ToString() == "_source.PackedPointCloudFrameReady"
                    && a.Right.ToString() == "OnPackedPointCloudFrameReady");
            Assert.Contains(bridge.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.Expression.ToString() == "Ros2NativeOutputPolicy"
                    && ma.Name.Identifier.ValueText == "Enabled");
            Assert.Contains(bridge.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "TfAnchorTopic"
                    && v.Initializer != null
                    && IsStringLiteral(v.Initializer.Value, "/tf"));
            Assert.Contains(bridge.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Name is GenericNameSyntax gen
                    && gen.Identifier.ValueText == "CreatePublisher"
                    && gen.TypeArgumentList.Arguments.Count == 1
                    && gen.TypeArgumentList.Arguments[0].ToString() == "tf2_msgs.msg.TFMessage"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "TfAnchorTopic");
            Assert.Contains(bridge.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.Expression.ToString() == "PackedPointCloudTfAnchorResolver"
                    && ma.Name.Identifier.ValueText == "Resolve");
            Assert.Contains(bridge.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.Expression.ToString() == "Application"
                    && ma.Name.Identifier.ValueText == "quitting");
            RequireLiteralPresent(CollectStrings(bridge), "PointCloud2 Native DDS ready");

            var pcBuilder = ParseTree("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityPointCloud2MessageBuilder.cs", R2fuEditorSymbols);
            RequireMethodWithFirstParam(pcBuilder, "Build", "PackedPointCloudFrame", "frame");
            Assert.Contains(pcBuilder.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "Data" && a.Right.ToString() == "frame.Data");

            Assert.Contains(lidar.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "_maxRaycastCommandsPerFixedUpdate"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "6144");
            Assert.Contains(lidar.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_scanBuffers.BudgetColumnsPerTick"
                    && inv.ArgumentList.Arguments.Count == 1
                    && (inv.ArgumentList.Arguments[0].Expression.ToString() == "_configurationLifecycle.Configuration.MaxRaycastCommandsPerFixedUpdate"
                        || inv.ArgumentList.Arguments[0].Expression.ToString() == "_activeConfiguration.MaxRaycastCommandsPerFixedUpdate"));
            Assert.Contains(lidar.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "StartNewScan"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "Time.fixedTimeAsDouble");
            Assert.Contains(buffers.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression != null
                    && r.Expression.ToString() == "Math.Max(1, maxRaycastCommandsPerFixedUpdate / perColumn)");
        }

        private static void VerifyMazeBootstrap(string relPath, bool checkTopics)
        {
            var root = ParseTree(relPath, null);
            var ids = CollectIdentifiers(root);
            var strings = CollectStrings(root);
            RequireLiteralPresent(strings, "CartCameraMount");
            Assert.Contains("FoxgloveCameraInfoPublisher", ids);
            RequireLiteralPresent(strings, "_imagePublisher");
            Assert.Contains(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.Expression.ToString() == "PointCloudOutputMode"
                    && ma.Name.Identifier.ValueText == "Draco");
            Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "cartCameraMount.gameObject.SetActive"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "cameraGo.AddComponent<FoxgloveCameraPublisher>");
            if (checkTopics)
            {
                RequireLiteralPresent(strings, "_useSharedSensorClock");
                RequireLiteralPresent(strings, "/unity/point_cloud_draco");
                RequireLiteralPresent(strings, "/unity/sensor/camera/image/compressed");
                RequireLiteralPresent(strings, "/unity/sensor/camera/camera_info");
                RequireLiteralPresent(strings, "/unity/camera");
                Assert.Contains(root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "sensorCameraInfoPublisher.enabled"
                        && a.Right.IsKind(SyntaxKind.FalseLiteralExpression));
            }
        }

        private static void VerifyMazeBuilder(string relPath, bool checkTopics)
        {
            var root = ParseTree(relPath, null);
            var ids = CollectIdentifiers(root);
            var strings = CollectStrings(root);
            RequireLiteralPresent(strings, "CartCameraMount");
            Assert.Contains("FoxgloveCameraInfoPublisher", ids);
            RequireLiteralPresent(strings, "_imagePublisher");
            Assert.Contains(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.Expression.ToString() == "PointCloudOutputMode"
                    && ma.Name.Identifier.ValueText == "Draco");
            Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "cartCameraMount.SetActive"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "camGo.AddComponent<FoxgloveCameraPublisher>");
            if (checkTopics)
            {
                RequireLiteralPresent(strings, "_useSharedSensorClock");
                RequireLiteralPresent(strings, "/unity/point_cloud_draco");
                RequireLiteralPresent(strings, "/unity/sensor/camera/image/compressed");
                RequireLiteralPresent(strings, "/unity/sensor/camera/camera_info");
                RequireLiteralPresent(strings, "/unity/camera");
                Assert.Contains(root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "sensorCamInfoPub.enabled"
                        && a.Right.IsKind(SyntaxKind.FalseLiteralExpression));
            }
        }

        private static void VerifyNativeAsmdef(string relPath)
        {
            using (var doc = JsonDocument.Parse(File.ReadAllBytes(RepoPath(relPath))))
            {
                var refs = doc.RootElement.GetProperty("references").EnumerateArray().Select(e => e.GetString()).ToList();
                var defines = doc.RootElement.GetProperty("defineConstraints").EnumerateArray().Select(e => e.GetString()).ToList();
                Assert.Contains("Unity2Foxglove.Ros2ForUnity.Runtime", refs);
                Assert.Contains("UNITY2FOXGLOVE_ROS2_FOR_UNITY", defines);
            }
        }

        private static void VerifyScriptContractPin()
        {
            var fullPath = RepoPath(ScriptTestPath);
            var normalized = File.ReadAllText(fullPath, Encoding.UTF8).Replace("\r\n", "\n");
            using (var sha = SHA256.Create())
            {
                var digest = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(normalized)))
                    .Replace("-", string.Empty)
                    .ToLowerInvariant();
                Assert.Equal(ScriptTestSha256, digest);
            }

            var invLines = File.ReadAllLines(RepoPath("Scripts/release/regression_inventory.py"));
            var regLines = File.ReadAllLines(RepoPath("Scripts/release/regression_checks/test_regression_inventory.py"));
            Assert.True(invLines.Any(l => l.IndexOf("\"" + ScriptTestModule + "\"", StringComparison.Ordinal) >= 0));
            Assert.True(regLines.Any(l => l.IndexOf("\"" + ScriptTestModule + "\"", StringComparison.Ordinal) >= 0));
        }

        private static void RequireFieldLiteral(SyntaxNode root, string fieldName, string expectedValue)
        {
            Assert.Contains(root.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == fieldName
                    && v.Initializer != null
                    && IsStringLiteral(v.Initializer.Value, expectedValue));
        }

        private static void RequirePublicProperty(SyntaxNode root, string propertyName, string typeName)
        {
            Assert.Contains(root.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == propertyName
                    && p.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && p.Type.ToString() == typeName);
        }

        private static void RequireMethod(SyntaxNode root, string methodName)
        {
            Assert.Contains(root.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == methodName);
        }

        private static void RequireMethodWithFirstParam(SyntaxNode root, string methodName, string paramType, string paramName)
        {
            Assert.Contains(root.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == methodName
                    && m.ParameterList.Parameters.Count >= 1
                    && m.ParameterList.Parameters[0].Type.ToString() == paramType
                    && m.ParameterList.Parameters[0].Identifier.ValueText == paramName);
        }

        private static void RequireLiteralPresent(List<string> literals, string needle)
        {
            Assert.True(literals.Any(s => s.IndexOf(needle, StringComparison.Ordinal) >= 0), "Missing literal: " + needle);
        }

        private static bool IsSingleGenericTypeArgumentCall(InvocationExpressionSyntax inv, string methodName, string typeArgument)
        {
            var target = inv.Expression is MemberAccessExpressionSyntax ma ? ma.Name : inv.Expression;
            return target is GenericNameSyntax gen
                && gen.Identifier.ValueText == methodName
                && gen.TypeArgumentList.Arguments.Count == 1
                && gen.TypeArgumentList.Arguments[0].ToString() == typeArgument;
        }

        private static bool IsStringLiteral(ExpressionSyntax expr, string expected)
            => expr is LiteralExpressionSyntax lit
                && lit.IsKind(SyntaxKind.StringLiteralExpression)
                && lit.Token.ValueText == expected;

        private static HashSet<string> CollectIdentifiers(SyntaxNode root)
            => new HashSet<string>(
                root.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken)).Select(t => t.ValueText),
                StringComparer.Ordinal);

        private static List<string> CollectStrings(SyntaxNode root)
            => root.DescendantTokens()
                .Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                .Select(t => t.ValueText)
                .ToList();

        private static string RepoPath(string relativePath)
            => Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static SyntaxNode ParseTree(string relativePath, string[] symbols)
        {
            var fullPath = RepoPath(relativePath);
            var options = symbols == null
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(symbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options, path: fullPath).GetRoot();
        }
    }
}
