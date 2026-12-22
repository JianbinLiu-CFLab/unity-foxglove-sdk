// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST and XML contracts for camera health admission, cadence diagnostics, and virtual sensor lifecycles.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies AST-level structural contracts for camera health capture admission,
    /// publish cadence diagnostics, async camera pipelines, and virtual sensor lifecycles.
    /// </summary>
    public sealed class CameraHealthCadenceAndSensorLifecycleStructuralContractTests
    {
        private const string CoreRoot = "Packages/dev.unity2foxglove.sdk";
        private const string R2fuRoot = "Packages/dev.unity2foxglove.ros2forunity";

        /// <summary>
        /// Verifies pure camera health policy modes, admission ordering before render,
        /// diagnostics skip tags, inspector wiring, stacktrace-free video logs, and queue observability.
        /// </summary>
        [Fact]
        public void CameraHealthAdmissionDiagnosticsAndQueueContinuityHold()
        {
            var policyRoot = ParseTree(CoreRoot + "/Runtime/Utilities/CameraPipelineHealthPolicy.cs");
            var healthEnum = policyRoot.DescendantNodes().OfType<EnumDeclarationSyntax>()
                .First(e => e.Identifier.ValueText == "CameraPipelineHealthMode");
            Assert.Contains(healthEnum.Modifiers, m => m.IsKind(SyntaxKind.InternalKeyword));
            var enumMembers = healthEnum.Members.Select(m => m.Identifier.ValueText).ToHashSet(StringComparer.Ordinal);
            foreach (var mode in new[] { "Off", "Conservative", "Balanced", "Aggressive" })
                Assert.Contains(mode, enumMembers);
            var policyClass = policyRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "CameraPipelineHealthPolicy");
            Assert.Contains(policyClass.Modifiers, m => m.IsKind(SyntaxKind.InternalKeyword));
            Assert.Contains(policyClass.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            var policyIds = CollectIdentifiers(policyRoot);
            foreach (var forbidden in new[] { "CadenceAllowed", "CadenceBudget", "TotalDroppedDataFrames", "CameraBackpressurePolicy" })
                Assert.DoesNotContain(forbidden, policyIds);

            var pubRoot = ParseTree(CoreRoot + "/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs");
            var healthField = FindFieldDeclarator(pubRoot, "_cameraHealthMode");
            var healthFieldDecl = (FieldDeclarationSyntax)healthField.Parent.Parent;
            Assert.Contains(healthFieldDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.DoesNotContain(healthFieldDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("CameraPipelineHealthMode", healthFieldDecl.Declaration.Type.ToString());
            Assert.Equal("CameraPipelineHealthMode.Balanced", healthField.Initializer.Value.ToString());

            var lateUpdate = FindMethod(pubRoot, "LateUpdate");
            var lateCalls = lateUpdate.DescendantNodes().OfType<InvocationExpressionSyntax>().ToList();
            var rateCall = lateCalls.First(i => i.ToString() == "AllowCameraCaptureBySourceRate(renderUnixNs)");
            var healthCall = lateCalls.First(i => i.ToString() == "AllowCameraCaptureByHealthPolicy(profile)");
            var renderCall = lateCalls.First(i => i.ToString() == "_captureResources.CaptureCamera.Render()");
            Assert.True(rateCall.SpanStart < healthCall.SpanStart && healthCall.SpanStart < renderCall.SpanStart);

            var pubDiagRoot = ParseTree(CoreRoot + "/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Diagnostics.cs");
            var allowHealth = FindMethod(pubDiagRoot, "AllowCameraCaptureByHealthPolicy");
            var videoPipeVar = allowHealth.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .First(v => v.Identifier.ValueText == "videoPipeline"
                    && v.Initializer.Value.ToString() == "_videoPublishPipeline");
            var evalCall = allowHealth.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "CameraPipelineHealthPolicy.Evaluate");
            Assert.True(videoPipeVar.SpanStart < evalCall.SpanStart);
            var evalText = evalCall.ArgumentList.Arguments[0].Expression.DescendantNodes()
                .OfType<AssignmentExpressionSyntax>()
                .ToDictionary(a => a.Left.ToString(), a => a.Right.ToString(), StringComparer.Ordinal);
            Assert.Equal("profile.IsVideo ? videoPipeline?.OutputQueueDepth ?? 0 : 0", evalText["VideoOutputQueueDepth"]);
            Assert.Equal("profile.IsVideo ? videoPipeline?.MaxOutputQueue ?? 1 : 1", evalText["MaxVideoOutputQueueDepth"]);

            var camDiagRoot = ParseTree(CoreRoot + "/Runtime/Schemas/Proto/Publishers/CameraPublishDiagnostics.cs");
            Assert.Contains(camDiagRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "RecordHealthSkip");
            var logCam = FindMethod(camDiagRoot, "LogCameraIfNeeded");
            var logCamText = string.Concat(CollectInterpolatedAndStringText(logCam));
            Assert.Contains("skips(", logCamText, StringComparison.Ordinal);
            Assert.Contains("renderPressureSkip=", logCamText, StringComparison.Ordinal);
            Assert.Contains("videoOutputSkip=", logCamText, StringComparison.Ordinal);

            var camEditorRoot = ParseTree(CoreRoot + "/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            var editorHealthField = FindFieldDeclarator(camEditorRoot, "_cameraHealthMode");
            var editorHealthDecl = (FieldDeclarationSyntax)editorHealthField.Parent.Parent;
            Assert.Contains(editorHealthDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.DoesNotContain(editorHealthDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("SerializedProperty", editorHealthDecl.Declaration.Type.ToString());
            Assert.Contains(camEditorRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "EditorGUILayout.PropertyField"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "_cameraHealthMode"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "Label(\"Camera Health Mode\")");

            var pubVideoRoot = ParseTree(CoreRoot + "/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Video.cs");
            var emitVideoDiag = FindMethod(pubVideoRoot, "EmitVideoDiagnosticsIfNeeded");
            Assert.Contains(emitVideoDiag.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Debug.LogFormat"
                    && i.ArgumentList.Arguments.Count >= 2
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "LogOption.NoStacktrace");
            Assert.DoesNotContain(pubVideoRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Debug.Log");

            var sessionRoot = ParseTree(CoreRoot + "/Runtime/Schemas/Proto/Video/CameraVideoSidecarSession.cs");
            Assert.Contains(sessionRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "OutputQueueDepth" && p.Type.ToString() == "int");
            var videoPipeRoot = ParseTree(CoreRoot + "/Runtime/Schemas/Proto/Publishers/CameraVideoPublishPipeline.cs");
            var videoPipeProps = videoPipeRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Where(p => p.Type.ToString() == "int")
                .Select(p => p.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("OutputQueueDepth", videoPipeProps);
            Assert.Contains("MaxOutputQueue", videoPipeProps);
        }

        /// <summary>
        /// Verifies publish cadence diagnostics state ownership, stacktrace-free logging,
        /// topic-agnostic send queues, fixed scheduler drift documentation, and IMU lanes.
        /// </summary>
        [Fact]
        public void PublishCadenceDiagnosticsAndFixedSchedulerBoundariesHold()
        {
            var stateRoot = ParseTree(CoreRoot + "/Runtime/Components/Manager/StatisticsRuntimeState.cs");
            var cadenceClass = stateRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "PublishCadenceDiagnostics");
            Assert.Contains(cadenceClass.Modifiers, m => m.IsKind(SyntaxKind.InternalKeyword));
            Assert.Contains(cadenceClass.Modifiers, m => m.IsKind(SyntaxKind.SealedKeyword));
            var cadenceField = FindFieldDeclarator(stateRoot, "PublishCadenceDiagnostics");
            var cadenceDecl = (FieldDeclarationSyntax)cadenceField.Parent.Parent;
            Assert.Contains(cadenceDecl.Modifiers, m => m.IsKind(SyntaxKind.InternalKeyword));
            Assert.Contains(cadenceDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.DoesNotContain(cadenceDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("PublishCadenceDiagnostics", cadenceDecl.Declaration.Type.ToString());
            Assert.Equal("new()", cadenceField.Initializer.Value.ToString());
            var summaryLiterals = CollectStringLiterals(FindMethod(cadenceClass, "BuildSummary"));
            Assert.Contains(summaryLiterals, s => s.Contains("topic={0} encoding={1} messages={2}", StringComparison.Ordinal)
                && s.Contains("maxPerFrame={7} burstFrames={8}", StringComparison.Ordinal));

            var managerRoot = ParseTree(CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.cs");
            Assert.Contains(managerRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.ToString() == "FlushPublishCadenceDiagnosticsIfNeeded()");

            var managerDiagRoot = ParseTree(CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.Diagnostics.cs");
            FindFieldDeclarator(managerDiagRoot, "_publishCadenceDiagnosticsEnabled");
            Assert.Contains(managerDiagRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "PublishCadenceDiagnosticsEnabled"
                    && p.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && p.Type.ToString() == "bool");
            var flushMethod = FindMethod(managerDiagRoot, "FlushPublishCadenceDiagnosticsIfNeeded");
            Assert.Contains(flushMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.ToString() == "LogPublishCadenceSummary(summary)");
            var logNoStack = FindMethod(managerDiagRoot, "LogDiagnosticsWithoutStackTrace");
            Assert.Contains(logNoStack.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Debug.LogFormat"
                    && i.ArgumentList.Arguments.Count >= 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "LogType.Log"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "LogOption.NoStacktrace");

            var editorDiagRoot = ParseTree(CoreRoot + "/Editor/Manager/FoxgloveManagerEditor.Diagnostics.cs");
            var drawDiag = FindMethod(editorDiagRoot, "DrawDiagnosticsSection");
            Assert.Contains(drawDiag.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.ToString() == "DrawPublishCadenceDiagnostics()");
            var drawCadence = FindMethod(editorDiagRoot, "DrawPublishCadenceDiagnostics");
            Assert.Contains(drawCadence.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "FoxgloveManagerInspectorLayout.Subheader"
                    && i.ArgumentList.Arguments.Count == 1
                    && StringLiteralValue(i.ArgumentList.Arguments[0].Expression) == "Publish Cadence");
            Assert.Contains(drawCadence.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "DrawProperty"
                    && i.ArgumentList.Arguments.Count >= 1
                    && StringLiteralValue(i.ArgumentList.Arguments[0].Expression) == "_publishCadenceDiagnosticsEnabled");

            var queueRoot = ParseTree(CoreRoot + "/Runtime/Transport/WebSocket/WsSendQueue.cs");
            foreach (var fieldName in new[] { "_controlFrames", "_dataFrames" })
            {
                var decl = (FieldDeclarationSyntax)FindFieldDeclarator(queueRoot, fieldName).Parent.Parent;
                Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
                Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
                Assert.DoesNotContain(decl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
                Assert.Equal("Queue<QueuedFrame>", decl.Declaration.Type.ToString());
            }
            var queuedFrame = queueRoot.DescendantNodes().OfType<StructDeclarationSyntax>()
                .First(s => s.Identifier.ValueText == "QueuedFrame");
            var frameProps = queuedFrame.Members.OfType<PropertyDeclarationSyntax>()
                .ToDictionary(p => p.Identifier.ValueText, p => p, StringComparer.Ordinal);
            foreach (var expected in new[] { ("Opcode", "byte"), ("Payload", "byte[]"), ("Priority", "FramePriority") })
            {
                var prop = frameProps[expected.Item1];
                Assert.Contains(prop.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
                Assert.Equal(expected.Item2, prop.Type.ToString());
                Assert.Single(prop.AccessorList.Accessors);
                Assert.True(prop.AccessorList.Accessors[0].IsKind(SyntaxKind.GetAccessorDeclaration));
            }

            var pubBaseRoot = ParseTree(CoreRoot + "/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            var fixedStateField = (FieldDeclarationSyntax)FindFieldDeclarator(pubBaseRoot, "_publishRateStateFixed").Parent.Parent;
            Assert.Contains(fixedStateField.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.DoesNotContain(fixedStateField.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("FixedRatePublishState", fixedStateField.Declaration.Type.ToString());
            var shouldPublishFixed = FindMethod(pubBaseRoot, "ShouldPublishNowFixed");
            var fixedDoc = LeadingDocTrivia(shouldPublishFixed);
            Assert.Contains("This is drift-only for physics-clock publishers", fixedDoc, StringComparison.Ordinal);
            Assert.Contains("WebSocket arrival cadence", fixedDoc, StringComparison.Ordinal);

            var imuRoot = ParseTree(CoreRoot + "/Runtime/Sensors/Imu/VirtualImu.cs");
            var imuClass = imuRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "VirtualImu");
            Assert.Contains(imuClass.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            Assert.Contains(imuClass.BaseList.Types, t => t.Type.ToString() == "MonoBehaviour");
            Assert.Contains(imuClass.Members.OfType<EventFieldDeclarationSyntax>(),
                e => e.Declaration.Variables.Any(v => v.Identifier.ValueText == "ImuNativeFrameReady"));
            Assert.Contains(imuClass.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_manager.PublishProtoFromVirtualImu"
                    && i.ArgumentList.Arguments.Count >= 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "_topic");
        }

        /// <summary>
        /// Verifies async camera generation barriers, orphaned worker tracking, hidden capture cameras,
        /// zero-closure video readback byte sources, profile-reusing demand checks, and RGB24 packing note.
        /// </summary>
        [Fact]
        public void CameraPipelineConcurrencyAndReadbackContractsHold()
        {
            var pubRoot = ParseTree(CoreRoot + "/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs");
            var jpegRoot = ParseTree(CoreRoot + "/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Jpeg.cs");
            var videoRoot = ParseTree(CoreRoot + "/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Video.cs");

            Assert.Contains(((CompilationUnitSyntax)pubRoot).Usings, u => u.Name.ToString() == "System.Threading");
            Assert.Contains(pubRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.ToString() == "Volatile.Read(ref _captureGeneration)");
            Assert.Contains(pubRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.ToString() == "Interlocked.Increment(ref _captureGeneration)");
            Assert.Contains(pubRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "WarnIfRuntimeOutputModeSwitchIgnored");
            var hasDemandMethod = pubRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == "HasSensorCompressedImageDemand"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                    && m.ReturnType.ToString() == "bool"
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].Type.ToString() == "CameraVideoOutputProfile"
                    && m.ParameterList.Parameters[0].Identifier.ValueText == "profile");
            Assert.NotNull(hasDemandMethod);
            foreach (var callerName in new[] { "LateUpdate", "OnReadbackComplete" })
            {
                Assert.Contains(FindMethod(pubRoot, callerName).DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    i => i.ToString() == "HasSensorCompressedImageDemand(profile)");
            }

            var publishJpeg = FindMethod(jpegRoot, "PublishJpegFrame");
            Assert.Contains(publishJpeg.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is PrefixUnaryExpressionSyntax notExpr
                    && notExpr.IsKind(SyntaxKind.LogicalNotExpression)
                    && notExpr.Operand.ToString() == "CameraJpegPublishOrderPolicy.ShouldPublish(identity.TimestampNs, _lastPublishedCaptureUnixNs)"
                    && s.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>().Any());
            var ensureJpegPipe = FindMethod(jpegRoot, "EnsureJpegPublishPipeline");
            Assert.Contains(ensureJpegPipe.DescendantNodes().OfType<ParenthesizedLambdaExpressionSyntax>(),
                l => l.ParameterList.Parameters.Count == 0
                    && l.Body.ToString() == "Volatile.Read(ref _captureGeneration)");

            var jpegPipeRoot = ParseTree(CoreRoot + "/Runtime/Schemas/Proto/Publishers/CameraJpegPipeline.cs");
            var queueGate = (FieldDeclarationSyntax)FindFieldDeclarator(jpegPipeRoot, "_queueGate").Parent.Parent;
            Assert.Contains(queueGate.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(queueGate.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.DoesNotContain(queueGate.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("object", queueGate.Declaration.Type.ToString());
            Assert.Contains(jpegPipeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryJoinOrphanedWorker");
            Assert.Contains(FindMethod(jpegPipeRoot, "Start").DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TryJoinOrphanedWorker");
            Assert.Contains(FindMethod(jpegPipeRoot, "StopCore").DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_orphanedWorker"
                    && a.Right.ToString() == "worker");

            var captureResRoot = ParseTree(CoreRoot + "/Runtime/Schemas/Proto/Publishers/CameraCaptureResources.cs");
            Assert.Contains(captureResRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "go.hideFlags"
                    && a.Right.ToString() == "HideFlags.HideAndDontSave");

            var videoPipeRoot = ParseTree(CoreRoot + "/Runtime/Schemas/Proto/Publishers/CameraVideoPublishPipeline.cs");
            var submitMethod = FindMethod(videoPipeRoot, "SubmitVideoFrame");
            Assert.Contains(submitMethod.ConstraintClauses.SelectMany(c => c.Constraints),
                con => con.ToString() == "ICameraVideoFrameBytesSource");
            var copyCall = submitMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.ToString() == "frameBytes.CopyTo(_rgbScratch)");
            var ownedVar = submitMethod.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .First(v => v.Identifier.ValueText == "ownedFrameBytes"
                    && v.Initializer.Value.ToString() == "_rgbScratch");
            Assert.True(copyCall.SpanStart < ownedVar.SpanStart);

            var pubSubmitVideo = FindMethod(videoRoot, "SubmitVideoFrame");
            var readbackVar = pubSubmitVideo.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .First(v => v.Identifier.ValueText == "readbackData"
                    && v.Initializer.Value.ToString() == "new CameraVideoReadbackFrameBytesSource(req)");
            var pipeSubmitCall = pubSubmitVideo.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "_videoPublishPipeline.SubmitVideoFrame"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "readbackData");
            Assert.True(readbackVar.SpanStart < pipeSubmitCall.SpanStart);
            var readbackSource = videoRoot.DescendantNodes().OfType<StructDeclarationSyntax>()
                .First(s => s.Identifier.ValueText == "CameraVideoReadbackFrameBytesSource");
            var dataField = (FieldDeclarationSyntax)FindFieldDeclarator(readbackSource, "_data").Parent.Parent;
            Assert.Contains(dataField.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(dataField.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.DoesNotContain(dataField.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("NativeArray<byte>", dataField.Declaration.Type.ToString());
            var lengthProp = readbackSource.Members.OfType<PropertyDeclarationSyntax>()
                .First(p => p.Identifier.ValueText == "Length");
            Assert.Equal("_data.Length", lengthProp.ExpressionBody.Expression.ToString());
            var copyToMethod = FindMethod(readbackSource, "CopyTo");
            Assert.Contains(copyToMethod.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.LessThanExpression)
                    && b.Left.ToString() == "destination.Length"
                    && b.Right.ToString() == "_data.Length");
            Assert.Contains(copyToMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.ToString() == "NativeArray<byte>.Copy(_data, 0, destination, 0, _data.Length)");

            var rawBuilderRoot = ParseTree(CoreRoot + "/Runtime/Schemas/Proto/Publishers/CameraRawImageFrameBuilder.cs");
            var comments = string.Concat(rawBuilderRoot.DescendantTrivia()
                .Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia) || t.IsKind(SyntaxKind.MultiLineCommentTrivia))
                .Select(t => t.ToFullString()));
            Assert.Contains("AsyncGPUReadback RGB24 buffers are expected to be tightly packed", comments, StringComparison.Ordinal);
        }

        /// <summary>
        /// Verifies virtual LiDAR/IMU lifecycle guards, camera review fixes, R2FU raw binding separation,
        /// diagnostics copy timing, and runtime validation csproj compile entries.
        /// </summary>
        [Fact]
        public void VirtualSensorLifecycleAndCameraReviewContractsHold()
        {
            var lidarRoot = ParseTree(CoreRoot + "/Runtime/Sensors/Lidar/VirtualLidar.cs");
            var clockRoot = ParseTree(CoreRoot + "/Runtime/Sensors/Lidar/VirtualLidarScanClock.cs");
            var clockReset = FindMethod(clockRoot, "Reset");
            Assert.Contains(clockReset.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            var startMethod = FindMethod(lidarRoot, "Start");
            var startCalls = startMethod.DescendantNodes().OfType<InvocationExpressionSyntax>().ToList();
            var startResetClock = startCalls.FirstOrDefault(i => i.ToString() == "_scanClock.Reset()");
            var startResetState = startCalls.FirstOrDefault(i => i.ToString() == "ResetScanState(Time.fixedTimeAsDouble)");
            if (startResetClock != null || startResetState != null)
            {
                Assert.NotNull(startResetClock);
                Assert.NotNull(startResetState);
                Assert.True(startResetClock.SpanStart < startResetState.SpanStart);
            }
            else
            {
                var rebuildMethod = FindMethod(lidarRoot, "RebuildScanConfiguration");
                var rebuildCalls = rebuildMethod.DescendantNodes().OfType<InvocationExpressionSyntax>().ToList();
                var rebuildResetClock = rebuildCalls.FirstOrDefault(i => i.ToString() == "_scanClock.Reset()");
                var rebuildResetState = rebuildCalls.FirstOrDefault(i => i.ToString() == "ResetScanState(Time.fixedTimeAsDouble)");
                Assert.NotNull(rebuildResetClock);
                Assert.NotNull(rebuildResetState);
                Assert.True(rebuildResetClock.SpanStart < rebuildResetState.SpanStart);
            }
            var lidarStrings = CollectInterpolatedAndStringText(lidarRoot);
            Assert.Contains(lidarStrings, s => s.Contains("Unknown built-in LiDAR model", StringComparison.Ordinal)
                && s.Contains("using OS-1-32 fallback", StringComparison.Ordinal));

            var imuRoot = ParseTree(CoreRoot + "/Runtime/Sensors/Imu/VirtualImu.cs");
            var overrideDecl = (FieldDeclarationSyntax)FindFieldDeclarator(imuRoot, "_globalPhysicsRateHzOverride").Parent.Parent;
            Assert.Contains(overrideDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.DoesNotContain(overrideDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("int", overrideDecl.Declaration.Type.ToString());
            var imuOnEnable = FindMethod(imuRoot, "OnEnable");
            var imuResets = imuOnEnable.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Where(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression))
                .Select(a => (a.Left.ToString(), a.Right.ToString()))
                .ToHashSet();
            Assert.Contains(("_hasLastVelocity", "false"), imuResets);
            Assert.Contains(("_hasEpoch", "false"), imuResets);
            Assert.Contains(("_nextSampleIndex", "0"), imuResets);

            var schedRoot = ParseTree(CoreRoot + "/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs");
            FindFieldDeclarator(schedRoot, "_pendingScanCrossings");
            var schedComments = string.Concat(schedRoot.DescendantTrivia()
                .Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia) || t.IsKind(SyntaxKind.MultiLineCommentTrivia))
                .Select(t => t.ToFullString()));
            Assert.Contains("grow-only", schedComments, StringComparison.Ordinal);
            var schedMethod = FindMethod(schedRoot, "SchedulePendingScan");
            var buildAssign = schedMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .First(a => a.Left.ToString() == "_pendingScanHandle"
                    && a.Right is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "buildJob.Schedule");
            var batchedCall = schedMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.ToString() == "JobHandle.ScheduleBatchedJobs()");
            var stateAssign = schedMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .First(a => a.Left.ToString() == "_pendingScanState"
                    && a.Right.ToString() == "PendingScanState.Scheduled");
            Assert.True(buildAssign.SpanStart < batchedCall.SpanStart && batchedCall.SpanStart < stateAssign.SpanStart);

            var rayGenRoot = ParseTree(CoreRoot + "/Runtime/Sensors/Lidar/LidarRayGenerator.cs");
            var rayGenClass = rayGenRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "LidarRayGenerator");
            Assert.Contains(rayGenClass.AttributeLists.SelectMany(l => l.Attributes),
                a => a.Name.ToString() == "EditorBrowsable"
                    && a.ArgumentList != null
                    && a.ArgumentList.Arguments.Count == 1
                    && a.ArgumentList.Arguments[0].Expression.ToString() == "EditorBrowsableState.Never");

            var legacyVideoRoot = ParseTree(CoreRoot + "/Runtime/Schemas/Proto/Publishers/FoxgloveCompressedVideoCameraPublisher.cs");
            Assert.Contains(((CompilationUnitSyntax)legacyVideoRoot).Usings, u => u.Name.ToString() == "System.Threading");
            var legacyReadback = FindMethod(legacyVideoRoot, "OnReadbackComplete");
            Assert.Contains(legacyReadback.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.ToString() == "Volatile.Read(ref _captureGeneration)");
            Assert.Contains(legacyReadback.DescendantNodes().OfType<TryStatementSyntax>(),
                t => t.Finally != null
                    && t.Finally.Block.DescendantNodes().OfType<InvocationExpressionSyntax>()
                        .Any(i => i.ToString() == "CompletePendingReadback()"));

            var pubRoot = ParseTree(CoreRoot + "/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs");
            var lateUpdate = FindMethod(pubRoot, "LateUpdate");
            Assert.Contains(lateUpdate.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "publishJpegOutput"
                    && v.Initializer.Value.ToString() == "!profile.IsVideo && (publishWebSocket || publishProvider || publishNativeFrame)");
            Assert.Contains(pubRoot.DescendantNodes().OfType<EventFieldDeclarationSyntax>(),
                e => e.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && !e.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                    && SyntaxFactory.AreEquivalent(
                        e.Declaration.Type,
                        SyntaxFactory.ParseTypeName("Action<SensorRawImageFrame>"))
                    && e.Declaration.Variables.Any(v => v.Identifier.ValueText == "SensorRawImageReady"));

            var r2fuRawRoot = ParseTree(
                R2fuRoot + "/Runtime/Native/Ros2ForUnityCameraRawImageBinding.cs",
                "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            Assert.Contains(r2fuRawRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                    && a.Left.ToString() == "_source.SensorRawImageReady"
                    && a.Right.ToString() == "OnFrameReady");

            var infoRoot = ParseTree(CoreRoot + "/Runtime/Schemas/Proto/Publishers/FoxgloveCameraInfoPublisher.cs");
            var topicChecks = infoRoot.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .Where(b => b.IsKind(SyntaxKind.EqualsExpression) && b.Left.ToString() == "_topic")
                .Select(b => StringLiteralValue(b.Right))
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("/unity/sensor/camera/camera_info", topicChecks);
            Assert.Contains("/unity/camera/info", topicChecks);
            var warnFallback = FindMethod(infoRoot, "WarnScreenDimensionFallback");
            Assert.Contains(CollectStringLiterals(warnFallback),
                s => s.Contains("falling back to Screen dimensions for calibration", StringComparison.Ordinal));

            var gateRoot = ParseTree(CoreRoot + "/Runtime/Schemas/Proto/Publishers/CameraBackpressureGate.cs");
            var statsConst = FindFieldDeclarator(gateRoot, "StatsUnsupportedWarning");
            Assert.Contains("transport does not support drop stats; adaptation is inactive",
                StringLiteralValue(statsConst.Initializer.Value),
                StringComparison.Ordinal);
            FindFieldDeclarator(gateRoot, "_warnedStatsUnsupported");
            var unsupportedIf = FindMethod(gateRoot, "AllowCapture").DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => s.Condition.ToString() == "!statsSupported");
            Assert.Contains(unsupportedIf.Statement.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "warning"
                    && a.Right.ToString() == "StatsUnsupportedWarning");
            Assert.Contains(unsupportedIf.Statement.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression != null && r.Expression.ToString() == "true");

            var jpegRoot = ParseTree(CoreRoot + "/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Jpeg.cs");
            var queueJpeg = FindMethod(jpegRoot, "QueueJpegFrame");
            var copyStartVar = queueJpeg.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .First(v => v.Identifier.ValueText == "copyStart"
                    && v.Initializer.Value.ToString() == "Stopwatch.GetTimestamp()");
            var copyMsVar = queueJpeg.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .First(v => v.Identifier.ValueText == "copyMs"
                    && v.Initializer.Value.ToString() == "ElapsedMs(copyStart)");
            var recordCopyCall = queueJpeg.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "_diagnostics.RecordReadbackCopy"
                    && i.ArgumentList.Arguments.Count >= 2
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "copyMs");
            Assert.True(copyStartVar.SpanStart < copyMsVar.SpanStart && copyMsVar.SpanStart < recordCopyCall.SpanStart);

            var modeRoot = ParseTree(CoreRoot + "/Runtime/Schemas/Proto/Publishers/CameraOutputMode.cs");
            var modeComments = string.Concat(modeRoot.DescendantTrivia()
                .Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia) || t.IsKind(SyntaxKind.MultiLineCommentTrivia))
                .Select(t => t.ToFullString()));
            Assert.Contains("mode switches change schema/encoding without forcing topic churn", modeComments, StringComparison.Ordinal);

            var infoEditorRoot = ParseTree(CoreRoot + "/Editor/Publishers/FoxgloveCameraInfoPublisherEditor.cs");
            var infoEditorText = string.Concat(CollectInterpolatedAndStringText(infoEditorRoot));
            Assert.Contains("could not resolve ObjectField type", infoEditorText, StringComparison.Ordinal);
            Assert.Contains("UnityEngine.Object fallback", infoEditorText, StringComparison.Ordinal);

            var csprojPath = Path.Combine(RepoRoot, CoreRoot, "Tests", "Runtime", "FoxgloveSdk.Tests.csproj");
            var doc = XDocument.Load(csprojPath);
            var compiles = doc.Descendants().Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .Where(v => !string.IsNullOrEmpty(v))
                .ToHashSet(StringComparer.Ordinal);
            foreach (var expected in new[]
            {
                "Phase140_14Validation.cs",
                "Phase140_17Validation.cs",
                "Phase163_15Validation.cs",
            })
                Assert.Contains(expected, compiles);
        }

        private static string RepoRoot
        {
            get
            {
                var dir = AppContext.BaseDirectory;
                while (!string.IsNullOrEmpty(dir))
                {
                    if (File.Exists(Path.Combine(dir, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                        return dir;
                    dir = Path.GetDirectoryName(dir);
                }
                throw new DirectoryNotFoundException("Could not locate repository root.");
            }
        }

        private static SyntaxNode ParseTree(string relativePath, params string[] symbols)
        {
            var fullPath = Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var text = File.ReadAllText(fullPath);
            var activeSymbols = symbols != null && symbols.Length > 0
                ? symbols
                : new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN" };
            return CSharpSyntaxTree.ParseText(text, CSharpParseOptions.Default.WithPreprocessorSymbols(activeSymbols)).GetRoot();
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);

        private static VariableDeclaratorSyntax FindFieldDeclarator(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);

        private static string LeadingDocTrivia(SyntaxNode node)
            => string.Concat(node.GetLeadingTrivia()
                .Where(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
                .Select(t => t.ToFullString()));

        private static string StringLiteralValue(ExpressionSyntax expr)
            => expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression)
                ? lit.Token.ValueText
                : string.Empty;

        private static HashSet<string> CollectIdentifiers(SyntaxNode scope)
            => scope.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Select(i => i.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);

        private static HashSet<string> CollectStringLiterals(SyntaxNode scope)
            => scope.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToHashSet(StringComparer.Ordinal);

        private static List<string> CollectInterpolatedAndStringText(SyntaxNode scope)
        {
            var results = new List<string>();
            foreach (var node in scope.DescendantNodes())
            {
                if (node is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression))
                    results.Add(lit.Token.ValueText);
                else if (node is InterpolatedStringExpressionSyntax interp)
                    results.Add(string.Concat(interp.Contents.OfType<InterpolatedStringTextSyntax>().Select(t => t.TextToken.ValueText)));
            }
            return results;
        }
    }
}
