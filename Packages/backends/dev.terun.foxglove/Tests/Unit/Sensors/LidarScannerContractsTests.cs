// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: Consolidated Sensors contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class LidarScannerContractsTests
    {
        /// <summary>
        /// Verifies Phase 164-34 transform/maze, Phase 164-35 LiDAR crossings, and Phase 164-37 validation scan contracts.
        /// </summary>
        [Fact]
        public void o16437TransformLidarAndValidationScanContractsHold()
        {
            var tfRoots = B1dTcParseAcrossProfiles(TransformPublisherPath);
            var updateMethods = B1dTcFindMethods(tfRoots, "Update");
            Assert.NotEmpty(updateMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(updateMethods, "CreateMessage",
                call => call.ArgumentList.Arguments.Count == 1
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "unixNs", StringComparison.Ordinal));
            foreach (var method in updateMethods)
            {
                var gameObjNames = method.DescendantNodes()
                    .OfType<MemberAccessExpressionSyntax>()
                    .Where(m => string.Equals(m.Expression.ToString(), "gameObject", StringComparison.Ordinal)
                                && string.Equals(m.Name.Identifier.ValueText, "name", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(gameObjNames);
            }

            var createMsgMethods = tfRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "CreateMessage", StringComparison.Ordinal)
                            && m.ParameterList.Parameters.Count == 3)
                .ToArray();
            Assert.NotEmpty(createMsgMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(createMsgMethods, "ResolveTransform");

            var coordRoots = B1dTcParseAcrossProfiles(CoordConverterPath);
            var rigidMethods = B1dTcFindMethods(coordRoots, "RigidWorldToLocal");
            Assert.NotEmpty(rigidMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(rigidMethods, "inverse",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "math", StringComparison.Ordinal));

            var mazeRoots = B1dTcParseAcrossProfiles(MazeBuilderPath);
            var mazeBuildMethods = B1dTcFindMethods(mazeRoots, "Build");
            Assert.NotEmpty(mazeBuildMethods);
            foreach (var method in mazeBuildMethods)
            {
                var stackLoops = method.DescendantNodes()
                    .OfType<WhileStatementSyntax>()
                    .Where(w => SyntaxFactory.AreEquivalent(w.Condition, SyntaxFactory.ParseExpression("stack.Count > 0")))
                    .ToArray();
                Assert.NotEmpty(stackLoops);
                foreach (var loop in stackLoops)
                {
                    var perIterNeighbourLists = loop.Statement.DescendantNodes()
                        .OfType<VariableDeclaratorSyntax>()
                        .Where(v => string.Equals(v.Identifier.ValueText, "neighbours", StringComparison.Ordinal)
                                    && v.Initializer?.Value is ObjectCreationExpressionSyntax)
                        .ToArray();
                    Assert.Empty(perIterNeighbourLists);
                }
            }

            var schedRoots = B1dTcParseAcrossProfiles(LidarSchedulerPath);
            foreach (var root in schedRoots)
            {
                var listFields = root.DescendantNodes()
                    .OfType<FieldDeclarationSyntax>()
                    .Where(f => f.Declaration.Type is GenericNameSyntax gn
                                && string.Equals(gn.Identifier.ValueText, "List", StringComparison.Ordinal)
                                && f.Declaration.Variables.Any(v => string.Equals(v.Identifier.ValueText, "_scanCrossings", StringComparison.Ordinal)))
                    .ToArray();
                Assert.Empty(listFields);

                var capThrows = root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    .Where(t => t.ValueText.Contains("crossed more revolutions than the fixed crossing buffer supports", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(capThrows);
            }
            RoslynNegativeContractAssert.AssertNoInvocation(schedRoots, "Add",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "_scanCrossings", StringComparison.Ordinal));
        }

        /// <summary>
        /// Verifies VirtualImu schema cache and handler snapshot ordering, VirtualLidarScanScheduler
        /// grow-only crossing arrays, PointCloud snapshot ownership, manual acceptance cadence, and
        /// async JPEG camera budget/orientation/dimension contracts.
        /// </summary>
        [Fact]
        public void ImuLidarPointCloudAndCameraJpegPipelineContractsHold()
        {
            var imu = P48CamParseSingle("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Imu/VirtualImu.cs");
            Assert.Contains(imu.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && f.Declaration.Type.ToString() == "ISchemaRegistry"
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_schemaRegisteredRegistry"));
            var imuOnEnable = P48CamFindMethod(imu, "OnEnable");
            Assert.Contains(imuOnEnable.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_schemaRegisteredRegistry"
                     && a.Right.IsKind(SyntaxKind.NullLiteralExpression));
            var imuEnsure = P48CamFindMethod(imu, "EnsureSchemaRegistered");
            var refEq = imuEnsure.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "ReferenceEquals"
                               && inv.ArgumentList.Arguments.Count == 2
                               && inv.ArgumentList.Arguments[0].Expression.ToString() == "_schemaRegisteredRegistry"
                               && inv.ArgumentList.Arguments[1].Expression.ToString() == "schemas");
            var tryGetSchema = imuEnsure.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString().EndsWith(".TryGetSchema", StringComparison.Ordinal));
            Assert.True(refEq.SpanStart < tryGetSchema.SpanStart);
            Assert.Contains(imuEnsure.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_schemaRegisteredRegistry" && a.Right.ToString() == "schemas");
            Assert.Contains(imuEnsure.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "ImuSchema.Register");

            var imuUpdate = P48CamFindMethod(imu, "Update");
            var handlerSnap = imuUpdate.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == "nativeFrameHandler"
                             && v.Initializer?.Value.ToString() == "ImuNativeFrameReady");
            var drainLoop = imuUpdate.DescendantNodes().OfType<WhileStatementSyntax>()
                .Single(w => w.Condition.ToString().IndexOf("_queue.TryDequeue", StringComparison.Ordinal) >= 0);
            Assert.True(handlerSnap.SpanStart < drainLoop.SpanStart);

            var lidar = P48CamParseSingle("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs");
            Assert.Contains(lidar.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && f.Declaration.Type.ToString() == "int[]"
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_scanCrossings"
                                                         && v.Initializer?.Value.ToString() == "new int[4]"));
            Assert.Contains(lidar.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && f.Declaration.Type.ToString() == "int"
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_scanCrossingCount"));
            Assert.Contains(lidar.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "EnsureScanCrossingCapacity"
                       && inv.ArgumentList.Arguments.Count == 1
                       && inv.ArgumentList.Arguments[0].Expression.ToString() == "_scanCrossingCount + 1");

            var pendingSlot = P48CamParseSingle("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudPendingFrameSlot.cs");
            Assert.Contains(pendingSlot.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && f.Declaration.Type.ToString() == "PointCloudFrame"
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_frame"));
            var setFrame = P48CamFindMethod(pendingSlot, "SetFrame");
            Assert.Contains(setFrame.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Snapshot"
                       && inv.ArgumentList.Arguments.Count == 1
                       && inv.ArgumentList.Arguments[0].Expression.ToString() == "frame");
            Assert.Contains(setFrame.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_frame" && a.Right.ToString() == "frame");

            var smokeSource = P48CamParseSingle("Unity2Foxglove/Assets/Scripts/PointCloud/PointCloudSmokeSource.cs");
            Assert.Contains(smokeSource.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Type.ToString() == "PointCloudFrame[]"
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_frameBuffers"));
            var fanoutSource = P48CamParseSingle("Unity2Foxglove/Assets/Scripts/PointCloud/Phase88PointCloudFanoutSource.cs");
            Assert.Contains(P48CamFindMethod(fanoutSource, "BuildFrame")
                    .DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "PointCloudFrame");

            var manualAcc = P48CamParseSingle("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase155and156ManualAcceptance.cs");
            var manualAccCls = manualAcc.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "Phase155and156ManualAcceptance");
            Assert.Contains(manualAccCls.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "StatusMessageUpdateIntervalSeconds"
                     && v.Initializer?.Value.ToString() == "0.5f");
            Assert.Contains(manualAccCls.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && f.Declaration.Type.ToString() == "float"
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "nextStatusMessageUpdateTime"));
            var manualUpdate = manualAccCls.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Update");
            var cadenceIf = manualUpdate.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(iff => iff.Condition.ToString() == "t >= nextStatusMessageUpdateTime");
            Assert.Contains(cadenceIf.Statement.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "statusMessage"
                     && a.Right.ToString() == "\"phase155 frame \" + Time.frameCount");

            var publishPipeline = P48CamParseSingle(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraJpegPublishPipeline.cs");
            Assert.Contains(P48CamFindMethod(publishPipeline, "AllowCaptureByFrameBudget")
                    .DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "CameraFrameBudgetPolicy.Evaluate");

            var payloads = P48CamParseSingle(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraJpegWorkerPayloads.cs");
            var encodeReq = P48CamFindMethod(payloads, "EncodeJpegRequest");
            var encodeCall = encodeReq.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "ManagedJpegEncoder.EncodeRgb24");
            Assert.Contains(encodeCall.ArgumentList.Arguments,
                arg => arg.NameColon?.Name.Identifier.ValueText == "flipVertical"
                       && arg.Expression.IsKind(SyntaxKind.TrueLiteralExpression));
            Assert.Contains(encodeReq.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Convert.ToBase64String");
            var captureIdCtor = payloads.DescendantNodes().OfType<StructDeclarationSyntax>()
                .Single(s => s.Identifier.ValueText == "CameraCaptureIdentity")
                .DescendantNodes().OfType<ConstructorDeclarationSyntax>().Single();
            Assert.Contains(captureIdCtor.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "Width" && a.Right.ToString() == "Math.Max(1, width)");
            Assert.Contains(captureIdCtor.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "Height" && a.Right.ToString() == "Math.Max(1, height)");

            var diagnostics = P48CamParseSingle(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraPublishDiagnostics.cs");
            Assert.Contains(diagnostics.DescendantNodes().OfType<InterpolatedStringTextSyntax>(),
                t => t.TextToken.ValueText.IndexOf("serializeMs=", StringComparison.Ordinal) >= 0);

            var cameraMain = P48CamParseSingle(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs");
            var cameraJpeg = P48CamParseSingle(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Jpeg.cs");
            Assert.Contains(cameraMain.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_lastPublishedCaptureUnixNs"));
            Assert.Contains(cameraJpeg.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "CameraJpegPublishOrderPolicy.ShouldPublish");
            var lateUpdate = P48CamFindMethod(cameraMain, "LateUpdate");
            var identityCtor = lateUpdate.DescendantNodes()
                .OfType<ObjectCreationExpressionSyntax>()
                .Single(oc => oc.Type.ToString() == "CameraCaptureIdentity");
            Assert.NotNull(identityCtor.ArgumentList);
            var identityArgs = identityCtor.ArgumentList.Arguments;
            Assert.Equal(4, identityArgs.Count);
            Assert.Equal("captureRenderTexture.width", identityArgs[2].Expression.ToString());
            Assert.Equal("captureRenderTexture.height", identityArgs[3].Expression.ToString());
            Assert.Contains(lateUpdate.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "OnReadbackComplete"
                       && inv.ArgumentList.Arguments.Count == 2
                       && inv.ArgumentList.Arguments[1].Expression.ToString() == "captureIdentity");
            Assert.Contains(P48CamFindMethod(cameraMain, "OnReadbackComplete")
                    .DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "QueueJpegFrame"
                       && inv.ArgumentList.Arguments.Any(a => a.Expression.ToString() == "identity"));
            Assert.Contains(P48CamFindMethod(cameraJpeg, "QueueJpegFrame")
                    .DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_jpegPublishPipeline.TryQueueFrame"
                       && inv.ArgumentList.Arguments.Any(a => a.Expression.ToString() == "identity"));

            var workerPipelineSource = File.ReadAllText(P48CamResolveFile(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraJpegPipeline.cs"));
            var workerPipeline = CSharpSyntaxTree.ParseText(workerPipelineSource).GetCompilationUnitRoot();
            Assert.Contains(workerPipeline.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "EncodeJpegWorkerLoop");
            Assert.Empty(P48CamFindForbiddenUnityApiReferences(workerPipelineSource));
            Assert.NotEmpty(P48CamFindForbiddenUnityApiReferences(
                "#if UNITY_5_3_OR_NEWER && !UNITY_EDITOR\nclass C { void EncodeJpegWorkerLoop() { var t = new Texture2D(1, 1); } }\n#endif"));
            Assert.NotEmpty(P48CamFindForbiddenUnityApiReferences(
                "#if UNITY_EDITOR\nclass C { void EncodeJpegWorkerLoop() { UnityEngine.ImageConversion.EncodeToJPG(null); } }\n#endif"));
        }

        [Fact]
        public void ointCloudLaserScanAndDracoContracts()
        {
            var pcRoot = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            var publishFrame = Assert.Single(
                pcRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "PublishFrame" && m.ParameterList.Parameters.Count == 2);
            var mainThreadGuard = Assert.Single(
                publishFrame.DescendantNodes().OfType<IfStatementSyntax>(),
                s => SyntaxFactory.AreEquivalent(s.Condition, SyntaxFactory.ParseExpression("!IsUnityMainThread()")));
            var mainThreadThrow = Assert.Single(mainThreadGuard.Statement.DescendantNodesAndSelf().OfType<ThrowStatementSyntax>());
            var mainThreadCtor = Assert.IsType<ObjectCreationExpressionSyntax>(mainThreadThrow.Expression);
            Assert.Equal("InvalidOperationException", mainThreadCtor.Type.ToString());
            Assert.Contains(
                mainThreadCtor.ArgumentList.Arguments,
                a => a.Expression is LiteralExpressionSyntax lit
                     && lit.Token.ValueText.Contains("PublishFrame must run on the Unity main thread", StringComparison.Ordinal));

            var laserRoot = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveLaserScanPublisher.cs");
            var update = Assert.Single(laserRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Update");
            var drainCall = Assert.Single(
                update.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "DrainQueuedPublishFrames");
            var managerGate = Assert.Single(
                update.DescendantNodes().OfType<IfStatementSyntax>(),
                s => SyntaxFactory.AreEquivalent(s.Condition, SyntaxFactory.ParseExpression("_manager == null")));
            Assert.True(drainCall.Span.End < managerGate.SpanStart);

            var onDisable = Assert.Single(laserRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "OnDisable");
            Assert.Contains(
                onDisable.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_warnedOffMainThreadPublishFrame"
                     && a.Right is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.Contains(
                onDisable.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ClearQueuedPublishFrames" && i.ArgumentList.Arguments.Count == 0);
            Assert.Contains(
                onDisable.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "base.OnDisable" && i.ArgumentList.Arguments.Count == 0);

            var clearQueued = Assert.Single(laserRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ClearQueuedPublishFrames");
            Assert.Contains(
                clearQueued.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_queuedPublishFrames.TryDequeue");
            AssertInterlockedReset(clearQueued, "_queuedPublishFrameCount");
            AssertInterlockedReset(clearQueued, "_queuedOffMainThreadPublishFrameCount");
            AssertInterlockedReset(clearQueued, "_droppedQueuedPublishFrameCount");

            var dracoRoot = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/PointCloud/DracoPointCloudEncoderSidecar.cs");
            var stop = Assert.Single(dracoRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Stop");
            var closeCall = Assert.Single(
                stop.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "CloseProcessStreams"
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].ToString() == "process");
            var reapCall = Assert.Single(
                stop.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Task.Run"
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].Expression is ParenthesizedLambdaExpressionSyntax lam
                     && lam.ParameterList.Parameters.Count == 0
                     && lam.Body is InvocationExpressionSyntax inner
                     && inner.Expression.ToString() == "ReapProcess"
                     && inner.ArgumentList.Arguments.Count == 3
                     && inner.ArgumentList.Arguments[0].Expression.ToString() == "process"
                     && inner.ArgumentList.Arguments[1].Expression.ToString() == "stderrTask"
                     && inner.ArgumentList.Arguments[2].Expression.ToString() == "stop");
            Assert.True(closeCall.Span.End < reapCall.SpanStart);
            var closeHelper = Assert.Single(dracoRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "CloseProcessStreams");
            Assert.Contains(closeHelper.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "process.StandardOutput.BaseStream.Close");
            Assert.Contains(closeHelper.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "process.StandardError.BaseStream.Close");

            var builderRoot = ParseCSharp("Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Builders/Ros2CdrPointCloudBuilder.cs");
            var mapDatatype = Assert.Single(builderRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "MapDatatype");
            Assert.True(HasModifier(mapDatatype.Modifiers, SyntaxKind.PrivateKeyword));
            Assert.True(HasModifier(mapDatatype.Modifiers, SyntaxKind.StaticKeyword));
            Assert.Equal("byte", mapDatatype.ReturnType.ToString());
            Assert.Single(mapDatatype.ParameterList.Parameters, p => p.Type?.ToString() == "PointCloudPackedNumericType");
            var defaultSection = Assert.Single(
                mapDatatype.DescendantNodes().OfType<SwitchSectionSyntax>(),
                sec => sec.Labels.OfType<DefaultSwitchLabelSyntax>().Any());
            var unsupportedThrow = Assert.Single(defaultSection.DescendantNodes().OfType<ThrowStatementSyntax>());
            var unsupportedCtor = Assert.IsType<ObjectCreationExpressionSyntax>(unsupportedThrow.Expression);
            Assert.Equal("NotSupportedException", unsupportedCtor.Type.ToString());
            var unsupportedMessage = Assert.IsType<BinaryExpressionSyntax>(Assert.Single(unsupportedCtor.ArgumentList.Arguments).Expression);
            Assert.True(unsupportedMessage.IsKind(SyntaxKind.AddExpression));
            Assert.True(
                unsupportedMessage.Left is LiteralExpressionSyntax unsupportedPrefix
                && unsupportedPrefix.IsKind(SyntaxKind.StringLiteralExpression)
                && unsupportedPrefix.Token.ValueText == "Unsupported PointCloud packed numeric type: ");
            Assert.True(
                unsupportedMessage.Right is IdentifierNameSyntax unsupportedTypeArg
                && unsupportedTypeArg.Identifier.ValueText == "type");
            Assert.Contains(
                builderRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "writer.WriteUInt8"
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].Expression is InvocationExpressionSyntax inner
                     && inner.Expression.ToString() == "MapDatatype"
                     && inner.ArgumentList.Arguments.Count == 1
                     && inner.ArgumentList.Arguments[0].ToString() == "field.Type");

            var motionRoot = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.MotionCompensation.cs");
            var warnMotion = Assert.Single(motionRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "WarnMotionCompensation");
            var capGuard = Assert.Single(
                warnMotion.DescendantNodes().OfType<IfStatementSyntax>(),
                s => SyntaxFactory.AreEquivalent(s.Condition, SyntaxFactory.ParseExpression("_motionCompensationWarningCount < int.MaxValue")));
            Assert.Contains(
                capGuard.Statement.DescendantNodesAndSelf().OfType<PostfixUnaryExpressionSyntax>(),
                p => p.IsKind(SyntaxKind.PostIncrementExpression) && p.Operand.ToString() == "_motionCompensationWarningCount");

            var pcDracoRoot = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Draco.cs");
            var shouldQueue = Assert.Single(pcDracoRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ShouldQueueVirtualLidarDracoFrame");
            var rateGuard = Assert.Single(
                shouldQueue.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is PrefixUnaryExpressionSyntax pref
                     && pref.Operand is InvocationExpressionSyntax inv
                     && inv.Expression.ToString() == "PointCloudPublishRateGate.ShouldPublish");
            var triviaText = string.Join(" ", rateGuard.GetLeadingTrivia().Select(t => t.ToString()));
            Assert.Contains("backward clock", triviaText, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("replay seek", triviaText, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Verifies point-cloud layout early exit, reusable uniform sampling buffers, post-branch
        /// capacity sizing, source-layout reuse, capacity-hinted LaserScan copies, and csproj entry.
        /// </summary>
        [Fact]
        public void PointCloudSamplingReuseAndLaserScanCopyContractsHold()
        {
            var packed = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/PointCloud/PointCloudPackedDataBuilder.cs");
            var fromMethod = FindMethod(packed, "From");
            Assert.Contains(fromMethod.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "layout.HasIntensity && layout.HasReflectivity && layout.HasRing && layout.HasTimeOffset"
                    && s.Statement.DescendantNodesAndSelf().OfType<BreakStatementSyntax>().Any());

            var qos = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Utilities/PointCloudQoS.cs");
            var buildUniform = qos.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "BuildUniformSampleIndices"
                    && m.ParameterList.Parameters.Count == 3);
            Assert.Contains(buildUniform.Modifiers, m => m.IsKind(SyntaxKind.InternalKeyword));
            Assert.Contains(buildUniform.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("void", buildUniform.ReturnType.ToString());
            Assert.Equal("int", buildUniform.ParameterList.Parameters[0].Type?.ToString());
            Assert.Equal("sourceCount", buildUniform.ParameterList.Parameters[0].Identifier.ValueText);
            Assert.Equal("int", buildUniform.ParameterList.Parameters[1].Type?.ToString());
            Assert.Equal("targetCount", buildUniform.ParameterList.Parameters[1].Identifier.ValueText);
            Assert.Equal("List<int>", buildUniform.ParameterList.Parameters[2].Type?.ToString());
            Assert.Equal("indices", buildUniform.ParameterList.Parameters[2].Identifier.ValueText);
            Assert.True(HasCall(buildUniform, "indices.Clear"));

            var reducer = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudQoSReducer.cs");
            var uniformField = FindFieldDeclarator(reducer, "_uniformSampleIndices");
            var uniformDecl = Assert.IsType<FieldDeclarationSyntax>(uniformField.Parent.Parent);
            Assert.Contains(uniformDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(uniformDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.DoesNotContain(uniformDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("List<int>", uniformDecl.Declaration.Type.ToString());
            Assert.NotNull(uniformField.Initializer);
            Assert.Equal("new List<int>()", uniformField.Initializer.Value.ToString());

            var prepare = reducer.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "PrepareFrameForQoS"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.InternalKeyword)));
            Assert.True(HasCall(prepare, "PointCloudQoS.BuildUniformSampleIndices", "pointCount", "pointBudget", "_uniformSampleIndices"));
            Assert.True(HasCall(prepare, "PointCloudQoS.BuildUniformSampleIndices", "_voxelSampleIndices.Count", "pointBudget", "_uniformSampleIndices"));
            foreach (var capExpr in new[]
            {
                "Math.Min(_voxelSampleIndices.Count, pointBudget)",
                "Math.Min(pointCount, pointBudget)",
                "count",
            })
            {
                Assert.Contains(prepare.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                        && a.Left.ToString() == "copy.Points.Capacity"
                        && a.Right.ToString() == capExpr);
            }

            Assert.Contains(prepare.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "packedLayout"
                    && a.Right.ToString() == "sourceLayout");

            var laser = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Builders/LaserScanMessageBuilder.cs");
            var toMutable = FindMethod(laser, "ToMutableList");
            Assert.Contains(toMutable.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "List<double>"
                    && o.ArgumentList != null
                    && o.ArgumentList.Arguments.Count == 1
                    && o.ArgumentList.Arguments[0].ToString() == "values.Count");
            Assert.True(HasCall(toMutable, "list.Add", "values[i]"));
        }

        /// <summary>
        /// Enforces the PointCloud publisher diagnostics partial and output-profile contracts,
        /// plus Phase 163-17 Draco task wait and registry wiring contracts.
        /// </summary>
        [Fact]
        public void PointCloudPublisherAndontractsHold()
        {
            PointCloudPartialBoundaryHelper.EnforcePointCloudDiagnosticsPartialBoundary();

            var publisherRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            var schemaProps = publisherRoots
                .SelectMany(root => root.DescendantNodes().OfType<PropertyDeclarationSyntax>())
                .Where(prop =>
                    string.Equals(prop.Identifier.ValueText, "SchemaName", StringComparison.Ordinal)
                    || string.Equals(prop.Identifier.ValueText, "SchemaNameOverride", StringComparison.Ordinal)
                    || string.Equals(prop.Identifier.ValueText, "DefaultTopic", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(schemaProps);
            foreach (var prop in schemaProps)
            {
                Assert.False(
                    prop.DescendantNodes().OfType<SwitchStatementSyntax>().Any(sw =>
                        string.Equals(sw.Expression.ToString(), "_outputMode", StringComparison.Ordinal)),
                    "SchemaName properties must derive from neutral PointCloudOutputProfile rather than switch (_outputMode).");
                Assert.False(
                    prop.DescendantNodes().OfType<SwitchExpressionSyntax>().Any(sw =>
                        string.Equals(sw.GoverningExpression.ToString(), "_outputMode", StringComparison.Ordinal)),
                    "SchemaName properties must derive from neutral PointCloudOutputProfile rather than _outputMode switch.");
            }

            var dracoSidecarRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/PointCloud/DracoPointCloudEncoderSidecar.cs");
            var waitMethods = dracoSidecarRoots
                .SelectMany(root => RoslynNegativeContractAssert.FindMethodsByName(root, "WaitForTask"))
                .Where(m => m.ParameterList.Parameters.Count == 3)
                .ToArray();
            Assert.NotEmpty(waitMethods);
            foreach (var method in waitMethods)
            {
                Assert.False(
                    method.DescendantNodes().OfType<CatchClauseSyntax>().Any(clause => clause.Declaration == null),
                    "DracoPointCloudEncoderSidecar.WaitForTask must not use a bare catch block that discards fault details.");
            }
        }

        private const string TransformPublisherPath = "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveTransformPublisher.cs";

        private const string CoordConverterPath = "Packages/backends/dev.terun.foxglove/Runtime/Sensors/CoordinateConverterFloat3.cs";

        private const string MazeBuilderPath = "Packages/backends/dev.terun.foxglove/Samples~/Virtual LiDAR Maze Demo/ProceduralMazeBuilder.cs";

        private const string LidarSchedulerPath = "Packages/backends/dev.terun.foxglove/Runtime/Sensors/Lidar/VirtualLidarScanScheduler.cs";

        private static IReadOnlyList<CompilationUnitSyntax> B1dTcParseAcrossProfiles(string relativePath)
        {
            var roots = new List<CompilationUnitSyntax>();
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var files = new List<string> { relativePath };
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var dir = Path.GetDirectoryName(fullPath);
            var stem = Path.GetFileNameWithoutExtension(fullPath);
            foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                         .OrderBy(p => p, StringComparer.Ordinal))
            {
                files.Add(Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/'));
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

        private static MethodDeclarationSyntax[] B1dTcFindMethods(
            IEnumerable<CompilationUnitSyntax> roots,
            string methodName)
        {
            return roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal))
                .ToArray();
        }

        private static readonly string[][] P48CamUnitySymbolProfiles =
        {
            Array.Empty<string>(),
            new[] { "UNITY_5_3_OR_NEWER" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_LINUX" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_OSX" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_STANDALONE", "UNITY_STANDALONE_WIN" },
            new[] { "UNITY_5_3_OR_NEWER", "UNITY_STANDALONE", "UNITY_STANDALONE_LINUX" },
        };

        private static List<string> P48CamFindForbiddenUnityApiReferences(string source)
        {
            var seenProfiles = new HashSet<string>(StringComparer.Ordinal);
            var profiles = new List<string[]>();
            foreach (var preset in P48CamUnitySymbolProfiles)
            {
                var key = string.Join("|", preset.OrderBy(s => s, StringComparer.Ordinal));
                if (seenProfiles.Add(key))
                    profiles.Add(preset);
            }

            foreach (var dynamicSet in P48CamEnumeratePreprocessorSymbolCombinations(source))
            {
                var key = string.Join("|", dynamicSet.OrderBy(s => s, StringComparer.Ordinal));
                if (seenProfiles.Add(key))
                    profiles.Add(dynamicSet);
            }

            var hits = new List<string>();
            foreach (var symbols in profiles)
            {
                var options = symbols.Length == 0
                    ? CSharpParseOptions.Default
                    : CSharpParseOptions.Default.WithPreprocessorSymbols(symbols);
                var root = CSharpSyntaxTree.ParseText(source, options).GetCompilationUnitRoot();
                foreach (var id in root.DescendantNodes().OfType<IdentifierNameSyntax>())
                {
                    var name = id.Identifier.ValueText;
                    if (name == "Texture2D" || name == "ImageConversion" || name == "UnityEngine")
                        hits.Add(name);
                }
            }

            return hits;
        }

        private static List<string[]> P48CamEnumeratePreprocessorSymbolCombinations(string source)
        {
            const int maxExactSymbols = 8;
            const int maxComponentSymbols = 12;

            var initialRoot = CSharpSyntaxTree.ParseText(source).GetRoot();
            var blocks = new List<HashSet<string>>();
            HashSet<string> currentBlock = null;
            var depth = 0;

            static void CollectSymbols(ExpressionSyntax condition, HashSet<string> target)
            {
                if (condition == null)
                    return;
                foreach (var id in condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
                {
                    var name = id.Identifier.ValueText;
                    if (!string.Equals(name, "true", StringComparison.Ordinal)
                        && !string.Equals(name, "false", StringComparison.Ordinal))
                        target.Add(name);
                }
            }

            foreach (var trivia in initialRoot.DescendantTrivia(descendIntoTrivia: true))
            {
                var structure = trivia.GetStructure();
                if (structure is IfDirectiveTriviaSyntax ifDir)
                {
                    if (depth == 0)
                        currentBlock = new HashSet<string>(StringComparer.Ordinal);
                    depth++;
                    CollectSymbols(ifDir.Condition, currentBlock);
                }
                else if (structure is ElifDirectiveTriviaSyntax elifDir)
                {
                    currentBlock ??= new HashSet<string>(StringComparer.Ordinal);
                    CollectSymbols(elifDir.Condition, currentBlock);
                }
                else if (structure is EndIfDirectiveTriviaSyntax)
                {
                    if (depth > 0)
                        depth--;
                    if (depth == 0 && currentBlock != null)
                    {
                        if (currentBlock.Count > 0)
                            blocks.Add(currentBlock);
                        currentBlock = null;
                    }
                }
            }

            if (currentBlock != null && currentBlock.Count > 0)
                blocks.Add(currentBlock);

            var allSymbols = new HashSet<string>(StringComparer.Ordinal);
            foreach (var block in blocks)
                allSymbols.UnionWith(block);

            if (allSymbols.Count == 0)
                return new List<string[]> { Array.Empty<string>() };

            var components = new List<string[]>();
            if (allSymbols.Count <= maxExactSymbols)
            {
                components.Add(allSymbols.OrderBy(s => s, StringComparer.Ordinal).ToArray());
            }
            else
            {
                var merged = new List<HashSet<string>>();
                foreach (var block in blocks)
                {
                    var combined = new HashSet<string>(block, StringComparer.Ordinal);
                    for (var i = merged.Count - 1; i >= 0; i--)
                    {
                        if (merged[i].Overlaps(combined))
                        {
                            combined.UnionWith(merged[i]);
                            merged.RemoveAt(i);
                        }
                    }
                    merged.Add(combined);
                }

                foreach (var comp in merged)
                {
                    if (comp.Count > maxComponentSymbols)
                        throw new InvalidOperationException("Preprocessor symbol count exceeds cap: " + comp.Count);
                    components.Add(comp.OrderBy(s => s, StringComparer.Ordinal).ToArray());
                }
            }

            var maxCombinations = components.Max(c => 1 << c.Length);
            var result = new List<string[]>(maxCombinations);
            var active = new List<string>();
            for (var index = 0; index < maxCombinations; index++)
            {
                active.Clear();
                foreach (var comp in components)
                {
                    var mask = index & ((1 << comp.Length) - 1);
                    for (var bit = 0; bit < comp.Length; bit++)
                    {
                        if ((mask & (1 << bit)) != 0)
                            active.Add(comp[bit]);
                    }
                }
                result.Add(active.Count == 0 ? Array.Empty<string>() : active.ToArray());
            }

            return result;
        }

        private static MethodDeclarationSyntax P48CamFindMethod(CompilationUnitSyntax root, string name)
        {
            var matches = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Where(m => m.Identifier.ValueText == name)
                .ToList();
            Assert.True(matches.Count == 1, $"Expected 1 method {name}, found {matches.Count}");
            return matches[0];
        }

        private static CompilationUnitSyntax P48CamParseSingle(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(P48CamResolveFile(relativePath))).GetCompilationUnitRoot();

        private static string P48CamResolveFile(string relativePath)
        {
            var explicitRoot = Environment.GetEnvironmentVariable("UNITY2FOXGLOVE_REPO_ROOT");
            var dir = !string.IsNullOrWhiteSpace(explicitRoot)
                ? new DirectoryInfo(Path.GetFullPath(explicitRoot))
                : new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git"))
                    || File.Exists(Path.Combine(dir.FullName, ".git")))
                {
                    return Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                }

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root for " + relativePath);
        }

        private static SyntaxNode ParseCSharp(string relativePath)
        {
            var fullPath = Path.Combine(LocateRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath)).GetRoot();
        }

        private static void AssertInterlockedReset(MethodDeclarationSyntax method, string fieldName)
        {
            Assert.Contains(
                method.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Interlocked.Exchange"
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].RefKindKeyword.IsKind(SyntaxKind.RefKeyword)
                     && i.ArgumentList.Arguments[0].Expression.ToString() == fieldName
                     && i.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax lit
                     && lit.Token.ValueText == "0");
        }

        private static bool HasModifier(SyntaxTokenList modifiers, SyntaxKind kind)
            => modifiers.Any(m => m.IsKind(kind));

        private static string LocateRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Scripts", "architecture", "structure_guards.py"))
                    && Directory.Exists(Path.Combine(dir, "Packages", "backends", "dev.terun.foxglove")))
                {
                    return dir;
                }
                var parent = Directory.GetParent(dir);
                if (parent == null)
                    break;
                dir = parent.FullName;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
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

        private static CompilationUnitSyntax ParseTree(string relativePath, params string[] preprocessorSymbols)
        {
            var fullPath = ResolveFile(relativePath);
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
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
