// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST and native/doc structural contracts for Phase 134-12, Phase 134-20, and Phase 134-26 publishers, safe processes, and adapter samples.

using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class PublisherProcessAndAdapterSampleStructuralContractTests
    {
        [Fact]
        public void Phase134_12CameraAndTypedPublisherContracts()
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

        [Fact]
        public void Phase134_20SafeProcessHealthAndHygieneContracts()
        {
            var cert = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Certificates/FoxgloveLocalDevCertificateGenerator.cs");
            AssertFieldExists(cert, "OpenSslToolTimeoutMs");
            AssertInvokedMethod(cert, "Run", receiver: "FoxgloveEditorProcessRunner");
            Assert.Contains(cert.DescendantNodes().OfType<InterpolatedStringTextSyntax>(),
                t => t.TextToken.ValueText.Contains("timed out after", StringComparison.Ordinal));
            AssertMemberAccess(cert, "result.Stderr");
            AssertMemberAccess(cert, "result.Stdout");
            Assert.NotNull(GetMethod(cert, "RequiresLegacyPkcs12Option"));
            AssertAssignment(cert, "Arguments", "\"version\"");
            AssertHasStringLiteralContaining(cert, " -legacy");
            Assert.NotNull(GetMethod(cert, "IsSafeDnsName"));
            AssertHasStringLiteralContaining(cert, "letters, digits, dots, or hyphens");
            Assert.NotNull(GetMethod(cert, "ParametersMatch"));
            Assert.Contains(cert.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "ParametersMatch")
                     && i.ArgumentList.Arguments.Select(a => a.ToString()).SequenceEqual(new[] { "method.GetParameters()", "args" }));

            var options = ParseCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Diagnostics/Ros2BridgeHealthOptions.cs");
            var runner = ParseCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Diagnostics/Ros2BridgeHealthRunner.cs");
            var cmdRunner = ParseCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Diagnostics/IRos2BridgeCommandRunner.cs");
            var probe = ParseCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Diagnostics/Ros2BridgeU2R2HealthProbe.cs");
            var drawer = ParseCSharp("Packages/ros2/dev.terun.ros2.bridge/Editor/Ros2Bridge/Ros2BridgeHealthDrawer.cs");
            Assert.Contains(options.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Type.ToString() == "CancellationToken" && p.Identifier.ValueText == "CancellationToken");
            AssertMemberAccess(runner, "options.CancellationToken");
            Assert.Contains(cmdRunner.DescendantNodes().OfType<ParameterSyntax>(),
                p => p.Type?.ToString() == "CancellationToken" && p.Identifier.ValueText == "cancellationToken");
            AssertIdentifierToken(cmdRunner, "WaitForExitOrCancellation");
            AssertIdentifierToken(probe, "WaitOrCancel");
            AssertHasStringLiteral(drawer, "Cancel ROS2 Bridge Check");
            Assert.Contains(drawer.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression) && a.Left.ToString() == "AssemblyReloadEvents.beforeAssemblyReload");
            Assert.Contains(drawer.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SubtractAssignmentExpression) && a.Left.ToString() == "AssemblyReloadEvents.beforeAssemblyReload");
            AssertInvokedMethod(drawer, "CancelHealthCheck");
            AssertInvokedMethod(drawer, "RelinquishHealthCheck");
            var relinquish = GetMethod(drawer, "RelinquishHealthCheck");
            AssertLocalInitialized(relinquish, "cancellation", "_cancellation");
            AssertAssignment(relinquish, "_cancellation", "null");
            var completedIf = Assert.Single(relinquish.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "task == null || task.IsCompleted");
            AssertInvokedMethod(completedIf.Statement, "Dispose", receiver: "cancellation");
            var continueWithCall = Assert.Single(relinquish.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "task.ContinueWith");
            AssertInvokedMethod(continueWithCall, "Dispose", receiver: "cancellation");
            AssertMemberAccess(continueWithCall, "TaskContinuationOptions.ExecuteSynchronously");

            var pkgCppBytes = File.ReadAllBytes(RepoFullPath("Packages/backends/dev.terun.foxglove/Editor/Native/OpenH264/openh264_probe_encoder.cpp"));
            var scriptCppBytes = File.ReadAllBytes(RepoFullPath("Scripts/native/openh264_probe/openh264_probe_encoder.cpp"));
            Assert.Equal(Sha256Hex(pkgCppBytes), Sha256Hex(scriptCppBytes));
            AssertFileContainsAll("Packages/backends/dev.terun.foxglove/Editor/Native/OpenH264/openh264_probe_encoder.cpp",
                "#include \"codec_ver.h\"",
                "WelsGetCodecVersion",
                "OPENH264_MAJOR",
                "std::numeric_limits<int>::max()",
                "ERANGE",
                "std::numeric_limits<uint32_t>::max()");
            const string headerRoot = "Packages/backends/dev.terun.foxglove/Editor/Native/OpenH264/v2.6.0/";
            var recordedHashes = MarkdownContractDocument.LoadRepositoryFile(headerRoot + "HEADER_PROVENANCE.md").TableRows
                .Where(row => !row.IsHeader && row.Cells[0].Trim('`').EndsWith(".h", StringComparison.Ordinal))
                .ToDictionary(row => row.Cells[0].Trim('`'), row => row.Cells[1].Trim('`'), StringComparer.Ordinal);
            var actualHashes = Directory.GetFiles(RepoFullPath(headerRoot + "include"), "*.h", SearchOption.AllDirectories)
                .ToDictionary(
                    path => Path.GetRelativePath(RepoFullPath(headerRoot), path).Replace('\\', '/'),
                    path => Sha256Hex(File.ReadAllBytes(path)),
                    StringComparer.Ordinal);
            Assert.NotEmpty(actualHashes);
            Assert.Equal(
                actualHashes.OrderBy(entry => entry.Key, StringComparer.Ordinal),
                recordedHashes.OrderBy(entry => entry.Key, StringComparer.Ordinal));

            var paths = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidencePaths.cs");
            var generator = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/SchemaManifest/Unity2FoxgloveSchemaManifestGenerator.cs");
            var settings = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidenceSettings.cs");
            var prefs = ParseCSharp("Packages/ros2/dev.terun.ros2.bridge/Editor/Ros2Bridge/Ros2BridgeEditorPrefs.cs");
            AssertMemberAccess(paths, "StringComparison.OrdinalIgnoreCase");
            AssertIdentifierToken(paths, "ProjectAssetsRoot");
            Assert.Contains(paths.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "normalized" && a.Right.ToString().Contains("\"Assets/\" + fullCandidate.Substring", StringComparison.Ordinal));
            var genClass = Assert.Single(generator.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.Identifier.ValueText == "Unity2FoxgloveSchemaManifestGenerator");
            Assert.True(genClass.Modifiers.Any(SyntaxKind.InternalKeyword) && genClass.Modifiers.Any(SyntaxKind.StaticKeyword));
            AssertInvokedMethod(settings, "RecordObject", receiver: "Undo");
            AssertInvokedMethod(settings, "ApplyModifiedProperties");
            AssertNoInvokedMethod(settings, "ApplyModifiedPropertiesWithoutUndo");
            AssertFieldExists(prefs, "LegacyRos2ExecutablePathKeys");
            Assert.NotNull(GetMethod(prefs, "MigrateLegacyRos2ExecutablePath"));
            Assert.Contains(prefs.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "EditorPrefs.DeleteKey"
                     && i.ArgumentList.Arguments.Single().ToString() == "key");
        }

        [Fact]
        public void Phase134_26R2fuAdapterSampleContracts()
        {
            var sampleSymbols = new[] { "UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR_WIN", "UNITY_STANDALONE_WIN" };
            var smoke = ParseCSharp("Packages/ros2/dev.terun.ros2.native/Samples~/ROS2 For Unity External Adapter/Ros2ForUnityStringPublishSample.cs", sampleSymbols);
            var maxField = Assert.Single(smoke.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && f.Modifiers.Any(SyntaxKind.ConstKeyword)
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "MaxDirectReceived"));
            Assert.Equal("32", maxField.Declaration.Variables.Single().Initializer?.Value.ToString());
            var queueDirect = GetMethod(smoke, "QueueDirectStringReceived");
            var boundWhile = Assert.Single(queueDirect.DescendantNodes().OfType<WhileStatementSyntax>(),
                w => w.Condition.ToString() == "_directReceived.Count >= MaxDirectReceived");
            AssertInvokedMethod(boundWhile.Statement, "Dequeue", receiver: "_directReceived");
            var enqueueCall = queueDirect.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "_directReceived.Enqueue"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "message.Data");
            Assert.True(boundWhile.Span.End < enqueueCall.SpanStart);

            var onEnable = GetMethod(smoke, "OnEnable");
            AssertAssignment(onEnable, "_directInitializationFailed", "false");
            AssertFieldExists(smoke, "_ownsDirectRos2Unity");
            AssertAssignment(smoke, "_ownsDirectRos2Unity", "true");
            Assert.Contains(smoke.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "Destroy") && i.ArgumentList.Arguments.Single().ToString() == "_directRos2Unity");
            AssertAssignment(smoke, "_directRos2Unity", "null");
            AssertInvokedMethod(GetMethod(smoke, "OnDestroy"), "OnDisable");
            AssertInvokedMethod(GetMethod(smoke, "OnDisable"), "TryDisposeAdapter");
            AssertInvokedMethod(GetMethod(smoke, "TryDisposeAdapter"), "DisposeDirectEndpoints");
            Assert.NotNull(GetMethod(smoke, "TryEnsureDirectEndpoints"));
            AssertHasStringLiteralContaining(smoke, "Direct ROS2 For Unity endpoint setup failed");
            Assert.Contains(smoke.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "NormalizeName")
                     && i.ArgumentList.Arguments.Select(a => a.ToString()).SequenceEqual(new[] { "_nodeName", "NodeName" }));
            Assert.NotNull(GetMethod(smoke, "NormalizeName"));
            AssertFieldExists(smoke, "_droppedDirectReceivedCount");
            Assert.Contains(smoke.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "dropped" && a.Right.ToString() == "_droppedDirectReceivedCount");
            Assert.Contains(smoke.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Debug.LogWarning"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.DescendantNodes().OfType<IdentifierNameSyntax>()
                        .Any(id => id.Identifier.ValueText == "dropped")
                    && i.ArgumentList.Arguments[0].Expression.DescendantNodes().OfType<LiteralExpressionSyntax>()
                        .Any(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                            && l.Token.ValueText.Contains("queued direct string message", StringComparison.Ordinal)));

            var context = ParseCSharp("Packages/ros2/dev.terun.ros2.native/Samples~/ROS2 For Unity External Adapter/Ros2ForUnityExternalContext.cs", sampleSymbols);
            var isAvail = Assert.Single(context.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "IsAvailable");
            Assert.Contains(isAvail.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression) && b.Left.ToString() == "_ros2Unity" && b.Right.IsKind(SyntaxKind.NullLiteralExpression));
            AssertInvokedMethod(isAvail, "Ok", receiver: "_ros2Unity");
            AssertNoInvokedMethod(isAvail, "TryEnsureReady");
            AssertNoInvokedMethod(isAvail, "AddComponent");
            var tryEnsureReady = GetMethod(context, "TryEnsureReady");
            Assert.True(tryEnsureReady.Modifiers.Any(SyntaxKind.PublicKeyword));
            Assert.Equal("bool", tryEnsureReady.ReturnType.ToString());
            AssertInvokedMethod(GetMethod(smoke, "Update"), "TryEnsureReady", receiver: "_context");
            Assert.Contains(context.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "_initializationFailed"
                     && s.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>()
                         .Any(r => r.Expression?.ToString() == "Unity2FoxgloveRos2Status.Error"));
            Assert.Contains(context.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_nodes.RemoveAll"
                     && i.ArgumentList.Arguments.Single().ToString().Contains("node.IsDisposed", StringComparison.Ordinal));
            var adapterNode = Assert.Single(context.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.Identifier.ValueText == "ExternalRos2ForUnityNode");
            var adapterCreatePub = GetMethod(adapterNode, "CreatePublisher");
            var adapterCreateSub = GetMethod(adapterNode, "CreateSubscription");
            AssertLocalInitializedByCall(adapterCreatePub, "normalizedTopic", "NormalizeTopic", "topic");
            AssertLocalInitializedByCall(adapterCreateSub, "normalizedTopic", "NormalizeTopic", "topic");
            Assert.Contains(adapterCreatePub.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_ros2Node.CreatePublisher<std_msgs.msg.String>"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "normalizedTopic");
            Assert.Contains(adapterCreateSub.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_ros2Node.CreateSubscription<std_msgs.msg.String>"
                    && i.ArgumentList.Arguments.Count >= 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "normalizedTopic");
            Assert.Contains(context.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "StringPublisher"
                      && oc.ArgumentList?.Arguments.Select(a => a.ToString()).SequenceEqual(new[] { "_ros2Node", "normalizedTopic", "publisher" }) == true);
            AssertFieldExists(context, "_warnedDroppedCallbacks");
            Assert.Contains(context.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "dropped" && v.Initializer?.Value.ToString() == "DroppedCallbacks");
            Assert.Contains(context.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Debug.LogWarning"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.DescendantNodes().OfType<IdentifierNameSyntax>()
                        .Any(id => id.Identifier.ValueText == "dropped")
                    && i.ArgumentList.Arguments[0].Expression.DescendantNodes().OfType<LiteralExpressionSyntax>()
                        .Any(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                            && l.Token.ValueText.Contains("queued string callback", StringComparison.Ordinal)));

            var p128 = ParseCSharp("Packages/ros2/dev.terun.ros2.native/Samples~/RViz2 Standard Visualization Acceptance/Rviz2TfLaserScanSample.cs", sampleSymbols);
            var postReady = GetMethod(p128, "TryEnsurePostReadySetup");
            AssertInvokedMethod(postReady, "EnsureExecutorStarted");
            AssertInvokedMethod(postReady, "EnsureEndpoints");
            AssertHasStringLiteralContaining(postReady, "ROS2 For Unity endpoint setup failed");
            AssertAssignment(postReady, "_postReadyInitializationBlocked", "true");
            AssertHasStringLiteralContaining(p128, "StartExecutor reflection hook was not found");
            AssertHasStringLiteralContaining(p128, "dev.terun.ros2.runtime.");
            AssertHasStringLiteralContaining(p128, "/runtime/ros2forunity");
            Assert.DoesNotContain(p128.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText.Contains("runtime.jazzy.win64/runtime/ros2forunity", StringComparison.Ordinal));
            AssertInvokedMethod(GetMethod(p128, "OnEnable"), "Acquire", receiver: "RunInBackgroundLease");
            AssertInvokedMethod(GetMethod(p128, "OnDisable"), "Release", receiver: "_runInBackgroundLease");
        }

        private static BlockSyntax GetGateLockBlock(MethodDeclarationSyntax method)
        {
            var lockStmt = Assert.Single(method.DescendantNodes().OfType<LockStatementSyntax>(),
                l => l.Expression.ToString() == "_gate");
            return Assert.IsType<BlockSyntax>(lockStmt.Statement);
        }

        private static string RepoFullPath(string relativePath)
            => Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static string Sha256Hex(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", string.Empty).ToLowerInvariant();
        }

        private static void AssertFileContainsAll(string relativePath, params string[] expected)
        {
            var content = File.ReadAllText(RepoFullPath(relativePath));
            foreach (var needle in expected)
                Assert.Contains(needle, content, StringComparison.Ordinal);
        }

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

        private static void AssertFieldExists(SyntaxNode root, string name)
            => Assert.Contains(root.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));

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

        private static void AssertNoInvokedMethod(SyntaxNode root, string methodName)
            => Assert.DoesNotContain(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName));

        private static void AssertMemberAccess(SyntaxNode root, string expected)
            => Assert.Contains(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == expected);

        private static void AssertIdentifierToken(SyntaxNode root, string name)
            => Assert.Contains(root.DescendantTokens(), t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == name);

        private static void AssertHasStringLiteral(SyntaxNode root, string expected)
            => Assert.Contains(root.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == expected);

        private static void AssertHasStringLiteralContaining(SyntaxNode root, string expected)
            => Assert.Contains(root.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText.Contains(expected, StringComparison.Ordinal));

        private static bool IsInvokedMethodName(ExpressionSyntax expr, string expected) => expr switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText == expected,
            GenericNameSyntax gen => gen.Identifier.ValueText == expected,
            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText == expected,
            MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText == expected,
            _ => false
        };
    }
}
