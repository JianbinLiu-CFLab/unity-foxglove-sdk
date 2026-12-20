// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, XML project, and C++ token-stream structural contracts covering runtime hardening, ROS2 bridge scheduler/sidecar ownership, point-cloud/LaserScan/Draco lifecycle guards, and Media Foundation encoder setup.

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
    public sealed class SidecarVideoAndBridgeStructuralContractTests
    {
        [Fact]
        public void Phase100RuntimeHardeningContracts()
        {
            var shellRoot = ParseCSharp("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Ros2BridgeRuntimeShell.cs");
            var tryStart = Assert.Single(shellRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryStart");
            var disabledGuard = Assert.Single(
                tryStart.DescendantNodes().OfType<IfStatementSyntax>(),
                s => SyntaxFactory.AreEquivalent(s.Condition, SyntaxFactory.ParseExpression("!enabled || !autoConnect")));
            Assert.Contains(
                disabledGuard.Statement.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_lifecycleState"
                     && a.Right.ToString() == "Ros2BridgeRuntimeLifecycleState.Stopped");
            Assert.Contains(
                disabledGuard.Statement.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.TrueLiteralExpression));
            var unavailable = Assert.Single(shellRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "GetUnavailableReason");
            Assert.Contains(
                unavailable.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression is LiteralExpressionSyntax lit
                     && lit.IsKind(SyntaxKind.StringLiteralExpression)
                     && lit.Token.ValueText == "ROS2 Bridge runtime is not ready.");

            var stateRoot = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/PointCloudPublishState.cs");
            var stateClass = Assert.Single(stateRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "PointCloudPublishState");
            AssertField(stateClass, "_hasPreparedPublishDemand", "bool", isPrivate: true, isStatic: false, isReadOnly: false);
            var setPrepared = Assert.Single(stateClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "SetPreparedDemand");
            Assert.Contains(
                setPrepared.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_hasPreparedPublishDemand"
                     && a.Right is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.TrueLiteralExpression));
            var clearPrepared = Assert.Single(stateClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ClearPreparedDemand");
            Assert.Contains(
                clearPrepared.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_hasPreparedPublishDemand"
                     && a.Right is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.FalseLiteralExpression));

            var camRoot = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs");
            var camOnDisable = Assert.Single(camRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "OnDisable");
            var camOnDestroy = Assert.Single(camRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "OnDestroy");
            Assert.Contains(
                camOnDisable.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "StopVideoSidecar" && i.ArgumentList.Arguments.Count == 0);
            Assert.Contains(
                camOnDestroy.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "StopVideoSidecar" && i.ArgumentList.Arguments.Count == 0);

            var camVideoRoot = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Video.cs");
            var stopVideo = Assert.Single(camVideoRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "StopVideoSidecar");
            Assert.Contains(
                stopVideo.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>(),
                c => c.Expression.ToString() == "_videoPublishPipeline"
                     && c.WhenNotNull is InvocationExpressionSyntax inv
                     && inv.Expression.ToString() == ".StopVideoSidecar"
                     && inv.ArgumentList.Arguments.Count == 1
                     && inv.ArgumentList.Arguments[0].ToString() == "DrainEncodedAccessUnits");

            var hubRoot = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxgloveLogHub.cs");
            var hubClass = Assert.Single(hubRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "FoxgloveLogHub");
            AssertConstFloatField(hubClass, "ManagerSearchIntervalSeconds");
            AssertConstFloatField(hubClass, "ScanIntervalSeconds");

            var frameRoot = ParseCSharp("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Ros2BridgeFrame.cs");
            var frameClass = Assert.Single(frameRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Ros2BridgeFrame");
            AssertField(frameClass, "_payload", "byte[]", isPrivate: true, isStatic: false, isReadOnly: true);
            AssertField(frameClass, "_payloadOffset", "int", isPrivate: true, isStatic: false, isReadOnly: true);
            AssertField(frameClass, "_payloadLength", "int", isPrivate: true, isStatic: false, isReadOnly: true);
            Assert.Contains(
                frameClass.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_payload"
                     && a.Right is ConditionalExpressionSyntax cond
                     && cond.Condition.ToString() == "clonePayload"
                     && cond.WhenTrue.ToString() == "(byte[])payload.Clone()"
                     && cond.WhenFalse.ToString() == "payload");
            var createOwned = Assert.Single(frameClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "CreateOwned");
            Assert.True(HasModifier(createOwned.Modifiers, SyntaxKind.InternalKeyword));
            Assert.True(HasModifier(createOwned.Modifiers, SyntaxKind.StaticKeyword));
            Assert.Equal("Ros2BridgeFrame", createOwned.ReturnType.ToString());
            Assert.Contains(
                createOwned.DescendantNodes().OfType<ArgumentSyntax>(),
                arg => arg.NameColon?.Name.Identifier.ValueText == "clonePayload"
                       && arg.Expression is LiteralExpressionSyntax lit
                       && lit.IsKind(SyntaxKind.FalseLiteralExpression));
            var createWireView = Assert.Single(frameClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "CreateWireOwnedView");
            Assert.True(HasModifier(createWireView.Modifiers, SyntaxKind.InternalKeyword));
            Assert.True(HasModifier(createWireView.Modifiers, SyntaxKind.StaticKeyword));
            Assert.Equal("Ros2BridgeFrame", createWireView.ReturnType.ToString());
            var payloadMemory = Assert.Single(frameClass.Members.OfType<PropertyDeclarationSyntax>(), p => p.Identifier.ValueText == "PayloadMemory");
            Assert.True(HasModifier(payloadMemory.Modifiers, SyntaxKind.PublicKeyword));
            Assert.Equal("ReadOnlyMemory<byte>", payloadMemory.Type.ToString());
            var payloadProp = Assert.Single(frameClass.Members.OfType<PropertyDeclarationSyntax>(), p => p.Identifier.ValueText == "Payload");
            Assert.True(HasModifier(payloadProp.Modifiers, SyntaxKind.PublicKeyword));
            Assert.Equal("byte[]", payloadProp.Type.ToString());
            Assert.Equal("PayloadMemory.ToArray()", payloadProp.ExpressionBody?.Expression.ToString());

            var writerRoot = ParseCSharp("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Ros2BridgeFrameWriter.cs");
            var measure = Assert.Single(writerRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Measure");
            Assert.Contains(
                measure.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.Expression.ToString() == "frame" && ma.Name.Identifier.ValueText == "PayloadLength");
            var writeStream = Assert.Single(
                writerRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "Write" && m.ParameterList.Parameters.Count == 3);
            Assert.Contains(
                writeStream.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "frame.WritePayloadTo"
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].ToString() == "destination");

            AssertCsprojCompiles("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj", "Phase100Validation.cs");
        }

        [Fact]
        public void Phase134_16BridgeSchedulerAndSidecarContracts()
        {
            var admissionRoot = ParseCSharp(
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Decomposed/Ros2BridgeOutboundScheduler/AdmissionAndWrites.cs");
            var prepare = Assert.Single(admissionRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "PrepareEnqueue");
            var measureAssign = Assert.Single(
                prepare.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "measurement"
                     && a.Right is InvocationExpressionSyntax inv
                     && inv.Expression.ToString() == "Ros2BridgeFrameWriter.Measure"
                     && inv.ArgumentList.Arguments.Count == 1
                     && inv.ArgumentList.Arguments[0].ToString() == "frame");
            var sizeCreate = Assert.Single(
                prepare.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "U2R2FrameSize.Create"
                     && i.ArgumentList.Arguments.Count == 3
                     && i.ArgumentList.Arguments[0].ToString() == "_limits"
                     && i.ArgumentList.Arguments[1].ToString() == "checked((ulong)measurement.HeaderBytes)"
                     && i.ArgumentList.Arguments[2].ToString() == "checked((ulong)measurement.PayloadBytes)");
            Assert.True(measureAssign.Span.End < sizeCreate.SpanStart);
            var oversizeReturns = prepare.DescendantNodes().OfType<CatchClauseSyntax>()
                .SelectMany(c => c.Block.DescendantNodes().OfType<ReturnStatementSyntax>())
                .Where(r => r.Expression?.ToString() == "Ros2BridgeOutboundEnqueueDisposition.Oversize")
                .ToArray();
            Assert.True(oversizeReturns.Length >= 2, "Expected Oversize return in both ArgumentException and capacity_exceeded catch blocks.");

            var modelsTokens = TokenizeCpp("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/ModelsAndBinding.inl");
            Assert.True(FindTokenSequence(modelsTokens, "class", "ScopedFd") >= 0);
            Assert.True(FindTokenSequence(modelsTokens, "~", "ScopedFd", "(", ")") >= 0);
            var parseArgsTokens = ExtractCppFunctionTokens(modelsTokens, "parse_args");
            Assert.Contains(parseArgsTokens, t => t.IsStringLiteral && t.Text == "--port must be an integer in 1..65535");

            var mainFileTokens = TokenizeCpp("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge.cpp");
            var mainTokens = ExtractCppFunctionTokens(mainFileTokens, "main");
            Assert.True(FindTokenSequence(mainTokens, "ScopedFd", "listen_fd", "(") >= 0);
            Assert.True(FindTokenSequence(mainTokens, "ScopedFd", "candidate", "(", "accepted", ".", "fd", ")") >= 0);
            Assert.True(FindTokenSequence(mainTokens, "std", "::", "make_shared", "<", "ScopedFd", ">", "(", "candidate", ".", "release", "(", ")", ")") >= 0);
            var factoryIdx = FindTokenSequence(mainTokens, "const", "BridgeGenerationFactory", "generation_factory");
            var makeUniqueIdx = FindTokenSequence(mainTokens, "return", "std", "::", "make_unique", "<", "BridgeNode", ">", "(");
            var processCallIdx = FindTokenSequence(mainTokens, "process_owned_client", "(");
            Assert.True(factoryIdx >= 0 && makeUniqueIdx > factoryIdx && processCallIdx > makeUniqueIdx);

            var dispatchTokens = TokenizeCpp("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/ProtocolDispatchAndMainSupport.inl");
            var ownedClientTokens = ExtractCppFunctionTokens(dispatchTokens, "process_owned_client");
            var ownershipIdx = FindTokenSequence(
                ownedClientTokens,
                "bridge_runtime", "::", "GenerationOwnership", "generation", "(", "std", "::", "move", "(", "*", "data_lease", ")", ")");
            var adoptIdx = FindTokenSequence(
                ownedClientTokens,
                "generation", ".", "adopt_entities", "(", "generation_factory", "(", ")", ")");
            Assert.True(ownershipIdx >= 0 && adoptIdx > ownershipIdx);

            var processClientTokens = ExtractCppFunctionTokens(dispatchTokens, "process_client");
            Assert.Contains(processClientTokens, t => t.IsStringLiteral && t.Text == "reject frame: missing or invalid op");
            Assert.True(FindTokenSequence(processClientTokens, "read_raw_frame", "(", "client_fd", ",", "node", ")") >= 0);
            Assert.True(FindTokenSequence(processClientTokens, "rclcpp", "::", "spin_some", "(", "node", ")", ";") >= 0);

            var framingTokens = TokenizeCpp("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/FramingAndParsing.inl");
            var readExactIntoTokens = ExtractCppFunctionTokens(framingTokens, "read_exact_into");
            Assert.True(FindTokenSequence(readExactIntoTokens, "const", "rclcpp", "::", "Node", "::", "SharedPtr", "&", "node") >= 0);
            Assert.True(FindTokenSequence(readExactIntoTokens, "if", "(", "node", ")", "{", "rclcpp", "::", "spin_some", "(", "node", ")", ";", "}") >= 0);
            var readRawTokens = ExtractCppFunctionTokens(framingTokens, "read_raw_frame");
            Assert.True(FindTokenSequence(readRawTokens, "read_exact", "(", "fd", ",") >= 0);
            Assert.True(FindTokenSequence(framingTokens, "bool", "read_exact", "(", "SocketHandle", "fd", ",") >= 0);
            Assert.Contains(framingTokens, t => t.IsStringLiteral && t.Text == "reject frame: topic must not contain newline");
            Assert.Contains(framingTokens, t => t.IsStringLiteral && t.Text == "reject frame: topic contains invalid ROS 2 characters");

            var sessionTokens = TokenizeCpp("Tools/ros2_bridge/unity2foxglove_ros2_bridge/src/unity2foxglove_ros2_bridge/SessionWriter.inl");
            Assert.Contains(sessionTokens, t => t.IsStringLiteral && t.Text == "reject frame: missing or invalid op");
            var deferredClientTokens = ExtractCppFunctionTokens(sessionTokens, "process_deferred_client");
            Assert.True(FindTokenSequence(deferredClientTokens, "read_raw_frame", "(", "client_fd", ",", "session", ".", "node", "(", ")", ")") >= 0);
            Assert.True(FindTokenSequence(deferredClientTokens, "session", ".", "spin_some", "(", ")", ";") >= 0);
        }

        [Fact]
        public void Phase140_16PointCloudLaserScanAndDracoContracts()
        {
            var pcRoot = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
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

            var laserRoot = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveLaserScanPublisher.cs");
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

            var dracoRoot = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/PointCloud/DracoPointCloudEncoderSidecar.cs");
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

            var builderRoot = ParseCSharp("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Builders/Ros2CdrPointCloudBuilder.cs");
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

            var motionRoot = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.MotionCompensation.cs");
            var warnMotion = Assert.Single(motionRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "WarnMotionCompensation");
            var capGuard = Assert.Single(
                warnMotion.DescendantNodes().OfType<IfStatementSyntax>(),
                s => SyntaxFactory.AreEquivalent(s.Condition, SyntaxFactory.ParseExpression("_motionCompensationWarningCount < int.MaxValue")));
            Assert.Contains(
                capGuard.Statement.DescendantNodesAndSelf().OfType<PostfixUnaryExpressionSyntax>(),
                p => p.IsKind(SyntaxKind.PostIncrementExpression) && p.Operand.ToString() == "_motionCompensationWarningCount");

            var pcDracoRoot = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Draco.cs");
            var shouldQueue = Assert.Single(pcDracoRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ShouldQueueVirtualLidarDracoFrame");
            var rateGuard = Assert.Single(
                shouldQueue.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is PrefixUnaryExpressionSyntax pref
                     && pref.Operand is InvocationExpressionSyntax inv
                     && inv.Expression.ToString() == "PointCloudPublishRateGate.ShouldPublish");
            var triviaText = string.Join(" ", rateGuard.GetLeadingTrivia().Select(t => t.ToString()));
            Assert.Contains("backward clock", triviaText, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("replay seek", triviaText, StringComparison.OrdinalIgnoreCase);

            AssertCsprojCompiles("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj", "Phase140_16Validation.cs");
        }

        [Fact]
        public void Phase82MediaFoundationSidecarContracts()
        {
            var mainRoot = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.cs");
            var mainClass = Assert.Single(mainRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "MediaFoundationH264EncoderSidecar");
            AssertField(mainClass, "_normalizer", "H264AccessUnitNormalizer", isPrivate: true, isStatic: false, isReadOnly: true);
            var isWindows = Assert.Single(mainClass.Members.OfType<PropertyDeclarationSyntax>(), p => p.Identifier.ValueText == "IsWindows");
            Assert.Equal("bool", isWindows.Type.ToString());
            Assert.True(HasModifier(isWindows.Modifiers, SyntaxKind.StaticKeyword));
            Assert.Equal("RuntimeInformation.IsOSPlatform(OSPlatform.Windows)", isWindows.ExpressionBody?.Expression.ToString());

            var interopRoot = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.ComInterop.cs");
            Assert.Contains(
                interopRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "MFStartup" && HasModifier(m.Modifiers, SyntaxKind.ExternKeyword));
            Assert.Contains(
                interopRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "CoCreateInstance" && HasModifier(m.Modifiers, SyntaxKind.ExternKeyword));
            Assert.Contains(
                interopRoot.DescendantNodes().OfType<InterfaceDeclarationSyntax>(),
                i => i.Identifier.ValueText == "ICodecAPI");
            Assert.Contains(
                interopRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "SetUINT64" && m.ParameterList.Parameters.Count == 2);

            var lifecycleRoot = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.Lifecycle.cs");
            Assert.Contains(
                lifecycleRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Rgb24ToNv12Converter.TryConvertRgb24ToNv12");
            Assert.Contains(
                lifecycleRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "LastError"
                     && a.Right is InvocationExpressionSyntax inv
                     && inv.Expression.ToString() == "DescribeException");

            var nativeRoot = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.NativeLifecycle.cs");
            var initMf = Assert.Single(nativeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "InitializeMediaFoundation");
            Assert.Contains(initMf.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "NativeMethods.MFStartup");

            var configure = Assert.Single(nativeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ConfigureEncoder");
            Assert.Contains(configure.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "NativeMethods.CoCreateInstance");
            var lowLatencyCall = Assert.Single(
                configure.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ConfigureLowLatencyEncoderOptions"
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].ToString() == "options");
            var setOutputCall = Assert.Single(
                configure.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_transform.SetOutputType");
            var setInputCall = Assert.Single(
                configure.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_transform.SetInputType");
            Assert.True(lowLatencyCall.Span.End < setOutputCall.SpanStart);
            Assert.True(setOutputCall.Span.End < setInputCall.SpanStart);

            var configLowLatency = Assert.Single(nativeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ConfigureLowLatencyEncoderOptions");
            Assert.Contains(configLowLatency.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "ApplyMftLowLatencyAttribute");
            Assert.Contains(
                configLowLatency.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.AsExpression) && b.Right.ToString() == "ICodecAPI");
            Assert.Contains(
                configLowLatency.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "SetCodecBool"
                     && i.ArgumentList.Arguments.Count == 4
                     && i.ArgumentList.Arguments[1].ToString() == "MfGuids.CODECAPI_AVLowLatencyMode");
            Assert.Contains(
                configLowLatency.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "SetCodecUInt32"
                     && i.ArgumentList.Arguments.Count == 4
                     && i.ArgumentList.Arguments[1].ToString() == "MfGuids.CODECAPI_AVEncMPVGOPSize");
            Assert.Contains(
                configLowLatency.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "SetCodecUInt32"
                     && i.ArgumentList.Arguments.Count == 4
                     && i.ArgumentList.Arguments[1].ToString() == "MfGuids.CODECAPI_AVEncMPVDefaultBPictureCount"
                     && i.ArgumentList.Arguments[2].ToString() == "0");

            var processInput = Assert.Single(nativeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ProcessInputFrame");
            Assert.Contains(processInput.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "_transform.ProcessInput");

            var createSample = Assert.Single(nativeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "CreateSample");
            Assert.Contains(
                createSample.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ThrowForHr"
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax lit
                     && lit.Token.ValueText == "IMFSample.SetSampleTime failed.");
            Assert.Contains(
                createSample.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ThrowForHr"
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax lit
                     && lit.Token.ValueText == "IMFSample.SetSampleDuration failed.");

            var outputRoot = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/MediaFoundationH264EncoderSidecar.Output.cs");
            var drainOutput = Assert.Single(outputRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "DrainEncoderOutput");
            var structToPtr = Assert.Single(
                drainOutput.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Marshal.StructureToPtr"
                     && i.ArgumentList.Arguments.Count == 3
                     && i.ArgumentList.Arguments[0].ToString() == "output"
                     && i.ArgumentList.Arguments[1].ToString() == "outputPtr");
            var processOutput = Assert.Single(
                drainOutput.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_transform.ProcessOutput");
            var ptrToStruct = Assert.Single(
                drainOutput.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Marshal.PtrToStructure<MftOutputDataBuffer>");
            Assert.True(structToPtr.Span.End < processOutput.SpanStart);
            Assert.True(processOutput.Span.End < ptrToStruct.SpanStart);

            var packPair = Assert.Single(outputRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "PackUInt32PairAsUInt64");
            Assert.Contains(
                packPair.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.BitwiseOrExpression));
            Assert.Equal(3, outputRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => i.Expression.ToString() == "attributes.SetUINT64"
                            && i.ArgumentList.Arguments.Count == 2
                            && i.ArgumentList.Arguments[1].Expression is InvocationExpressionSyntax inner
                            && inner.Expression.ToString() == "PackUInt32PairAsUInt64"));

            var describe = Assert.Single(outputRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "DescribeException");
            Assert.Contains(
                describe.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                lit => lit.IsKind(SyntaxKind.StringLiteralExpression) && lit.Token.ValueText == " HResult=0x");
        }

        private readonly struct CppToken
        {
            public readonly string Text;
            public readonly bool IsStringLiteral;

            public CppToken(string text, bool isStringLiteral)
            {
                Text = text;
                IsStringLiteral = isStringLiteral;
            }
        }

        private static SyntaxNode ParseCSharp(string relativePath)
        {
            var fullPath = Path.Combine(LocateRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath)).GetRoot();
        }

        private static void AssertCsprojCompiles(string csprojRelPath, string includePath)
        {
            var fullPath = Path.Combine(LocateRepoRoot(), csprojRelPath.Replace('/', Path.DirectorySeparatorChar));
            var doc = XDocument.Load(fullPath);
            Assert.Contains(
                doc.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => string.Equals((string)e.Attribute("Include"), includePath, StringComparison.Ordinal));
        }

        private static void AssertField(ClassDeclarationSyntax cls, string name, string type, bool isPrivate, bool isStatic, bool isReadOnly)
        {
            var field = Assert.Single(
                cls.Members.OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));
            Assert.Equal(type, field.Declaration.Type.ToString());
            Assert.Equal(isPrivate, HasModifier(field.Modifiers, SyntaxKind.PrivateKeyword));
            Assert.Equal(isStatic, HasModifier(field.Modifiers, SyntaxKind.StaticKeyword));
            Assert.Equal(isReadOnly, HasModifier(field.Modifiers, SyntaxKind.ReadOnlyKeyword));
        }

        private static void AssertConstFloatField(ClassDeclarationSyntax cls, string name)
        {
            var field = Assert.Single(
                cls.Members.OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));
            Assert.Equal("float", field.Declaration.Type.ToString());
            Assert.True(HasModifier(field.Modifiers, SyntaxKind.PrivateKeyword));
            Assert.True(HasModifier(field.Modifiers, SyntaxKind.ConstKeyword));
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

        private static CppToken[] TokenizeCpp(string relativePath)
        {
            var fullPath = Path.Combine(LocateRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            var src = File.ReadAllText(fullPath);
            var tokens = new List<CppToken>(src.Length / 4);
            var i = 0;
            while (i < src.Length)
            {
                var c = src[i];
                if (char.IsWhiteSpace(c))
                {
                    i++;
                    continue;
                }
                if (c == '/' && i + 1 < src.Length && src[i + 1] == '/')
                {
                    i += 2;
                    while (i < src.Length && src[i] != '\n')
                        i++;
                    continue;
                }
                if (c == '/' && i + 1 < src.Length && src[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < src.Length && !(src[i] == '*' && src[i + 1] == '/'))
                        i++;
                    i += 2;
                    continue;
                }
                if (c == '"')
                {
                    var start = ++i;
                    while (i < src.Length && src[i] != '"')
                    {
                        if (src[i] == '\\' && i + 1 < src.Length)
                            i += 2;
                        else
                            i++;
                    }
                    tokens.Add(new CppToken(src.Substring(start, i - start), isStringLiteral: true));
                    if (i < src.Length)
                        i++;
                    continue;
                }
                if (c == '\'')
                {
                    var start = i++;
                    while (i < src.Length && src[i] != '\'')
                    {
                        if (src[i] == '\\' && i + 1 < src.Length)
                            i += 2;
                        else
                            i++;
                    }
                    if (i < src.Length)
                        i++;
                    tokens.Add(new CppToken(src.Substring(start, i - start), isStringLiteral: false));
                    continue;
                }
                if (char.IsLetter(c) || c == '_')
                {
                    var start = i++;
                    while (i < src.Length && (char.IsLetterOrDigit(src[i]) || src[i] == '_'))
                        i++;
                    tokens.Add(new CppToken(src.Substring(start, i - start), isStringLiteral: false));
                    continue;
                }
                if (char.IsDigit(c))
                {
                    var start = i++;
                    while (i < src.Length && (char.IsLetterOrDigit(src[i]) || src[i] == '.'))
                        i++;
                    tokens.Add(new CppToken(src.Substring(start, i - start), isStringLiteral: false));
                    continue;
                }
                if (i + 1 < src.Length)
                {
                    var pair = src.Substring(i, 2);
                    if (pair == "::" || pair == "->" || pair == "<<" || pair == ">>"
                        || pair == "==" || pair == "!=" || pair == "<=" || pair == ">="
                        || pair == "&&" || pair == "||" || pair == "++" || pair == "--")
                    {
                        tokens.Add(new CppToken(pair, isStringLiteral: false));
                        i += 2;
                        continue;
                    }
                }
                tokens.Add(new CppToken(c.ToString(), isStringLiteral: false));
                i++;
            }
            return tokens.ToArray();
        }

        private static CppToken[] ExtractCppFunctionTokens(CppToken[] tokens, string functionName)
        {
            for (var i = 0; i < tokens.Length; i++)
            {
                if (tokens[i].IsStringLiteral || tokens[i].Text != functionName)
                    continue;
                if (i + 1 >= tokens.Length || tokens[i + 1].Text != "(")
                    continue;
                var parenDepth = 0;
                var j = i + 1;
                while (j < tokens.Length)
                {
                    if (!tokens[j].IsStringLiteral)
                    {
                        if (tokens[j].Text == "(") parenDepth++;
                        else if (tokens[j].Text == ")")
                        {
                            parenDepth--;
                            if (parenDepth == 0)
                                break;
                        }
                    }
                    j++;
                }
                if (j + 1 >= tokens.Length || tokens[j + 1].Text != "{")
                    continue;
                var bodyStart = j + 1;
                var braceDepth = 0;
                for (var k = bodyStart; k < tokens.Length; k++)
                {
                    if (!tokens[k].IsStringLiteral)
                    {
                        if (tokens[k].Text == "{") braceDepth++;
                        else if (tokens[k].Text == "}")
                        {
                            braceDepth--;
                            if (braceDepth == 0)
                            {
                                var slice = new CppToken[k - i + 1];
                                Array.Copy(tokens, i, slice, 0, slice.Length);
                                return slice;
                            }
                        }
                    }
                }
            }
            throw new InvalidOperationException("Could not locate C++ function body: " + functionName);
        }

        private static int FindTokenSequence(CppToken[] tokens, params string[] seq)
        {
            for (var i = 0; i + seq.Length <= tokens.Length; i++)
            {
                var matched = true;
                for (var j = 0; j < seq.Length; j++)
                {
                    if (tokens[i + j].IsStringLiteral || tokens[i + j].Text != seq[j])
                    {
                        matched = false;
                        break;
                    }
                }
                if (matched)
                    return i;
            }
            return -1;
        }

        private static string LocateRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Scripts", "validation", "source_text_inventory.py"))
                    && Directory.Exists(Path.Combine(dir, "Packages", "dev.unity2foxglove.sdk")))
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
    }
}
