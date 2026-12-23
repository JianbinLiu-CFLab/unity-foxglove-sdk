// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, JSON, and YAML structural contracts for subscription demand gating, camera raw output and transform native bridge wiring, replay/cursor allocation reuse, point-cloud deskew routing, and runtime harness lifecycle.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies structural contracts for subscription demand gating, camera raw and transform
    /// native bridge wiring, replay and cursor buffer reuse, point-cloud deskew options and
    /// bridge topic routing, and runtime harness lifecycle/tool listings.
    /// </summary>
    public sealed class DemandGatingReplayReuseAndHarnessLifecycleStructuralContractTests
    {
        private const string RuntimeTestsCsprojRelPath =
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj";

        /// <summary>
        /// Verifies reverse channel subscriber indexing, session/runtime/manager demand gating,
        /// caller-owned subscriber snapshots, publisher base preflight wiring, and camera pending
        /// readback default.
        /// </summary>
        [Fact]
        public void SubscriptionDemandGatingAndPublisherPreflightContractsHold()
        {
            var registry = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Core/Registries/SubscriptionRegistry.cs");
            var byChannelField = FindFieldDeclarator(registry, "_byChannel");
            var byChannelDecl = Assert.IsType<FieldDeclarationSyntax>(byChannelField.Parent.Parent);
            Assert.Contains(byChannelDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(byChannelDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.DoesNotContain(byChannelDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            var copySubs = FindMethod(registry, "CopySubscribersForChannel");
            Assert.Contains(copySubs.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            Assert.DoesNotContain(copySubs.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            var hasSubs = FindMethod(registry, "HasSubscribersForChannel");
            Assert.True(HasCallAnyArgs(hasSubs, "_byChannel.TryGetValue"));

            var session = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/FoxgloveSession.cs");
            var sessionDemand = FindMethod(session, "HasChannelDemand");
            Assert.Contains(sessionDemand.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            Assert.DoesNotContain(sessionDemand.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Contains(sessionDemand.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Volatile.Read"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].RefKindKeyword.IsKind(SyntaxKind.RefKeyword)
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "_recorder");

            var lockField = FindFieldDeclarator(session, "_subscriberScratchLock");
            var lockDecl = Assert.IsType<FieldDeclarationSyntax>(lockField.Parent.Parent);
            Assert.DoesNotContain(lockDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            var sessionPub = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/Decomposed/FoxgloveSession/FoxgloveSession.Publishing.cs");
            Assert.Contains(sessionPub.DescendantNodes().OfType<LockStatementSyntax>(),
                l => l.Expression.ToString() == "_subscriberScratchLock"
                    && HasCall(l.Statement, "_subscriptions.CopySubscribersForChannel", "channelId", "_subscriberScratch"));

            var runtime = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Core/Runtime/FoxgloveRuntime.cs");
            var runtimeDemand = FindMethod(runtime, "HasChannelDemand");
            Assert.Contains(runtimeDemand.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            Assert.DoesNotContain(runtimeDemand.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.NotNull(runtimeDemand.ExpressionBody);
            Assert.Contains("_session?.HasChannelDemand(channelId)", runtimeDemand.ExpressionBody.Expression.ToString(), StringComparison.Ordinal);

            var managerPub = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");
            var tryPrepare = FindMethod(managerPub, "TryPrepareSchemaPublish");
            Assert.Contains(tryPrepare.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            Assert.DoesNotContain(tryPrepare.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Contains(tryPrepare.ParameterList.Parameters,
                p => p.Identifier.ValueText == "requireDemand"
                    && p.Type != null
                    && p.Type.ToString() == "bool"
                    && p.Default != null
                    && p.Default.Value.IsKind(SyntaxKind.TrueLiteralExpression));
            Assert.True(HasCall(tryPrepare, "_runtime.HasChannelDemand", "channelId"));

            var pubBase = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            var defaultPreflight = pubBase.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == "ShouldPreparePublishPayload"
                    && m.ParameterList.Parameters.Count == 0);
            Assert.NotNull(defaultPreflight);
            Assert.Contains(defaultPreflight.Modifiers, m => m.IsKind(SyntaxKind.ProtectedKeyword));
            Assert.Equal("bool", defaultPreflight.ReturnType.ToString());

            var encodingPreflight = pubBase.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == "ShouldPreparePublishPayload"
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].Type != null
                    && m.ParameterList.Parameters[0].Type.ToString() == "PublisherEffectiveEncoding"
                    && m.ParameterList.Parameters[0].Identifier.ValueText == "effectiveEncoding");
            Assert.NotNull(encodingPreflight);
            Assert.Contains(encodingPreflight.Modifiers, m => m.IsKind(SyntaxKind.ProtectedKeyword));
            Assert.Equal("bool", encodingPreflight.ReturnType.ToString());
            Assert.True(HasCall(encodingPreflight, "ResolvePublisherEncoding"));

            var sharedPreflight = pubBase.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == "ShouldPreparePublishPayload"
                    && m.ParameterList.Parameters.Count == 2);
            Assert.NotNull(sharedPreflight);
            Assert.True(HasCall(sharedPreflight, "WarnIfEncodingFallback", "resolution"));
            Assert.True(HasCallAnyArgs(sharedPreflight, "WarnEncodingMismatch"));
            Assert.True(HasCall(sharedPreflight, "PublisherEncodingPolicy.ToProtocolEncoding", "attemptedEncoding"));
            Assert.Contains(sharedPreflight.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_manager.TryPrepareSchemaPublish"
                    && i.ArgumentList.Arguments.Any(a => a.NameColon != null
                        && a.NameColon.Name.Identifier.ValueText == "requireDemand"
                        && a.Expression.IsKind(SyntaxKind.TrueLiteralExpression)));

            var ordinaryHelper = FindMethod(pubBase, "ShouldPrepareOrdinaryTransportPayload");
            Assert.Contains(ordinaryHelper.Modifiers, m => m.IsKind(SyntaxKind.ProtectedKeyword));
            Assert.Contains(ordinaryHelper.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "_manager.HasOrdinaryTransportDemand");

            var camera = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.cs");
            var maxPending = FindFieldDeclarator(camera, "_maxPendingReadbacks");
            var maxPendingDecl = Assert.IsType<FieldDeclarationSyntax>(maxPending.Parent.Parent);
            Assert.DoesNotContain(maxPendingDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.NotNull(maxPending.Initializer);
            Assert.Equal("1", maxPending.Initializer.Value.ToString());
        }

        /// <summary>
        /// Verifies camera inspector neutral payload labeling, profile resolver topic defaults,
        /// native camera bridge symbol gating and raw eligibility, native asmdef references, and
        /// ROS-free transform native frame dispatch.
        /// </summary>
        [Fact]
        public void CameraRawOutputAndTransformNativeBridgeContractsHold()
        {
            var editor = ParseTree("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            Assert.Contains(editor.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "EditorGUILayout.LabelField"
                    && i.ArgumentList.Arguments.Any(a => ExtractString(a.Expression) == "Provider Payload"));

            var resolver = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraSensorProfileResolver.cs");
            var resolveRaw = FindMethod(resolver, "ResolveRawImageTopic");
            Assert.Contains(resolveRaw.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            Assert.Contains(resolveRaw.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("string", resolveRaw.ReturnType.ToString());

            var hasRawDemand = FindMethod(resolver, "HasRawImageDemand");
            Assert.Contains(hasRawDemand.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            Assert.Contains(hasRawDemand.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("bool", hasRawDemand.ReturnType.ToString());

            var applyDefaults = FindMethod(resolver, "ApplyDefaults");
            Assert.Contains(applyDefaults.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            Assert.Contains(applyDefaults.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("void", applyDefaults.ReturnType.ToString());
            Assert.Contains(applyDefaults.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "string.IsNullOrWhiteSpace(topic) || topic == activeDefaultTopic"
                    && s.Statement.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(
                        a => a.Left.ToString() == "topic"
                            && a.Right.ToString() == "ResolveCompressedImageTopic(profile, activeDefaultTopic)"));
            Assert.Contains(applyDefaults.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "string.IsNullOrWhiteSpace(rawTopic) || rawTopic == activeRawDefaultTopic"
                    && s.Statement.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(
                        a => a.Left.ToString() == "rawTopic"
                            && a.Right.ToString() == "ResolveRawImageTopic(profile, activeRawDefaultTopic)"));

            var bridgePath = ResolveFile("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityCameraNativeBridge.cs");
            var bridgeLines = File.ReadAllLines(bridgePath);
            Assert.Contains(bridgeLines, l => l.Trim() == "#if UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var bridge = ParseTree("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityCameraNativeBridge.cs", "UNITY_5_3_OR_NEWER", "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var refreshRaw = FindMethod(bridge, "RefreshRawImageBindings");
            Assert.True(HasCall(bridge, "RefreshRawImageBindings", "cameraPublishers"));
            var isRawEligible = FindMethod(bridge, "IsRawEligible");
            Assert.Equal("bool", isRawEligible.ReturnType.ToString());
            Assert.True(HasCall(refreshRaw, "IsRawEligible", "publisher"));

            var asmdefText = File.ReadAllText(ResolveFile("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Unity2Foxglove.Ros2ForUnity.Native.asmdef"));
            using (var doc = JsonDocument.Parse(asmdefText))
            {
                var refs = doc.RootElement.GetProperty("references")
                    .EnumerateArray()
                    .Select(e => e.GetString())
                    .ToList();
                Assert.Contains("Unity.FoxgloveSDK", refs);
                Assert.Contains("Unity2Foxglove.Ros2ForUnity.Runtime", refs);
                Assert.DoesNotContain("Unity.FoxgloveSDK.Runtime", refs);
            }

            var transformPub = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveTransformPublisher.cs");
            Assert.Contains(transformPub.DescendantNodes().OfType<EventFieldDeclarationSyntax>(),
                e => e.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                    && !e.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                    && SyntaxFactory.AreEquivalent(
                        e.Declaration.Type,
                        SyntaxFactory.ParseTypeName("Action<FrameTransformMessage>"))
                    && e.Declaration.Variables.Any(v => v.Identifier.ValueText == "FrameTransformReady"));
            Assert.Contains(transformPub.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "nativeHandler"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "FrameTransformReady");
            Assert.Contains(transformPub.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "publishNativeFrame"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "nativeHandler != null");
            Assert.Contains(transformPub.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "publishNativeFrame"
                    && s.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(
                        i => i.Expression.ToString() == "PublishNativeFrame"
                            && i.ArgumentList.Arguments.Count == 2
                            && i.ArgumentList.Arguments[0].Expression.ToString() == "nativeHandler"
                            && i.ArgumentList.Arguments[1].Expression.ToString().StartsWith("message ??= CreateMessage(", StringComparison.Ordinal)));
            var publishNative = FindMethod(transformPub, "PublishNativeFrame");
            Assert.Contains(publishNative.DescendantNodes().OfType<ForEachStatementSyntax>(),
                f => f.Identifier.ValueText == "subscriber"
                    && f.Expression.ToString() == "nativeHandler.GetInvocationList()");
        }

        /// <summary>
        /// Verifies replay snapshot dictionary reuse, capped history sorting/trimming, cursor
        /// endpoint pre-encoded response bytes and pooled body reading, explicit CORS byte writing,
        /// and non-mutable replay time-frame buffers.
        /// </summary>
        [Fact]
        public void ReplayReuseAndCursorEndpointAllocationContractsHold()
        {
            var engine = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/McapReplayEngine.cs");
            var snapshotField = FindFieldDeclarator(engine, "_snapshotLatestByChannel");
            var snapshotFieldDecl = Assert.IsType<FieldDeclarationSyntax>(snapshotField.Parent.Parent);
            Assert.DoesNotContain(snapshotFieldDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Contains(snapshotFieldDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));

            var load = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/Decomposed/McapReplayEngine/Load.cs");
            var snapshot = FindMethod(load, "Snapshot");
            var latestVar = snapshot.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .First(v => v.Identifier.ValueText == "latestByChannel"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "_snapshotLatestByChannel");
            var clearCall = snapshot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "latestByChannel.Clear"
                    && i.ArgumentList.Arguments.Count == 0);
            Assert.True(latestVar.SpanStart < clearCall.SpanStart);

            var historyFile = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/Decomposed/McapReplayEngine/History.cs");
            var history4 = historyFile.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "History" && m.ParameterList.Parameters.Count == 4);
            Assert.NotNull(history4.ExpressionBody);
            Assert.True(SyntaxFactory.AreEquivalent(
                history4.ExpressionBody.Expression,
                SyntaxFactory.ParseExpression("History(fromTimeNs, toTimeNs, result, maxMessages, null)")));

            var history5 = historyFile.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "History" && m.ParameterList.Parameters.Count == 5);
            Assert.Contains(history5.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "result.Add"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression is ObjectCreationExpressionSyntax obj
                    && obj.Type.ToString() == "McapMessage");
            Assert.True(HasCall(history5, "result.Sort", "CompareMessages"));
            Assert.True(HasCall(history5, "TrimHistoryToLatestMessages", "result", "maxMessages"));

            var historyCandidate = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/Decomposed/McapReplayEngine/HistoryCandidate.cs");
            var trim = FindMethod(historyCandidate, "TrimHistoryToLatestMessages");
            Assert.Contains(trim.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(trim.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("void", trim.ReturnType.ToString());

            var endpoint = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            var acceptedField = FindFieldDeclarator(endpoint, "AcceptedCursorResponseBytes");
            var acceptedDecl = Assert.IsType<FieldDeclarationSyntax>(acceptedField.Parent.Parent);
            Assert.Contains(acceptedDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Contains(acceptedDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));

            var handle = FindMethod(endpoint, "Handle");
            Assert.Contains(handle.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString().StartsWith("result.Success && string.Equals(result.Message, \"Cursor accepted.\"", StringComparison.Ordinal)
                    && HasCall(s.Statement, "TryWrite", "context", "202", "AcceptedCursorResponseBytes", "cors"));

            var readBody = FindMethod(endpoint, "ReadBody");
            Assert.Contains(readBody.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "maxBodyBytes"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "generation.Options.MaxBodyBytes");
            Assert.True(HasCall(readBody, "ArrayPool<byte>.Shared.Rent", "maxBodyBytes + 1"));
            Assert.Contains(readBody.DescendantNodes().OfType<FinallyClauseSyntax>(),
                f => HasCall(f.Block, "ArrayPool<byte>.Shared.Return", "buffer"));
            Assert.True(HasCall(readBody, "encoding.GetString", "buffer", "0", "total"));

            var tryWriteBytes = endpoint.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "TryWrite"
                    && m.ParameterList.Parameters.Count == 4
                    && m.ParameterList.Parameters[2].Type.ToString() == "byte[]"
                    && m.ParameterList.Parameters[3].Type.ToString() == "CorsDecision");
            Assert.Contains(tryWriteBytes.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.CoalesceAssignmentExpression)
                    && a.Left.ToString() == "bytes"
                    && a.Right.ToString() == "Array.Empty<byte>()");
            Assert.True(HasCall(tryWriteBytes, "context.Response.OutputStream.Write", "bytes", "0", "bytes.Length"));

            var queue = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/WsSendQueue.cs");
            Assert.Contains(queue.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "Payload"
                    && a.Right.ToString() == "payload ?? Array.Empty<byte>()");

            var sessionTime = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/Decomposed/FoxgloveSession/FoxgloveSession.TimeAndEncoding.cs");
            var broadcastReplay = FindMethod(sessionTime, "BroadcastReplayBinary");
            Assert.Single(broadcastReplay.ParameterList.Parameters);
            Assert.Equal("byte[]", broadcastReplay.ParameterList.Parameters[0].Type.ToString());
            Assert.Equal("data", broadcastReplay.ParameterList.Parameters[0].Identifier.ValueText);

            AssertRuntimeProjectIncludes("Phase164_8Validation.cs");
        }

        /// <summary>
        /// Verifies point-cloud motion compensation fields, shared-clock FixedUpdate pose sampling,
        /// acquisition-frame fields, and per-topic R2FU PointCloud2 bridge routing.
        /// </summary>
        [Fact]
        public void PointCloudDeskewOptionsAndBridgeTopicRoutingContractsHold()
        {
            var pub = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            var enableField = FindFieldDeclarator(pub, "_enableMotionCompensation");
            var enableDecl = Assert.IsType<FieldDeclarationSyntax>(enableField.Parent.Parent);
            Assert.DoesNotContain(enableDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.True(enableField.Initializer == null || enableField.Initializer.Value.IsKind(SyntaxKind.FalseLiteralExpression));

            var topicField = FindFieldDeclarator(pub, "_deskewedPackedPointCloudTopic");
            var topicDecl = Assert.IsType<FieldDeclarationSyntax>(topicField.Parent.Parent);
            Assert.DoesNotContain(topicDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));

            var rateField = FindFieldDeclarator(pub, "_deskewedPackedPointCloudMaxPublishRateHz");
            var rateDecl = Assert.IsType<FieldDeclarationSyntax>(rateField.Parent.Parent);
            Assert.DoesNotContain(rateDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.NotNull(rateField.Initializer);
            Assert.Equal("2f", rateField.Initializer.Value.ToString());

            var fixedUpdate = FindMethod(pub, "FixedUpdate");
            Assert.Empty(fixedUpdate.ParameterList.Parameters);
            Assert.Equal("void", fixedUpdate.ReturnType.ToString());
            Assert.DoesNotContain(fixedUpdate.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.True(HasCall(fixedUpdate, "_manager.GetSharedSensorClockUnixTime", "Time.fixedTimeAsDouble"));
            Assert.True(HasCallAnyArgs(fixedUpdate, "CoordinateConverter.UnityToFoxglovePosition"));
            Assert.True(HasCallAnyArgs(fixedUpdate, "CoordinateConverter.UnityToFoxgloveRotation"));
            Assert.True(HasCallAnyArgs(fixedUpdate, "_motionPoseHistory.Add"));

            var motion = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.MotionCompensation.cs");
            Assert.Contains(motion.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "PointCloudMotionCompensationInputConvention.ScanReferenceSensorFrame");
            Assert.NotNull(FindMethod(motion, "ShouldQueueDeskewedPackedPointCloudFrame"));

            var pointData = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/PointCloud/VirtualLidarPointData.cs");
            Assert.NotNull(FindFieldDeclarator(pointData, "AcquisitionX"));
            Assert.NotNull(FindFieldDeclarator(pointData, "HasAcquisitionFrame"));

            var buildJob = ParseTree("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/Lidar/VirtualLidarBuildPointsJob.cs", "UNITY_5_3_OR_NEWER");
            Assert.NotNull(FindFieldDeclarator(buildJob, "AcquisitionWorldToLocal"));

            var bridgePath = ResolveFile("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityPackedPointCloudBridge.cs");
            Assert.Contains(File.ReadAllLines(bridgePath), l => l.Trim() == "#if UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var bridge = ParseTree("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityPackedPointCloudBridge.cs", "UNITY_5_3_OR_NEWER", "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var resolveTopic = FindMethod(bridge, "ResolveFrameTopic");
            Assert.Contains(resolveTopic.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "frame.Topic");
            Assert.True(HasCall(bridge, "ResolveFrameTopic", "frame"));
            Assert.Contains(bridge.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => !f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                    && SyntaxFactory.AreEquivalent(
                        f.Declaration.Type,
                        SyntaxFactory.ParseTypeName("Dictionary<string, IPublisher<sensor_msgs.msg.PointCloud2>>")));
            Assert.True(HasCall(bridge, "_node.CreateSensorPublisher<sensor_msgs.msg.PointCloud2>", "topic"));
        }

        /// <summary>
        /// Verifies async GitLsFiles stream draining and timeout kill, Program lifecycle cleanup,
        /// interlocked timer counters, Phase97 live flag lookup, Program.cs.meta GUID stability,
        /// legacy tool listing entries, and RuntimeHarnessTests coverage.
        /// </summary>
        [Fact]
        public void RuntimeHarnessLifecycleTimerAndLegacyToolListingContractsHold()
        {
            var helper = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseRos2ForUnityValidationHelpers.cs");
            Assert.NotNull(FindFieldDeclarator(helper, "GitLsFilesTimeoutMilliseconds"));
            Assert.True(HasCall(helper, "process.StandardOutput.ReadToEndAsync"));
            Assert.True(HasCall(helper, "process.StandardError.ReadToEndAsync"));
            Assert.Contains(helper.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "process.Kill"
                    && i.ArgumentList.Arguments.Any(a => a.NameColon != null
                        && a.NameColon.Name.Identifier.ValueText == "entireProcessTree"
                        && a.Expression.IsKind(SyntaxKind.TrueLiteralExpression)));

            var program = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Program.cs");
            var mainCore = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/Program/MainCore.cs");
            var mainCoreMethod = FindMethod(mainCore, "MainCore");
            Assert.Contains(mainCoreMethod.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(mainCoreMethod.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("int", mainCoreMethod.ReturnType.ToString());
            Assert.Single(mainCoreMethod.ParameterList.Parameters);
            Assert.Equal("string[]", mainCoreMethod.ParameterList.Parameters[0].Type.ToString());
            Assert.True(HasCall(mainCoreMethod, "RunPhase97Health", "argList", "argSet"));

            var main = FindMethod(program, "Main");
            Assert.Contains(main.DescendantNodes().OfType<FinallyClauseSyntax>(),
                f => HasCall(f.Block, "TempMcapHelper.Cleanup"));
            Assert.True(HasCall(program, "Interlocked.Exchange", "ref stopping", "1"));
            Assert.True(HasCall(program, "Interlocked.Increment", "ref seq"));
            Assert.True(HasCall(program, "Interlocked.Increment", "ref tfSeq"));
            Assert.True(HasCall(program, "timer.Dispose", "disposed"));

            var collect = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/Program/CollectOptionValues.cs");
            var run97 = FindMethod(collect, "RunPhase97Health");
            Assert.True(HasCall(run97, "argSet.Contains", "\"--phase97-live\""));

            var metaLines = File.ReadAllLines(ResolveFile("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Program.cs.meta"));
            Assert.Contains(metaLines, l => l.Trim() == "MonoImporter:");
            Assert.Contains(metaLines, l => l.Trim() == "guid: b161da42b5a01a543b309c84c8e2dbca");

            var legacyField = FindFieldDeclarator(program, "LegacyToolFlags");
            var listedFlags = new HashSet<string>(
                legacyField.Initializer.Value.DescendantNodes().OfType<TupleExpressionSyntax>()
                    .Where(t => t.Arguments.Count >= 1)
                    .Select(t => ExtractString(t.Arguments[0].Expression))
                    .Where(s => s != null),
                StringComparer.Ordinal);
            foreach (var expected in new[]
            {
                "--phase97-health",
                "--phase98-sample-send-all",
                "--phase98-live",
                "--phase99-live",
                "--phase94-bridge-send",
                "--phase91-ros2-cdr-mcap",
                "--phase92-ros2-product-mcap",
                "--phase93-ros2-full-mcap",
                "--phase93-inspect-mcap",
                "--phase68-indexed-reader-smoke",
                "--phase44-all-schemas-mcap",
                "--phase139b-remote-data-loader-server",
            })
            {
                Assert.Contains(expected, listedFlags);
            }

            var harnessTests = ParseTree("Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/RuntimeHarnessTests.cs");
            foreach (var factName in new[]
            {
                "MainCleansTempMcapHelperInFinallyForAllEntrypoints",
                "RunTestsDoesNotOwnTempMcapHelperCleanup",
                "RuntimeGitLsFilesDrainsPipesBeforeTimedWait",
            })
            {
                var factMethod = FindMethod(harnessTests, factName);
                Assert.Contains(factMethod.AttributeLists.SelectMany(a => a.Attributes),
                    a => a.Name.ToString() == "Fact");
            }
        }

        private static void AssertRuntimeProjectIncludes(string fileName)
        {
            var doc = XDocument.Load(ResolveFile(RuntimeTestsCsprojRelPath));
            var includes = doc.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .Where(v => !string.IsNullOrEmpty(v))
                .ToList();
            Assert.Contains(includes, inc => inc.Replace('\\', '/').EndsWith(fileName, StringComparison.Ordinal));
        }

        private static bool HasCall(SyntaxNode root, string expressionText, params string[] expectedArgs)
        {
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText
                    && i.ArgumentList.Arguments.Count == expectedArgs.Length
                    && expectedArgs.Select((arg, idx) => i.ArgumentList.Arguments[idx].ToString() == arg).All(ok => ok));
        }

        private static bool HasCallAnyArgs(SyntaxNode root, string expressionText)
        {
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText);
        }

        private static string ExtractString(ExpressionSyntax expr)
        {
            return expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression)
                ? lit.Token.ValueText
                : null;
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
