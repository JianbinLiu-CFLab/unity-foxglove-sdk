// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Core
// Purpose: Consolidated Core contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    [Trait("Domain", "Core")]
    public sealed class SessionRuntimeContractsTests
    {
        [Fact]
        public void TickCoordinatorLockBoundaryAndManagerTeardownContracts()
        {
            // TickCoordinator: replay work stays inside lock (_playbackControlLock); live-time BroadcastTime stays outside.
            var tickRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/TickCoordinator.cs");
            var tickMethod = Assert.Single(tickRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Tick");
            var lockStmt = Assert.Single(tickMethod.DescendantNodes().OfType<LockStatementSyntax>(), l => l.Expression.ToString() == "_playbackControlLock");
            Assert.Contains(lockStmt.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => ContractInvokedName(i) == "PublishSnapshot");
            Assert.Contains(lockStmt.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => ContractInvokedName(i) == "Tick");

            var broadcastTimeCalls = tickMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(i => ContractInvokedName(i) == "BroadcastTime").ToArray();
            Assert.NotEmpty(broadcastTimeCalls);
            foreach (var call in broadcastTimeCalls)
            {
                Assert.True(call.SpanStart >= lockStmt.Span.End, "session.BroadcastTime() must execute outside lock (_playbackControlLock).");
                var liveTimeGuard = call.Ancestors().OfType<IfStatementSyntax>()
                    .FirstOrDefault(ifs => ifs.Condition.ToString() == "broadcastLiveTime");
                Assert.NotNull(liveTimeGuard);
                Assert.Contains(call, liveTimeGuard.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>());
            }

            // SessionGraphHandler: Interlocked.CompareExchange(ref _dirty, 0, 1) claims _dirty BEFORE serializing GetSnapshot().
            var graphRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/SessionGraphHandler.cs");
            var broadcast = Assert.Single(graphRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "BroadcastUpdate");
            var claimCall = FindContractInvocation(broadcast, "CompareExchange");
            Assert.Equal("Interlocked.CompareExchange", claimCall.Expression.ToString());
            Assert.Equal(3, claimCall.ArgumentList.Arguments.Count);
            Assert.Equal("ref _dirty", claimCall.ArgumentList.Arguments[0].ToString());
            Assert.Equal("0", claimCall.ArgumentList.Arguments[1].ToString());
            Assert.Equal("1", claimCall.ArgumentList.Arguments[2].ToString());
            var snapshotCall = FindContractInvocation(broadcast, "GetSnapshot");
            Assert.True(claimCall.SpanStart < snapshotCall.SpanStart, "SessionGraphHandler must claim _dirty before snapshotting the graph.");

            // FoxgloveRuntime.Lifecycle.RunStopCleanup detaches recorder strictly before disposing session, once per step.
            var runtimeLifecycleRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/FoxgloveRuntime.Lifecycle.cs");
            var runStopCleanup = Assert.Single(runtimeLifecycleRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "RunStopCleanup");
            var recordingStep = Assert.Single(
                runStopCleanup.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => ContractInvokedName(i) == "TryCleanup"
                     && i.ArgumentList.Arguments.Count == 3
                     && i.ArgumentList.Arguments[0].ToString() == "RuntimeStopCleanupStep.Recording"
                     && i.ArgumentList.Arguments[1].ToString() == "_recording.DetachFromSession");
            var sessionStep = Assert.Single(
                runStopCleanup.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => ContractInvokedName(i) == "TryCleanup"
                     && i.ArgumentList.Arguments.Count == 3
                     && i.ArgumentList.Arguments[0].ToString() == "RuntimeStopCleanupStep.Session"
                     && i.ArgumentList.Arguments[1].ToString().Contains("session?.Dispose()", StringComparison.Ordinal));
            Assert.True(recordingStep.SpanStart < sessionStep.SpanStart,
                "RunStopCleanup must invoke _recording.DetachFromSession strictly before session?.Dispose().");

            // FoxgloveManager.Server.StopServer: DetachTransportForwarders precedes _runtime.Stop.
            var serverRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var stopServer = Assert.Single(serverRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "StopServer" && m.ParameterList.Parameters.Count == 1);
            var detachCall = FindContractInvocation(stopServer, "DetachTransportForwarders");
            var runtimeStopRef = stopServer.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .FirstOrDefault(ma => ma.ToString() == "_runtime.Stop");
            Assert.NotNull(runtimeStopRef);
            Assert.True(detachCall.SpanStart < runtimeStopRef.SpanStart, "StopServer must detach transport forwarders before _runtime.Stop.");

            // Unity allocation & caching guards (51C-4..7).
            var cubeRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveSceneCubePublisher.cs");
            Assert.Contains(ContractFieldNames(cubeRoot), f => f == "_renderer");
            var applyColor = Assert.Single(cubeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ApplyColorToRenderer");
            var ensureCacheCall = FindContractInvocation(applyColor, "EnsureRendererCache");
            var getPropBlockCall = Assert.Single(
                applyColor.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_renderer.GetPropertyBlock"
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].ToString() == "_propertyBlock");
            Assert.True(ensureCacheCall.Span.End <= getPropBlockCall.SpanStart,
                "ApplyColorToRenderer must call EnsureRendererCache before accessing _renderer.GetPropertyBlock.");
            Assert.DoesNotContain(applyColor.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => ContractInvokedName(i) == "GetComponent");

            var laserRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveLaserScanPublisher.cs");
            Assert.Contains(ContractFieldNames(laserRoot), f => f == "_syntheticRanges");
            Assert.Contains(laserRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "BuildSyntheticRanges");

            var demoRoot = ParseContractCSharp("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs");
            Assert.Contains(ContractFieldNames(demoRoot), f => f == "_cachedCube");
            Assert.Contains(demoRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "FindCube");

            var hubRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveLogHub/FoxgloveLogHub.cs");
            var hubRegRoot = ParseContractCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveLogHub/FoxgloveLogHub.Registration.cs");
            Assert.Contains(ContractFieldNames(hubRoot), f => f == "ScanIntervalSeconds");
            Assert.Contains(hubRegRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "RegisterSource");
        }

        [Fact]
        public void CoreTickWebSocketSessionGeneratedAndResetContractsHold()
        {
            var tickRoot = P41RpcParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/TickCoordinator.cs");
            var clockTick = tickRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "playbackClock.Tick"
                    && inv.ArgumentList.Arguments.Count == 0);
            var replayTick = tickRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "replay.Tick");
            var clockOwner = clockTick.Ancestors().OfType<MethodDeclarationSyntax>().First();
            var replayOwner = replayTick.Ancestors().OfType<MethodDeclarationSyntax>().First();
            Assert.Same(clockOwner, replayOwner);
            Assert.True(clockTick.SpanStart < replayTick.SpanStart);

            var wsConn = P41RpcParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/WsConnection.cs");
            foreach (var waitName in new[] { "WaitForLivenessMonitor", "WaitForSendLoop" })
            {
                Assert.Contains(
                    wsConn.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == waitName
                        && inv.ArgumentList.Arguments.Count == 1
                        && inv.ArgumentList.Arguments[0].ToString() == "TimeSpan.FromMilliseconds(DisposeWaitTimeoutMs)");
            }
            Assert.Contains(
                wsConn.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "WsFrameCodec.ReadFrameAfterFirstHeaderByte"
                    && inv.ArgumentList.Arguments.Count >= 1
                    && inv.ArgumentList.Arguments[0].ToString() == "frameStream");

            var wsOpts = P41RpcParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/ManagedWebSocketOptions.cs");
            Assert.Contains(
                wsOpts.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "EstablishedIdleTimeoutMs" && p.Type.ToString() == "int");
            var wsAdmission = P41RpcParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/ManagedWsBackend/ManagedWsBackend.Handshake.cs");
            Assert.Contains(
                wsAdmission.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "ManagedWebSocketOptions.NormalizeEstablishedIdleTimeoutMs"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "_options.EstablishedIdleTimeoutMs");
            Assert.Contains(
                wsAdmission.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "ConfigureStreamTimeouts"
                    && inv.ArgumentList.Arguments.Count == 3
                    && inv.ArgumentList.Arguments[0].ToString() == "stream"
                    && inv.ArgumentList.Arguments[1].ToString() == "Timeout.Infinite"
                    && inv.ArgumentList.Arguments[2].ToString() == "Timeout.Infinite");

            var declaredTopics = P41RpcDeclaredTerunTopics(
                "Unity2Foxglove/Assets/Scripts/FullDemoVisualization/TestLog.cs",
                "Unity2Foxglove/Assets/Scripts/FullDemoVisualization/TestLog.MessagePack.cs");
            Assert.NotEmpty(declaredTopics);
            var generatedRoot = P41RpcParse(
                "Packages/backends/dev.terun.foxglove/Tests/Unit/Terun/Fixtures/PreExtractionMessagePack_Terun.g.cs.txt");
            var generatedClass = generatedRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "TestLog");
            Assert.Contains(
                generatedClass.BaseList?.Types ?? default,
                bt => bt.Type.ToString() == "IFoxgloveLogPolicySource");
            var topicCountProp = generatedClass.Members.OfType<PropertyDeclarationSyntax>()
                .Single(p => p.Identifier.ValueText == "FoxgloveLog_TopicCount");
            Assert.Equal(declaredTopics.Count.ToString(), topicCountProp.ExpressionBody?.Expression.ToString());
            var contractTopics = generatedClass.DescendantNodes()
                .OfType<ObjectCreationExpressionSyntax>()
                .Where(oc => oc.Type.ToString() == "TerunTopicContract"
                    && oc.ArgumentList != null
                    && oc.ArgumentList.Arguments.Count > 0
                    && oc.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                    && lit.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(oc => ((LiteralExpressionSyntax)oc.ArgumentList.Arguments[0].Expression).Token.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var topic in declaredTopics)
                Assert.Contains(topic, contractTopics);
            var position2Info = generatedClass.DescendantNodes()
                .OfType<ObjectCreationExpressionSyntax>()
                .Single(oc => oc.Type.ToString() == "FoxgloveLogTopicInfo"
                    && oc.ArgumentList != null
                    && oc.ArgumentList.Arguments.Count >= 4
                    && oc.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                    && lit.Token.ValueText == "/debug/position2");
            Assert.Equal("1f", position2Info.ArgumentList.Arguments[1].Expression.ToString());
            Assert.Equal("TerunPolicy.Change", position2Info.ArgumentList.Arguments[2].Expression.ToString());
            Assert.Equal("0.01f", position2Info.ArgumentList.Arguments[3].Expression.ToString());

            var sessionRoot = P41RpcParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession/FoxgloveSession.cs");
            foreach (var fieldRef in new[] { "ref _runtime", "ref _recorder" })
            {
                Assert.Contains(
                    sessionRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "Volatile.Write"
                        && inv.ArgumentList.Arguments.Count >= 1
                        && inv.ArgumentList.Arguments[0].ToString() == fieldRef);
                Assert.Contains(
                    sessionRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "Volatile.Read"
                        && inv.ArgumentList.Arguments.Count == 1
                        && inv.ArgumentList.Arguments[0].ToString() == fieldRef);
            }

            var logHubLifecycle = P41RpcParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveLogHub/FoxgloveLogHub.Lifecycle.cs");
            var resetStatic = P41RpcSingleMethod(logHubLifecycle, "ResetStaticState");
            Assert.Contains(
                resetStatic.AttributeLists.SelectMany(al => al.Attributes),
                attr => attr.Name.ToString() == "RuntimeInitializeOnLoadMethod"
                    && attr.ArgumentList != null
                    && attr.ArgumentList.Arguments.Count == 1
                    && attr.ArgumentList.Arguments[0].ToString() == "RuntimeInitializeLoadType.SubsystemRegistration");

            var recordingRoot = P41RpcParse(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Recording/RecordingController.cs");
            var attachMethod = P41RpcSingleMethod(recordingRoot, "AttachToSessionLocked");
            var unsub = attachMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .First(a => a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                    && a.Left.ToString() == "parameters.OnParameterChanged"
                    && a.Right.ToString() == "OnParameterChanged");
            var sub = attachMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Single(a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                    && a.Left.ToString() == "parameters.OnParameterChanged"
                    && a.Right.ToString() == "OnParameterChanged");
            Assert.True(unsub.SpanStart < sub.SpanStart);
        }

        /// <summary>
        /// Verifies Phase 164-49 schema/hasher and Phase 164-4 asset/parameter/graph/service hot-path contracts.
        /// </summary>
        [Fact]
        public void SchemaAssetAndSessionContractsHold()
        {
            var writerRoots = B1dSsParseAcrossProfiles(SchemaInfoWriterPath);
            B1dSsAssertNoNamespaceUsing(writerRoots, "System.Linq");
            var genMethods = B1dSsFindMethods(writerRoots, "GenerateSource");
            var verMethods = B1dSsFindMethods(writerRoots, "VerifyGeneratedInfo");
            Assert.NotEmpty(genMethods);
            Assert.NotEmpty(verMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(genMethods, "Sum");
            RoslynNegativeContractAssert.AssertNoInvocation(verMethods, "Sum");
            Assert.Empty(B1dSsFindMethods(writerRoots, "StringLiteral"));

            var valRoots = B1dSsParseAcrossProfiles(ModelValidatorPath);
            var validateTopicMethods = B1dSsFindMethods(valRoots, "ValidateTopicGroups");
            Assert.NotEmpty(validateTopicMethods);
            foreach (var m in validateTopicMethods)
            {
                Assert.Empty(m.DescendantNodes().OfType<LocalFunctionStatementSyntax>()
                    .Where(f => string.Equals(f.Identifier.ValueText, "ValidateDirectionalJsonNames", StringComparison.Ordinal)
                                || string.Equals(f.Identifier.ValueText, "HasMixedSchedule", StringComparison.Ordinal)));
            }

            var hashRoots = B1dSsParseAcrossProfiles(ManifestHasherPath);
            var shaMethods = B1dSsFindMethods(hashRoots, "Sha256Hex");
            Assert.NotEmpty(shaMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(shaMethods, "ToString",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "b", StringComparison.Ordinal)
                        && call.ArgumentList.Arguments.Count == 1
                        && call.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                        && string.Equals(lit.Token.ValueText, "x2", StringComparison.Ordinal));
            foreach (var m in shaMethods)
            {
                Assert.Empty(m.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                    .Where(o => string.Equals(o.Type.ToString(), "StringBuilder", StringComparison.Ordinal)));
            }

            var assetRoots = B1dSsParseAcrossProfiles(AssetRegistryPath);
            B1dSsAssertNoNamespaceUsing(assetRoots, "System.Linq");
            var tryResolveMethods = B1dSsFindMethods(assetRoots, "TryResolve");
            var tryReadMethods = B1dSsFindMethods(assetRoots, "TryReadResolvedFile");
            Assert.NotEmpty(tryResolveMethods);
            Assert.NotEmpty(tryReadMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(tryResolveMethods, "OrderByDescending");
            RoslynNegativeContractAssert.AssertNoInvocation(tryResolveMethods, "ToList");
            foreach (var m in tryReadMethods)
            {
                Assert.Empty(m.DescendantNodes().OfType<ArrayCreationExpressionSyntax>()
                    .Where(a => a.Type.ElementType is PredefinedTypeSyntax pt && pt.Keyword.IsKind(SyntaxKind.ByteKeyword)));
            }

            var paramRoots = B1dSsParseAcrossProfiles(SessionParamsPath);
            B1dSsAssertNoNamespaceUsing(paramRoots, "System.Linq");
            var setParamMethods = B1dSsFindMethods(paramRoots, "HandleSetParameters");
            var broadcastParamMethods = B1dSsFindMethods(paramRoots, "BroadcastParameterValues");
            Assert.NotEmpty(setParamMethods);
            Assert.NotEmpty(broadcastParamMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(setParamMethods, "Select");
            RoslynNegativeContractAssert.AssertNoInvocation(setParamMethods, "Where");
            foreach (var m in broadcastParamMethods)
            {
                Assert.Empty(m.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                    .Where(o => o.Type is GenericNameSyntax g && string.Equals(g.Identifier.ValueText, "HashSet", StringComparison.Ordinal)
                                && (o.ArgumentList == null || o.ArgumentList.Arguments.Count == 0)));
            }

            var graphRoots = B1dSsParseAcrossProfiles(GraphHandlerPath);
            var graphBroadcastMethods = B1dSsFindMethods(graphRoots, "BroadcastUpdate");
            Assert.NotEmpty(graphBroadcastMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(graphBroadcastMethods, "GetSubscribers",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "_graph", StringComparison.Ordinal));

            var serviceRoots = B1dSsParseAcrossProfiles(SessionServicesPath_S47);
            RoslynNegativeContractAssert.AssertNoInvocation(serviceRoots, "GetPendingCalls",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "_services", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(serviceRoots, "DrainCompleted",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "_services", StringComparison.Ordinal));
        }

        /// <summary>
        /// Verifies Phase 163-35 stateless converter and Phase 163-3 session connection/publish/service contracts.
        /// </summary>
        [Fact]
        public void SessionAndConverterContractsHold()
        {
            var coordRoots = B1cSesParseAcrossProfiles(CoordConverterPath);
            foreach (var root in coordRoots)
            {
                var serializeFieldAttrs = root.DescendantNodes()
                    .OfType<AttributeSyntax>()
                    .Where(a => string.Equals(a.Name.ToString(), "SerializeField", StringComparison.Ordinal)
                                || string.Equals(a.Name.ToString(), "UnityEngine.SerializeField", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(serializeFieldAttrs);
            }

            var connRoots = B1cSesParseAcrossProfiles(SessionConnectionPath);
            var broadcastCalls = connRoots
                .SelectMany(r => r.DescendantNodes().OfType<InvocationExpressionSyntax>())
                .Where(c => c.Expression is MemberAccessExpressionSyntax ma
                            && string.Equals(ma.Expression.ToString(), "_graph", StringComparison.Ordinal)
                            && string.Equals(ma.Name.Identifier.ValueText, "BroadcastUpdate", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(broadcastCalls);
            foreach (var call in broadcastCalls)
            {
                var exprStmt = call.Ancestors().OfType<ExpressionStatementSyntax>().FirstOrDefault();
                Assert.NotNull(exprStmt);
                var enclosingTry = exprStmt.Ancestors().OfType<TryStatementSyntax>().FirstOrDefault();
                if (enclosingTry != null)
                {
                    var isDirectChildOfTryBlock = exprStmt.Parent == enclosingTry.Block;
                    Assert.False(isDirectChildOfTryBlock,
                        "FoxgloveSession.Connection must guard _graph.BroadcastUpdate() rather than calling it unconditionally before catch.");
                }
            }

            var clientPubRoots = B1cSesParseAcrossProfiles(ClientPublishHandlerPath);
            RoslynNegativeContractAssert.AssertNoInvocation(clientPubRoots, "TryDecodeClientMessageData",
                call => call.ArgumentList.Arguments.Count >= 1
                        && string.Equals(call.ArgumentList.Arguments[0].Expression.ToString(), "data", StringComparison.Ordinal));

            var serviceRoots = B1cSesParseAcrossProfiles(SessionServicesPath_S49);
            foreach (var root in serviceRoots)
            {
                var parseBytesIds = root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken)
                                && string.Equals(t.ValueText, "ParseJsonPayloadBytes", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(parseBytesIds);
            }
        }

        private static CompilationUnitSyntax ParseContractCSharp(string relativePath)
        {
            var options = new CSharpParseOptions(preprocessorSymbols: new[]
            {
                "UNITY_5_3_OR_NEWER",
                "UNITY_EDITOR",
                "UNITY_EDITOR_WIN",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY"
            });
            return CSharpSyntaxTree.ParseText(ReadContractRepoFile(relativePath), options).GetCompilationUnitRoot();
        }

        private static string ReadContractRepoFile(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected file: " + relativePath);
            return File.ReadAllText(fullPath);
        }

        private static string[] ContractFieldNames(SyntaxNode root)
            => root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .Select(v => v.Identifier.ValueText)
                .ToArray();

        private static string ContractInvokedName(InvocationExpressionSyntax call)
        {
            return call.Expression switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText,
                _ => call.Expression.ToString()
            };
        }

        private static InvocationExpressionSyntax FindContractInvocation(SyntaxNode scope, string methodName)
        {
            var match = scope.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(i => ContractInvokedName(i) == methodName);
            Assert.NotNull(match);
            return match;
        }

        private static readonly string P41RpcRepoRoot = P41RpcFindRepoRoot();

        private static HashSet<string> P41RpcDeclaredTerunTopics(params string[] relativePaths)
        {
            var trees = relativePaths
                .Select(path => CSharpSyntaxTree.ParseText(
                    File.ReadAllText(P41RpcPath(path)),
                    path: path))
                .ToArray();
            foreach (var tree in trees)
                Assert.DoesNotContain(tree.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);

            var compilation = CSharpCompilation.Create(
                "DeclarativeRpcTopicResolution",
                trees,
                new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            var topics = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tree in trees)
            {
                var model = compilation.GetSemanticModel(tree);
                var root = tree.GetCompilationUnitRoot();
                foreach (var attr in root.DescendantNodes().OfType<AttributeSyntax>())
                {
                    var name = attr.Name.ToString();
                    if (name != "Terun"
                        && name != "TerunAttribute"
                        && !name.EndsWith(".Terun", StringComparison.Ordinal)
                        && !name.EndsWith(".TerunAttribute", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    Assert.True(
                        attr.ArgumentList != null && attr.ArgumentList.Arguments.Count > 0,
                        $"Missing [Terun] topic argument in {tree.FilePath}.");
                    var first = attr.ArgumentList.Arguments[0].Expression;
                    var constant = model.GetConstantValue(first);
                    Assert.True(
                        constant.HasValue && constant.Value is string resolved && !string.IsNullOrEmpty(resolved),
                        $"Could not resolve constant [Terun] topic expression '{first}' in {tree.FilePath}.");
                    topics.Add((string)constant.Value);
                }
            }

            return topics;
        }

        private static CompilationUnitSyntax P41RpcParse(string relativePath)
        {
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(P41RpcPath(relativePath)));
            Assert.DoesNotContain(tree.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
            return tree.GetCompilationUnitRoot();
        }

        private static MethodDeclarationSyntax P41RpcSingleMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == name);

        private static string P41RpcPath(string relativePath)
            => Path.Combine(P41RpcRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static string P41RpcFindRepoRoot()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return dir.FullName;
            }

            throw new DirectoryNotFoundException("Could not locate repository root.");
        }

        private const string SchemaInfoWriterPath = "Packages/backends/dev.terun.foxglove/Editor/Terun/TerunSchemaInfoWriter.cs";

        private const string ModelValidatorPath = "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationModelValidator.cs";

        private const string ManifestHasherPath = "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunManifest/TerunManifestHasher.cs";

        private const string AssetRegistryPath = "Packages/backends/dev.terun.foxglove/Runtime/Core/Assets/FoxgloveAssetRegistry.cs";

        private const string SessionParamsPath = "Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession.Parameters.cs";

        private const string GraphHandlerPath = "Packages/backends/dev.terun.foxglove/Runtime/Core/Session/SessionGraphHandler.cs";

        private const string SessionServicesPath_S47 = "Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession.Services.cs";

        private static void B1dSsAssertNoNamespaceUsing(IEnumerable<CompilationUnitSyntax> roots, string ns)
        {
            foreach (var root in roots)
            {
                Assert.Empty(root.DescendantNodes().OfType<UsingDirectiveSyntax>()
                    .Where(u => u.Alias == null && string.Equals(u.Name?.ToString(), ns, StringComparison.Ordinal)));
            }
        }

        private static IReadOnlyList<CompilationUnitSyntax> B1dSsParseAcrossProfiles(string relativePath)
        {
            var roots = new List<CompilationUnitSyntax>();
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var files = new List<string> { relativePath };
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var decomposedDir = Path.Combine(Path.GetDirectoryName(fullPath), "Decomposed", Path.GetFileNameWithoutExtension(fullPath));
            if (Directory.Exists(decomposedDir))
            {
                foreach (var child in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    files.Add(Path.GetRelativePath(repoRoot, child).Replace('\\', '/'));
                }
            }
            else
            {
                var dir = Path.GetDirectoryName(fullPath);
                var stem = Path.GetFileNameWithoutExtension(fullPath);
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    files.Add(Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/'));
                }
            }

            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            Assert.NotEmpty(roots);
            return roots;
        }

        private static MethodDeclarationSyntax[] B1dSsFindMethods(
            IEnumerable<CompilationUnitSyntax> roots,
            string methodName)
        {
            return roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal))
                .ToArray();
        }

        private const string CoordConverterPath = "Packages/backends/dev.terun.foxglove/Runtime/Sensors/CoordinateConverterFloat3.cs";

        private const string SessionConnectionPath = "Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession.Connection.cs";

        private const string ClientPublishHandlerPath = "Packages/backends/dev.terun.foxglove/Runtime/Core/Session/SessionClientPublishHandler.cs";

        private const string SessionServicesPath_S49 = "Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession.Services.cs";

        private static IReadOnlyList<CompilationUnitSyntax> B1cSesParseAcrossProfiles(string relativePath)
        {
            var roots = new List<CompilationUnitSyntax>();
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var files = new List<string> { relativePath };
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var decomposedDir = Path.Combine(Path.GetDirectoryName(fullPath), "Decomposed", Path.GetFileNameWithoutExtension(fullPath));
            if (Directory.Exists(decomposedDir))
            {
                foreach (var child in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    files.Add(Path.GetRelativePath(repoRoot, child).Replace('\\', '/'));
                }
            }
            else
            {
                var dir = Path.GetDirectoryName(fullPath);
                var stem = Path.GetFileNameWithoutExtension(fullPath);
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    files.Add(Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/'));
                }
            }

            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            Assert.NotEmpty(roots);
            return roots;
        }
    }
}
