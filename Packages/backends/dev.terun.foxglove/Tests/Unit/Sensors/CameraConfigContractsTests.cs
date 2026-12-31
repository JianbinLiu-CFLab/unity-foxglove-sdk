// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Consolidated Sensors contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class CameraConfigContractsTests
    {
        [Fact]
        public void CameraAndTypedPublisherContracts()
        {
            var camera = ParseCSharpDirectory("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers", "FoxgloveCameraPublisher*.cs");
            var runtimeLock = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraOutputModeRuntimeLock.cs");
            Assert.Contains(runtimeLock.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && f.Declaration.Type.ToString() == "CameraOutputMode"
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_lockedMode"));
            Assert.Contains(camera.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_outputModeRuntimeLock.Resolve"
                     && i.ArgumentList.Arguments.Count >= 2
                     && i.ArgumentList.Arguments[0].ToString() == "_outputMode"
                     && i.ArgumentList.Arguments[1].ToString() == "Application.isPlaying");
            var camEnable = GetMethod(camera, "OnEnable");
            var lockCall = camEnable.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => IsInvokedMethodName(i.Expression, "LockRuntimeOutputMode"));
            var baseEnableCall = camEnable.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "base.OnEnable");
            Assert.True(lockCall.Span.End < baseEnableCall.SpanStart);

            var cameraSession = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/CameraVideoSidecarSession.cs");
            AssertLocalInitialized(camera, "renderUnixNs", "CurrentLogTimeNs");
            Assert.Contains(camera.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "OnReadbackComplete")
                     && i.ArgumentList.Arguments.Select(a => a.ToString()).SequenceEqual(new[] { "req", "captureIdentity" }));
            AssertInvokedMethodWithArgs(camera, "PublishJpegFrame", "req", "identity");
            AssertInvokedMethodWithArgs(camera, "SubmitVideoFrame", "req", "profile", "identity");
            AssertInvokedMethod(camera, "SubmitVideoFrame", receiver: "_videoPublishPipeline");
            Assert.Contains(cameraSession.DescendantNodes().OfType<DeclarationPatternSyntax>(),
                p => p.Type.ToString() == "ITimestampedCameraVideoEncoderSidecar" && p.Designation.ToString() == "timestampedSidecar");
            Assert.Contains(cameraSession.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "timestampedSidecar.TrySubmitFrame"
                     && i.ArgumentList.Arguments.Select(a => a.ToString()).SequenceEqual(new[] { "frameBytes", "timestampNs" }));
            AssertInvokedMethod(camera, "TryDrainEncodedAccessUnits", receiver: "pipeline");
            Assert.Contains(cameraSession.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "publishAccessUnit")
                     && i.ArgumentList.Arguments.Select(a => a.ToString()).SequenceEqual(new[] { "accessUnit.Data", "accessUnit.TimestampNs", "videoFormat" }));

            var legacy = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCompressedVideoCameraPublisher.cs");
            AssertLocalInitialized(legacy, "renderUnixNs", "CurrentLogTimeNs");
            Assert.Contains(legacy.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "TrySubmitFrame")
                     && i.ArgumentList.Arguments.Select(a => a.ToString()).SequenceEqual(new[] { "frameBytes", "renderUnixNs" }));
            Assert.Contains(legacy.DescendantNodes().OfType<ConditionalExpressionSyntax>(),
                c => c.Condition.ToString() == "accessUnit.TimestampNs == 0UL"
                     && c.WhenTrue.ToString() == "CurrentLogTimeNs"
                     && c.WhenFalse.ToString() == "accessUnit.TimestampNs");

            var contract = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/ICameraVideoEncoderSidecar.cs");
            var tsInterface = Assert.Single(contract.DescendantNodes().OfType<InterfaceDeclarationSyntax>(),
                it => it.Identifier.ValueText == "ITimestampedCameraVideoEncoderSidecar");
            Assert.Contains(tsInterface.BaseList?.Types ?? default, t => t.Type.ToString() == "ICameraVideoEncoderSidecar");
            Assert.Contains(tsInterface.Members.OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TrySubmitFrame"
                     && m.ParameterList.Parameters.Select(p => p.Type?.ToString() + " " + p.Identifier.ValueText)
                         .SequenceEqual(new[] { "byte[] frame", "ulong timestampNs" }));
            Assert.Contains(tsInterface.Members.OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryDequeueEncodedAccessUnit"
                     && m.ParameterList.Parameters.Single().Modifiers.Any(SyntaxKind.OutKeyword)
                     && m.ParameterList.Parameters.Single().Type?.ToString() == "EncodedVideoAccessUnit");

            var accessUnit = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/EncodedVideoAccessUnit.cs");
            var auStruct = Assert.Single(accessUnit.DescendantNodes().OfType<StructDeclarationSyntax>(),
                s => s.Identifier.ValueText == "EncodedVideoAccessUnit");
            Assert.True(auStruct.Modifiers.Any(SyntaxKind.PublicKeyword));
            Assert.True(auStruct.Modifiers.Any(SyntaxKind.ReadOnlyKeyword));
            Assert.Contains(auStruct.Members.OfType<PropertyDeclarationSyntax>(),
                p => p.Modifiers.Any(SyntaxKind.PublicKeyword) && p.Type.ToString() == "ulong" && p.Identifier.ValueText == "TimestampNs");

            var pc = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            var slot = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudPendingFrameSlot.cs");
            Assert.Contains(pc.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Type.ToString() == "PointCloudPendingFrameSlot"
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_pendingFrameSlot"));
            AssertInvokedMethodWithArgs(pc, "SetFrame", "frame");
            AssertLocalInitializedByCall(pc, "pendingFrame", "Take");
            var setFrameLock = GetGateLockBlock(GetMethod(slot, "SetFrame"));
            Assert.Contains(setFrameLock.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression) && b.Left.ToString() == "_frame" && b.Right.IsKind(SyntaxKind.NullLiteralExpression));
            AssertAssignment(setFrameLock, "_frame", "frame");
            AssertIdentifierToken(setFrameLock, "_warnedReplacementDrop");
            var takeLock = GetGateLockBlock(GetMethod(slot, "Take"));
            AssertLocalInitialized(takeLock, "frame", "_frame");
            AssertAssignment(takeLock, "_frame", "null");
            AssertAssignment(GetGateLockBlock(GetMethod(slot, "ResetReplacementWarning")), "_warnedReplacementDrop", "false");

            var tf = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveTransformPublisher.cs");
            AssertIdentifierToken(tf, "ResolvedParentFrameId");
            AssertInvokedMethodWithArgs(tf, "SanitizeFrameId", "_parentFrameId");
            AssertAssignment(tf, "ParentFrameId", "ResolvedParentFrameId");
            Assert.Contains(tf.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "ResolveTransform"
                     && m.ParameterList.Parameters.Count == 2
                     && m.ParameterList.Parameters[0].Modifiers.Any(SyntaxKind.OutKeyword)
                     && m.ParameterList.Parameters[1].Modifiers.Any(SyntaxKind.OutKeyword));
            AssertAssignment(tf, "Timestamp", "FoxgloveProtoBuilderUtil.ToTimestamp(unixNs)");

            var cube = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveSceneCubePublisher.cs");
            Assert.Contains(cube.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.CoalesceAssignmentExpression)
                     && a.Left.ToString() == "providerMessage"
                     && a.Right.ToString() == "CreateProtobufSceneUpdate(unixNs)");
            AssertInvokedMethod(cube, "PublishOrdinaryTransport");
            AssertAssignment(cube, "Timestamp", "FoxgloveProtoBuilderUtil.ToTimestamp(unixNs)");
            AssertLocalInitialized(cube, "message", "null");
            Assert.Contains(cube.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "publishWebSocket && encodingResolution.Effective == PublisherEffectiveEncoding.Protobuf");
            AssertAssignment(cube, "providerMessage", "CreateProtobufSceneUpdate(unixNs)");
        }

        /// <summary>
        /// Verifies Phase138M camera/publisher ROS-free boundaries, Maze Demo code and README, and registry wiring.
        /// </summary>
        [Fact]
        public void CameraMazeBoundariesDocsAndRegistryContractsHold()
        {
            var resolverRoots = B3R2ParseRequiredSourceSet(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraSensorProfileResolver.cs");
            B3R2AssertNoSymbolOrLiteralContaining(resolverRoots, "Ros2Cdr", StringComparison.Ordinal);
            B3R2AssertNoSymbolOrLiteralContaining(resolverRoots, "sensor_msgs", StringComparison.Ordinal);
            B3R2AssertNoSymbolOrLiteralContaining(resolverRoots, "tf2_msgs", StringComparison.Ordinal);

            var cameraEditorRoots = B3R2ParseRequiredSourceSet(
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.cs",
                B3R2CameraPublisherEditorSiblings);
            B3R2AssertNoStringLiteralContaining(cameraEditorRoots, "ROS2 Outputs", StringComparison.Ordinal);
            B3R2AssertNoStringLiteralContaining(cameraEditorRoots, "Publish CompressedImage DDS", StringComparison.Ordinal);

            var cameraInfoRoots = B3R2ParseRequiredSourceSet(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraInfoPublisher.cs");
            B3R2AssertNoSymbolOrLiteralContaining(cameraInfoRoots, "Ros2Cdr", StringComparison.Ordinal);
            B3R2AssertNoSymbolOrLiteralContaining(cameraInfoRoots, "Ros2PublisherSchemaNames", StringComparison.Ordinal);
            B3R2AssertNoSymbolOrLiteralContaining(cameraInfoRoots, "sensor_msgs", StringComparison.Ordinal);
            B3R2AssertNoSymbolOrLiteralContaining(cameraInfoRoots, "tf2_msgs", StringComparison.Ordinal);

            var publisherBaseRoots = B3R2ParseRequiredSourceSet(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.cs",
                B3R2PublisherBaseSiblings);
            foreach (var root in publisherBaseRoots)
            {
                var ros2EncodingAccess = root.DescendantNodes()
                    .OfType<MemberAccessExpressionSyntax>()
                    .Where(ma => string.Equals(ma.Expression.ToString(), "PublisherEffectiveEncoding", StringComparison.Ordinal)
                                 && string.Equals(ma.Name.Identifier.ValueText, "Ros2", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(ros2EncodingAccess);
            }

            var outputPolicyRoots = B3R2ParseRequiredSourceSet(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2NativeOutputPolicy.cs");
            B3R2AssertNoSymbolOrLiteralContaining(outputPolicyRoots, "_ros2NativeEnabled", StringComparison.Ordinal);

            var sdkSamplesBase = Path.Combine(
                RoslynNegativeContractAssert.LocateRepositoryRoot(),
                "Unity2Foxglove", "Assets", "Samples", "Unity2Foxglove SDK");
            var sampleVersionDirs = Directory.GetDirectories(sdkSamplesBase)
                .Where(d => Directory.Exists(Path.Combine(d, "Virtual LiDAR Maze Demo")))
                .ToArray();
            Assert.Single(sampleVersionDirs);
            var importedDemoRoot = "Unity2Foxglove/Assets/Samples/Unity2Foxglove SDK/"
                + Path.GetFileName(sampleVersionDirs[0])
                + "/Virtual LiDAR Maze Demo";

            var mazeCodePaths = new[]
            {
                "Packages/backends/dev.terun.foxglove/Samples~/Virtual LiDAR Maze Demo/VirtualLidarMazeDemoBootstrap.cs",
                "Packages/backends/dev.terun.foxglove/Samples~/Virtual LiDAR Maze Demo/Editor/VirtualLidarMazeDemoSceneBuilder.cs",
                importedDemoRoot + "/VirtualLidarMazeDemoBootstrap.cs",
                importedDemoRoot + "/Editor/VirtualLidarMazeDemoSceneBuilder.cs",
            };
            foreach (var path in mazeCodePaths)
            {
                var roots = B3R2ParseRequiredSourceSet(path);
                B3R2AssertNoSymbolOrLiteralContaining(roots, "_publishStandardRos2", StringComparison.Ordinal);
            }

            foreach (var builderPath in new[]
            {
                "Packages/backends/dev.terun.foxglove/Samples~/Virtual LiDAR Maze Demo/Editor/VirtualLidarMazeDemoSceneBuilder.cs",
                importedDemoRoot + "/Editor/VirtualLidarMazeDemoSceneBuilder.cs",
            })
            {
                var roots = B3R2ParseRequiredSourceSet(builderPath);
                B3R2AssertNoSymbolOrLiteralContaining(roots, "VirtualLidarPointCloud2Sample", StringComparison.Ordinal);
            }

            var mazeReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Samples~/Virtual LiDAR Maze Demo/README.md");
            var mazeReadmeLines = B3R2AllDocLines(mazeReadme);
            B3R2AssertContainsLine(mazeReadmeLines, "/unity/sensor/camera/image/compressed", StringComparison.Ordinal);
            B3R2AssertContainsLine(mazeReadmeLines, "/unity/sensor/camera/camera_info", StringComparison.Ordinal);
            B3R2AssertContainsLine(mazeReadmeLines, "companion transport packages", StringComparison.Ordinal);
            Assert.DoesNotContain(mazeReadmeLines, l => l.IndexOf("ROS2 Native (R2FU)", StringComparison.Ordinal) >= 0);
            Assert.DoesNotContain(mazeReadmeLines, l => l.IndexOf("PointCloud2 Native", StringComparison.Ordinal) >= 0);
        }

        /// <summary>
        /// Verifies Phase 164-13 time utility, Phase 164-14 warning/hub caches, and Phase 164-15/16 camera/video contracts.
        /// </summary>
        [Fact]
        public void TimingHubAndCameraHotPathContractsHold()
        {
            var timeRoots = B1cHotParseAcrossProfiles(TimeUtilPath);
            var nowMethods = B1cHotFindMethods(timeRoots, "NowUnixTimeNs");
            Assert.NotEmpty(nowMethods);
            foreach (var method in nowMethods)
            {
                var utcNowAccesses = method.DescendantNodes()
                    .OfType<MemberAccessExpressionSyntax>()
                    .Where(m => string.Equals(m.Name.Identifier.ValueText, "UtcNow", StringComparison.Ordinal)
                                && (string.Equals(m.Expression.ToString(), "DateTimeOffset", StringComparison.Ordinal)
                                    || string.Equals(m.Expression.ToString(), "DateTime", StringComparison.Ordinal)))
                    .ToArray();
                Assert.Empty(utcNowAccesses);
            }

            var pubRoots = B1cHotParseAcrossProfiles(PublisherBasePath);
            var fallbackMethods = B1cHotFindMethods(pubRoots, "WarnIfEncodingFallback");
            var mismatchMethods = B1cHotFindMethods(pubRoots, "WarnEncodingMismatch");
            Assert.NotEmpty(fallbackMethods);
            Assert.NotEmpty(mismatchMethods);
            B1cHotAssertNoInterpolatedPrefix(fallbackMethods, "fallback:");
            B1cHotAssertNoInterpolatedPrefix(mismatchMethods, "mismatch:");

            var hubRoots = B1cHotParseAcrossProfiles(LogHubPath);
            var scheduledMethods = B1cHotFindMethods(hubRoots, "TryPublishScheduled");
            Assert.NotEmpty(scheduledMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(scheduledMethods, "FoxgloveLog_GetTopic",
                call => call.ArgumentList.Arguments.Count == 1
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "topicIndex", StringComparison.Ordinal));

            var captureRoots = B1cHotParseAcrossProfiles(CameraCaptureResourcesPath);
            var ensureMethods = B1cHotFindMethods(captureRoots, "Ensure");
            Assert.NotEmpty(ensureMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(ensureMethods, "CopyFrom",
                call => call.ArgumentList.Arguments.Count == 1
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "_sourceCamera", StringComparison.Ordinal));
            foreach (var method in ensureMethods)
            {
                var staleResolvedChecks = method.DescendantNodes()
                    .OfType<BinaryExpressionSyntax>()
                    .Where(b => b.IsKind(SyntaxKind.LogicalAndExpression)
                                && b.Right is PrefixUnaryExpressionSyntax pref
                                && pref.IsKind(SyntaxKind.LogicalNotExpression)
                                && string.Equals(pref.Operand.ToString(), "_sourceCameraResolved", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(staleResolvedChecks);
            }

            var timingRoots = B1cHotParseAcrossProfiles(CameraReadbackTimingPath);
            foreach (var root in timingRoots)
            {
                var dicts = root.DescendantNodes()
                    .OfType<GenericNameSyntax>()
                    .Where(g => string.Equals(g.Identifier.ValueText, "Dictionary", StringComparison.Ordinal)
                                && g.TypeArgumentList.Arguments.Count == 2
                                && string.Equals(g.TypeArgumentList.Arguments[0].ToString(), "ulong", StringComparison.Ordinal)
                                && string.Equals(g.TypeArgumentList.Arguments[1].ToString(), "long", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(dicts);
                Assert.Empty(root.DescendantNodes().OfType<LockStatementSyntax>());
            }

            var videoPipeRoots = B1cHotParseAcrossProfiles(CameraVideoPipelinePath);
            Assert.Empty(B1cHotFindMethods(videoPipeRoots, "EnsureRgbScratch"));
            var submitVideoMethods = B1cHotFindMethods(videoPipeRoots, "SubmitVideoFrame");
            Assert.NotEmpty(submitVideoMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(submitVideoMethods, "ToArray",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "frameBytes", StringComparison.Ordinal));

            var jpegPipeRoots = B1cHotParseAcrossProfiles(CameraJpegPipelinePath);
            RoslynNegativeContractAssert.AssertNoInvocation(jpegPipeRoots, "ToArray",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "frameBytes", StringComparison.Ordinal));

            var camInfoEdRoots = B1cHotParseAcrossProfiles(CameraInfoEditorPath);
            var getFieldTypeMethods = B1cHotFindMethods(camInfoEdRoots, "GetObjectFieldType");
            Assert.NotEmpty(getFieldTypeMethods);
            foreach (var method in getFieldTypeMethods)
            {
                var propNameSwitches = method.DescendantNodes()
                    .OfType<SwitchStatementSyntax>()
                    .Where(s => string.Equals(s.Expression.ToString(), "property.name", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(propNameSwitches);
            }

            var mfRoots = B1cHotParseAcrossProfiles(MediaFoundationSidecarPath);
            var mfEnqueueMethods = B1cHotFindMethods(mfRoots, "EnqueueAccessUnit");
            Assert.NotEmpty(mfEnqueueMethods);
            foreach (var method in mfEnqueueMethods)
            {
                var optionLookups = method.DescendantNodes()
                    .OfType<ConditionalAccessExpressionSyntax>()
                    .Where(c => string.Equals(c.Expression.ToString(), "_options", StringComparison.Ordinal)
                                && c.WhenNotNull.ToString().Contains("MaxOutputQueue", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(optionLookups);
            }
        }

        /// <summary>
        /// Verifies Phase 138S IMU and Phase 138T Camera/Transform native DDS boundary contracts.
        /// </summary>
        [Fact]
        public void ImuAndCameraDdsContractsHold()
        {
            var imuEditorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Editor/Sensors/VirtualImuEditor.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(
                imuEditorRoots,
                "LabelField",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "EditorGUI", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Count > 0
                    && string.Equals(inv.ArgumentList.Arguments[0].Expression.ToString(), "labelRect", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(
                imuEditorRoots,
                "PrefixLabel",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "EditorGUILayout", StringComparison.Ordinal));
            B1aS138AssertNoStringOrInterpolatedFragment(
                imuEditorRoots,
                new[] { "Publish On Start", "Enable Noise", "Noise (future)" },
                "VirtualImuEditor must not render legacy Publish On Start or Noise controls.");

            var imuRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Imu/VirtualImu.cs");
            var imuUpdates = imuRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "Update"))
                .ToArray();
            Assert.NotEmpty(imuUpdates);
            RoslynNegativeContractAssert.AssertNoInvocation(
                imuUpdates,
                "Dequeue",
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && string.Equals(ma.Expression.ToString(), "_queue", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(imuUpdates, "_publishImuNative");

            var imuBuilderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityImuMessageBuilder.cs");
            var forbiddenCovProps = new HashSet<string>(StringComparer.Ordinal)
            {
                "Orientation_covariance", "Angular_velocity_covariance", "Linear_acceleration_covariance",
            };
            foreach (var root in imuBuilderRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(assign =>
                        assign.IsKind(SyntaxKind.SimpleAssignmentExpression)
                        && ((assign.Left is IdentifierNameSyntax id && forbiddenCovProps.Contains(id.Identifier.ValueText))
                            || (assign.Left is MemberAccessExpressionSyntax ma && forbiddenCovProps.Contains(ma.Name.Identifier.ValueText)))),
                    "Ros2ForUnityImuMessageBuilder must not assign read-only generated covariance arrays.");
            }

            var camEditorPaths = B1aS138CollectCameraEditorPartials();
            var camEditorRoots = camEditorPaths
                .SelectMany(p => RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(p))
                .ToArray();
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(camEditorRoots, "publishStandardRos2RawImage");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(camEditorRoots, "DrawRos2OutputsSection");
            B1aS138AssertNoStringOrInterpolatedFragment(
                camEditorRoots,
                new[] { "ROS2", "DDS" },
                "FoxgloveCameraPublisherEditor must not expose ROS2 or DDS Inspector wording.");

            using (var nativeAsmdef = StructuredConfigContract.LoadJsonDocument(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Unity2Foxglove.Ros2ForUnity.Native.asmdef"))
            {
                var references = nativeAsmdef.RootElement.GetProperty("references")
                    .EnumerateArray()
                    .Select(e => e.GetString() ?? string.Empty)
                    .ToArray();
                Assert.DoesNotContain("Unity.FoxgloveSDK.Runtime", references);
            }

            var transformRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveTransformPublisher.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(transformRoots, "tf2_msgs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(transformRoots, "ROS2");
        }

        private static BlockSyntax GetGateLockBlock(MethodDeclarationSyntax method)
        {
            var lockStmt = Assert.Single(method.DescendantNodes().OfType<LockStatementSyntax>(),
                l => l.Expression.ToString() == "_gate");
            return Assert.IsType<BlockSyntax>(lockStmt.Statement);
        }

        private static string RepoFullPath(string relativePath)
            => Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static CompilationUnitSyntax ParseCSharp(string relativePath, params string[] symbols)
        {
            var fullPath = RepoFullPath(relativePath);
            Assert.True(File.Exists(fullPath), "Missing C# file: " + relativePath);
            var options = new CSharpParseOptions(preprocessorSymbols: symbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static CompilationUnitSyntax ParseCSharpDirectory(string relativeDir, string searchPattern)
        {
            var roots = Directory.GetFiles(RepoFullPath(relativeDir), searchPattern)
                .OrderBy(p => p, StringComparer.Ordinal)
                .Select(p => CSharpSyntaxTree.ParseText(File.ReadAllText(p)).GetCompilationUnitRoot())
                .ToArray();
            return SyntaxFactory.CompilationUnit(
                SyntaxFactory.List<ExternAliasDirectiveSyntax>(),
                SyntaxFactory.List(roots.SelectMany(r => r.Usings)),
                SyntaxFactory.List<AttributeListSyntax>(),
                SyntaxFactory.List(roots.SelectMany(r => r.Members)));
        }

        private static MethodDeclarationSyntax GetMethod(SyntaxNode root, string name)
            => Assert.Single(root.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == name);

        private static void AssertLocalInitialized(SyntaxNode root, string name, string initText)
            => Assert.Contains(root.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == name && v.Initializer?.Value.ToString() == initText);

        private static void AssertLocalInitializedByCall(SyntaxNode root, string name, string callName, string singleArg = null)
            => Assert.Contains(root.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == name
                     && v.Initializer?.Value is InvocationExpressionSyntax inv
                     && IsInvokedMethodName(inv.Expression, callName)
                     && (singleArg == null
                         || (inv.ArgumentList.Arguments.Count == 1
                             && inv.ArgumentList.Arguments[0].Expression.ToString() == singleArg)));

        private static void AssertAssignment(SyntaxNode root, string left, string right)
            => Assert.Contains(root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression) && a.Left.ToString() == left && a.Right.ToString() == right);

        private static void AssertInvokedMethod(SyntaxNode root, string methodName, string receiver = null)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName)
                     && (receiver == null || (i.Expression is MemberAccessExpressionSyntax ma && ma.Expression.ToString() == receiver)));

        private static void AssertInvokedMethodWithArgs(SyntaxNode root, string methodName, params string[] args)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName)
                     && args.All(arg => i.ArgumentList.Arguments.Any(a => a.ToString() == arg)));

        private static void AssertIdentifierToken(SyntaxNode root, string name)
            => Assert.Contains(root.DescendantTokens(), t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == name);

        private static bool IsInvokedMethodName(ExpressionSyntax expr, string expected) => expr switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText == expected,
            GenericNameSyntax gen => gen.Identifier.ValueText == expected,
            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText == expected,
            MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText == expected,
            _ => false
        };

        private static readonly string[] B3R2CameraPublisherEditorSiblings =
        {
            "FoxgloveCameraPublisherEditor.Paths.cs",
            "FoxgloveCameraPublisherEditor.Sections.cs",
            "FoxgloveCameraPublisherEditor.Windows.cs",
        };

        private static readonly string[] B3R2PublisherBaseSiblings =
        {
            "FoxglovePublisherBase.Configuration.cs",
        };

        private static IReadOnlyList<CompilationUnitSyntax> B3R2ParseRequiredSourceSet(
            string primaryRelativePath,
            IReadOnlyList<string> expectedSiblingFileNames = null)
        {
            return B3R2ParseRequiredSourceSetFromRoot(
                RoslynNegativeContractAssert.LocateRepositoryRoot(),
                primaryRelativePath,
                expectedSiblingFileNames);
        }

        private static IReadOnlyList<CompilationUnitSyntax> B3R2ParseRequiredSourceSetFromRoot(
            string rootDir,
            string primaryRelativePath,
            IReadOnlyList<string> expectedSiblingFileNames)
        {
            var primaryFull = Path.Combine(rootDir, primaryRelativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(primaryFull))
                throw new FileNotFoundException("Expected source file was not found: " + primaryRelativePath, primaryFull);

            var dir = Path.GetDirectoryName(primaryFull)
                      ?? throw new DirectoryNotFoundException("Missing directory for: " + primaryRelativePath);
            var primaryName = Path.GetFileName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            var expectedNames = new HashSet<string>(StringComparer.Ordinal) { primaryName };
            if (expectedSiblingFileNames != null)
            {
                foreach (var sibling in expectedSiblingFileNames)
                    expectedNames.Add(sibling);
            }

            var missingExpected = expectedNames
                .Where(n => !File.Exists(Path.Combine(dir, n)))
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            var actualStemSiblings = Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                .Select(p => Path.GetFileName(p))
                .Append(primaryName)
                .ToHashSet(StringComparer.Ordinal);
            var unexpectedStemSiblings = actualStemSiblings
                .Except(expectedNames)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            if (missingExpected.Length > 0 || unexpectedStemSiblings.Length > 0)
            {
                throw new InvalidDataException(
                    "Partial source set mismatch for " + primaryRelativePath
                    + ". Missing: " + string.Join(", ", missingExpected)
                    + "; unexpected: " + string.Join(", ", unexpectedStemSiblings));
            }

            var roots = new List<CompilationUnitSyntax>();
            var primaryRoots = RoslynNegativeContractAssert.ParseFileWithDecomposedAcrossProfiles(rootDir, primaryRelativePath);
            roots.AddRange(primaryRoots);

            var primaryPartialTypes = primaryRoots
                .SelectMany(r => r.DescendantNodes().OfType<TypeDeclarationSyntax>())
                .Where(t => t.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword)))
                .Select(t => B3R2GetQualifiedTypeKey(t))
                .ToHashSet(StringComparer.Ordinal);

            var dirRel = Path.GetRelativePath(rootDir, dir).Replace('\\', '/');
            foreach (var siblingName in expectedNames.Where(n => !string.Equals(n, primaryName, StringComparison.Ordinal))
                         .OrderBy(n => n, StringComparer.Ordinal))
            {
                var siblingRel = string.IsNullOrEmpty(dirRel) || dirRel == "."
                    ? siblingName
                    : dirRel + "/" + siblingName;
                roots.AddRange(RoslynNegativeContractAssert.ParseFileWithDecomposedAcrossProfiles(rootDir, siblingRel));
            }

            if (primaryPartialTypes.Count > 0)
            {
                foreach (var otherFile in Directory.GetFiles(dir, "*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var fileName = Path.GetFileName(otherFile);
                    if (expectedNames.Contains(fileName))
                        continue;

                    var otherRoots = RoslynNegativeContractAssert.ParseSourceAcrossProfiles(File.ReadAllText(otherFile), fileName);
                    var unexpectedPartial = otherRoots
                        .SelectMany(r => r.DescendantNodes().OfType<TypeDeclarationSyntax>())
                        .FirstOrDefault(t => t.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword))
                                             && primaryPartialTypes.Contains(B3R2GetQualifiedTypeKey(t)));
                    if (unexpectedPartial != null)
                    {
                        throw new InvalidDataException(
                            "Unexpected partial declaration of '" + B3R2GetQualifiedTypeKey(unexpectedPartial)
                            + "' found in unlisted file '" + fileName + "' alongside " + primaryRelativePath + ".");
                    }
                }
            }

            return roots;
        }

        private static string B3R2GetQualifiedTypeKey(TypeDeclarationSyntax typeDecl)
        {
            var typeParts = typeDecl.AncestorsAndSelf()
                .OfType<TypeDeclarationSyntax>()
                .Reverse()
                .Select(t => t.Identifier.ValueText + (t.Arity > 0 ? "`" + t.Arity : string.Empty));
            var nsParts = typeDecl.Ancestors()
                .OfType<BaseNamespaceDeclarationSyntax>()
                .Reverse()
                .Select(ns => ns.Name.ToString());
            var nsPrefix = string.Join(".", nsParts);
            var typeChain = string.Join("+", typeParts);
            return string.IsNullOrEmpty(nsPrefix) ? typeChain : nsPrefix + "." + typeChain;
        }

        private static void B3R2AssertNoStringLiteralContaining(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string fragment,
            StringComparison comparison)
        {
            foreach (var root in roots)
            {
                var hit = root.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .FirstOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                         && l.Token.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(hit);

                var interpHit = root.DescendantNodes()
                    .OfType<InterpolatedStringTextSyntax>()
                    .FirstOrDefault(t => t.TextToken.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(interpHit);
            }
        }

        private static void B3R2AssertNoSymbolOrLiteralContaining(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string fragment,
            StringComparison comparison)
        {
            foreach (var root in roots)
            {
                var identHit = root.DescendantTokens()
                    .FirstOrDefault(t => t.IsKind(SyntaxKind.IdentifierToken)
                                         && t.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(identHit == default,
                    "Forbidden identifier containing '" + fragment + "' found: " + identHit.ValueText);

                var directiveTokenHit = root.DescendantNodes(descendIntoTrivia: true)
                    .OfType<DirectiveTriviaSyntax>()
                    .SelectMany(d => d.DescendantTokens())
                    .FirstOrDefault(t => (t.IsKind(SyntaxKind.IdentifierToken) || t.IsKind(SyntaxKind.StringLiteralToken))
                                         && t.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.True(directiveTokenHit == default,
                    "Forbidden preprocessor directive token containing '" + fragment + "' found: " + directiveTokenHit.ValueText);

                var literalHit = root.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .FirstOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                         && l.Token.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(literalHit);

                var interpHit = root.DescendantNodes()
                    .OfType<InterpolatedStringTextSyntax>()
                    .FirstOrDefault(t => t.TextToken.ValueText.IndexOf(fragment, comparison) >= 0);
                Assert.Null(interpHit);
            }
        }

        private static IReadOnlyList<string> B3R2AllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }

        private static void B3R2AssertContainsLine(
            IReadOnlyList<string> lines,
            string expectedFragment,
            StringComparison comparison)
        {
            Assert.Contains(lines, l => l.IndexOf(expectedFragment, comparison) >= 0);
        }

        private const string TimeUtilPath = "Packages/backends/dev.terun.foxglove/Runtime/Schemas/MessageDefinitions/FoxgloveTimeUtil.cs";

        private const string PublisherBasePath = "Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.cs";

        private const string LogHubPath = "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveLogHub/FoxgloveLogHub.cs";

        private const string CameraCaptureResourcesPath = "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraCaptureResources.cs";

        private const string CameraReadbackTimingPath = "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraReadbackTiming.cs";

        private const string CameraVideoPipelinePath = "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraVideoPublishPipeline.cs";

        private const string CameraJpegPipelinePath = "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraJpegPublishPipeline.cs";

        private const string CameraInfoEditorPath = "Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraInfoPublisherEditor.cs";

        private const string MediaFoundationSidecarPath = "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.cs";

        private static void B1cHotAssertNoInterpolatedPrefix(IEnumerable<MethodDeclarationSyntax> methods, string prefix)
        {
            foreach (var method in methods)
            {
                var matches = method.DescendantNodes()
                    .OfType<InterpolatedStringExpressionSyntax>()
                    .Where(s => s.Contents.FirstOrDefault() is InterpolatedStringTextSyntax txt
                                && txt.TextToken.ValueText.StartsWith(prefix, StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(matches);
            }
        }

        private static IReadOnlyList<CompilationUnitSyntax> B1cHotParseAcrossProfiles(string relativePath)
        {
            var roots = new List<CompilationUnitSyntax>();
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var files = new List<string> { relativePath };
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var dir = Path.GetDirectoryName(fullPath);
            var stem = Path.GetFileNameWithoutExtension(fullPath);
            if (stem.IndexOf('.') < 0)
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.Ordinal))
                        files.Add(rel);
                }
            }
            var decomposedDir = Path.Combine(dir, "Decomposed", stem);
            if (Directory.Exists(decomposedDir))
            {
                foreach (var child in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    files.Add(Path.GetRelativePath(repoRoot, child).Replace('\\', '/'));
                }
            }

            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            Assert.NotEmpty(roots);
            return roots;
        }

        private static MethodDeclarationSyntax[] B1cHotFindMethods(
            IEnumerable<CompilationUnitSyntax> roots,
            string methodName)
        {
            return roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal))
                .ToArray();
        }

        private static void B1aS138AssertNoStringOrInterpolatedFragment(
            IEnumerable<CompilationUnitSyntax> roots,
            IReadOnlyList<string> forbiddenFragments,
            string message)
        {
            foreach (var root in roots)
            {
                foreach (var lit in root.DescendantNodes().OfType<LiteralExpressionSyntax>())
                {
                    if (!lit.IsKind(SyntaxKind.StringLiteralExpression))
                        continue;
                    Assert.False(
                        forbiddenFragments.Any(f => lit.Token.ValueText.IndexOf(f, StringComparison.Ordinal) >= 0),
                        message);
                }
                foreach (var text in root.DescendantNodes().OfType<InterpolatedStringTextSyntax>())
                {
                    Assert.False(
                        forbiddenFragments.Any(f => text.TextToken.ValueText.IndexOf(f, StringComparison.Ordinal) >= 0),
                        message);
                }
            }
        }

        private static IReadOnlyList<string> B1aS138CollectCameraEditorPartials()
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var dir = Path.Combine(
                repoRoot,
                "Packages", "backends", "dev.terun.foxglove", "Editor", "Publishers");
            return Directory.GetFiles(dir, "FoxgloveCameraPublisherEditor*.cs")
                .OrderBy(p => p, StringComparer.Ordinal)
                .Select(p => Path.GetRelativePath(repoRoot, p).Replace('\\', '/'))
                .ToArray();
        }
    }
}
