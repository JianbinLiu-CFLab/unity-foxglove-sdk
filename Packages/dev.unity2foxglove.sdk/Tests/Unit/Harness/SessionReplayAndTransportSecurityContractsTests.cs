// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST structural contracts for FoxgloveSession locking, replay cursor/engine invariants, transport security, and core registries.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies Roslyn AST contracts for FoxgloveSession scratch locking, replay cursor and MCAP
    /// replay engine filtering, WebSocket/TLS transport security, and core registry semantics.
    /// </summary>
    [Trait("Domain", "Harness")]
    public sealed class SessionReplayAndTransportSecurityContractsTests
    {
        /// <summary>
        /// Verifies FoxgloveSession thread-static scratch reuse, lock boundaries, disposal clearing,
        /// replay cursor/orchestrator synchronization, and MCAP replay engine chunk-record contracts.
        /// </summary>
        [Fact]
        public void FoxgloveSessionReplayAndMcapEngineContractsHold()
        {
            var sessionTrees = P48SesParseMany(
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/FoxgloveSession.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/FoxgloveSession.Parameters.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/Decomposed/FoxgloveSession/FoxgloveSession.Lifecycle.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/Decomposed/FoxgloveSession/FoxgloveSession.Channels.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/Decomposed/FoxgloveSession/FoxgloveSession.Publishing.cs");

            var allFields = sessionTrees.SelectMany(t => t.DescendantNodes().OfType<FieldDeclarationSyntax>()).ToList();
            foreach (var fieldName in new[]
                     {
                         "s_publishSubscriberScratch",
                         "s_singleAdvertiseChannels",
                         "s_singleUnadvertiseChannelIds",
                         "s_jsonPublishStream",
                     })
            {
                var field = allFields.Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == fieldName));
                Assert.Contains(field.AttributeLists.SelectMany(a => a.Attributes),
                    attr => attr.Name.ToString() == "ThreadStatic");
            }

            var publish = P48SesFindMethod(sessionTrees, "Publish", 3);
            var publishReplay = P48SesFindMethod(sessionTrees, "PublishReplay");
            var sendAfterAdmission = P48SesFindMethod(sessionTrees, "SendSubscribersAfterLifecycleAdmission");
            var copySubs = P48SesFindMethod(sessionTrees, "CopySubscribersForPublish");
            Assert.Contains(publish.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "SendSubscribersAfterLifecycleAdmission");
            Assert.Contains(publishReplay.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "SendSubscribersAfterLifecycleAdmission");
            Assert.Contains(sendAfterAdmission.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "CopySubscribersForPublish");
            Assert.Contains(copySubs.DescendantNodes().OfType<LockStatementSyntax>(),
                lk => lk.Expression.ToString() == "_subscriberScratchLock");
            Assert.DoesNotContain(copySubs.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString().EndsWith("SendBinary", StringComparison.Ordinal)
                       || inv.Expression.ToString().EndsWith("SendDataBinary", StringComparison.Ordinal));

            var serializeAdv = P48SesFindMethod(sessionTrees, "SerializeSingleAdvertise");
            Assert.Contains(serializeAdv.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.CoalesceAssignmentExpression) && a.Left.ToString() == "s_singleAdvertiseChannels");
            Assert.Contains(serializeAdv.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "channels.Add");
            var advTry = serializeAdv.DescendantNodes().OfType<TryStatementSyntax>().Single();
            var advSerialize = advTry.Block.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "JsonConvert.SerializeObject");
            var advClear = advTry.Finally.Block.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "channels.Clear");
            Assert.True(advClear.SpanStart > advSerialize.SpanStart);

            var serializeUnadv = P48SesFindMethod(sessionTrees, "SerializeSingleUnadvertise");
            Assert.Contains(serializeUnadv.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.CoalesceAssignmentExpression) && a.Left.ToString() == "s_singleUnadvertiseChannelIds");
            Assert.Contains(serializeUnadv.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "channelIds.Add");
            var unadvTry = serializeUnadv.DescendantNodes().OfType<TryStatementSyntax>().Single();
            var unadvSerialize = unadvTry.Block.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "JsonConvert.SerializeObject");
            var unadvClear = unadvTry.Finally.Block.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "channelIds.Clear");
            Assert.True(unadvClear.SpanStart > unadvSerialize.SpanStart);

            var dispose = P48SesFindMethod(sessionTrees, "Dispose", 0);
            Assert.Contains(dispose.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Volatile.Write"
                       && inv.ArgumentList.Arguments.Count == 2
                       && inv.ArgumentList.Arguments[0].Expression.ToString() == "_recorder"
                       && inv.ArgumentList.Arguments[1].Expression.IsKind(SyntaxKind.NullLiteralExpression));
            Assert.Contains(dispose.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Volatile.Write"
                       && inv.ArgumentList.Arguments.Count == 2
                       && inv.ArgumentList.Arguments[0].Expression.ToString() == "_mirrorSink"
                       && inv.ArgumentList.Arguments[1].Expression.IsKind(SyntaxKind.NullLiteralExpression));

            var broadcast = P48SesFindMethod(sessionTrees, "BroadcastParameterValues");
            var broadcastTry = broadcast.DescendantNodes().OfType<TryStatementSyntax>().Single();
            Assert.NotNull(broadcastTry.Finally);
            Assert.Contains(broadcastTry.Block.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "List<string>"
                      && oc.ArgumentList != null
                      && oc.ArgumentList.Arguments.Count == 1
                      && oc.ArgumentList.Arguments[0].Expression.ToString() == "_parameterBroadcastNames");
            var broadcastSerialize = broadcast.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "JsonConvert.SerializeObject");
            var broadcastSubs = broadcast.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "GetParamSubscribersForChanged");
            var broadcastLoop = broadcast.DescendantNodes().OfType<ForEachStatementSyntax>()
                .Single(fe => fe.Expression.ToString() == "subscribedClientIds");
            Assert.True(broadcastSerialize.SpanStart > broadcastTry.Finally.Span.End);
            Assert.True(broadcastSubs.SpanStart > broadcastTry.Finally.Span.End);
            Assert.True(broadcastLoop.SpanStart > broadcastTry.Finally.Span.End);

            var publishJson = P48SesFindMethod(sessionTrees, "PublishJson", 3);
            Assert.Contains(publishJson.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "s_jsonPublishStream");
            Assert.Contains(publishJson.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "stream.SetLength"
                       && inv.ArgumentList.Arguments.Count == 1
                       && inv.ArgumentList.Arguments[0].Expression.ToString() == "0");

            var cursorReq = P48SesParseSingle("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/ReplayCursorRequest.cs");
            var cursorState = cursorReq.DescendantNodes().OfType<StructDeclarationSyntax>()
                .Single(s => s.Identifier.ValueText == "ReplayCursorState");
            Assert.Contains(cursorState.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "PlaybackStatusPlaying");
            Assert.Contains(cursorState.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "PlaybackStatusEnded");

            var cursorEndpoint = P48SesParseSingle("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            var jsonEscape = P48SesFindMethod(new[] { cursorEndpoint }, "JsonEscape");
            Assert.Contains(jsonEscape.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "JsonConvert.ToString");
            var corsAllowed = P48SesFindMethod(new[] { cursorEndpoint }, "IsCorsOriginAllowed");
            Assert.Contains(corsAllowed.DescendantNodes().OfType<IfStatementSyntax>(),
                iff => iff.Condition is PrefixUnaryExpressionSyntax p
                       && p.IsKind(SyntaxKind.LogicalNotExpression)
                       && p.Operand is InvocationExpressionSyntax inv
                       && inv.Expression.ToString() == "TryGetOriginBounds");

            var extCursor = P48SesParseSingle("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/ExternalReplayCursorController.cs");
            Assert.Contains(extCursor.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Volatile.Read"
                       && inv.ArgumentList.Arguments.Count == 1
                       && inv.ArgumentList.Arguments[0].Expression.ToString() == "_enabled");

            var sidecarWriter = P48SesParseSingle("Packages/dev.unity2foxglove.sdk/Runtime/Core/Recording/SchemaEvidenceSidecarWriter.cs");
            var publishSidecar = P48SesFindMethod(new[] { sidecarWriter }, "PublishStagedSidecar");
            Assert.Contains(publishSidecar.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "backupDirectory");
            Assert.Contains(publishSidecar.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                     && l.Token.ValueText.IndexOf("Preserved existing sidecar backup", StringComparison.Ordinal) >= 0);

            var orchestrator = P48SesParseSingle("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/ReplayOrchestrator.cs");
            foreach (var handlerField in new[]
                     {
                         "_replayMessageHandlers",
                         "_replayMessageContextHandlers",
                         "_replayBatchCompletedHandlers",
                     })
            {
                Assert.Contains(orchestrator.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "Volatile.Read"
                           && inv.ArgumentList.Arguments.Count == 1
                           && inv.ArgumentList.Arguments[0].Expression.ToString() == handlerField);
            }

            var replayLoad = P48SesParseSingle(
                "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/Decomposed/McapReplayEngine/Load.cs");
            var replayHistory = P48SesParseSingle(
                "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/Decomposed/McapReplayEngine/History.cs");

            var tickMethod = P48SesFindMethod(new[] { replayLoad }, "Tick", 2);
            var tickFilter = tickMethod.DescendantNodes().OfType<IfStatementSyntax>()
                .First(iff => iff.Condition is BinaryExpressionSyntax b
                              && b.IsKind(SyntaxKind.LessThanExpression)
                              && b.Left.ToString() == "logNs"
                              && b.Right.ToString() == "emitAfter");
            var tickAlloc = tickMethod.DescendantNodes().OfType<ArrayCreationExpressionSyntax>()
                .First(a => a.Type.ToString() == "byte[dataLen]");
            Assert.True(tickFilter.SpanStart < tickAlloc.SpanStart);
            Assert.Contains(tickMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "McapReplayChunkRecordReader.ReadNext");

            var snapshotMethod = P48SesFindMethod(new[] { replayLoad }, "Snapshot", 2);
            var snapshotFilter = snapshotMethod.DescendantNodes().OfType<IfStatementSyntax>()
                .First(iff => iff.Condition is BinaryExpressionSyntax b
                              && b.IsKind(SyntaxKind.GreaterThanExpression)
                              && b.Left.ToString() == "logNs"
                              && b.Right.ToString() == "clampedTime");
            var snapshotCopy = snapshotMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(inv => inv.Expression.ToString() == "McapSnapshotPayloadReader.CopyChunkPayloads");
            Assert.True(snapshotFilter.SpanStart < snapshotCopy.SpanStart);
            Assert.Contains(snapshotMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "McapReplayChunkRecordReader.ReadNext");

            var historyMethod = P48SesFindMethod(new[] { replayHistory }, "History", 5);
            var historyFilter = historyMethod.DescendantNodes().OfType<IfStatementSyntax>()
                .First(iff => iff.Condition.ToString() == "logNs < clampedFrom || logNs > clampedTo");
            var historyAlloc = historyMethod.DescendantNodes().OfType<ArrayCreationExpressionSyntax>()
                .First(a => a.Type.ToString() == "byte[dataLen]");
            Assert.True(historyFilter.SpanStart < historyAlloc.SpanStart);
            var historySort = historyMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "result.Sort"
                               && inv.ArgumentList.Arguments.Count == 1
                               && inv.ArgumentList.Arguments[0].Expression.ToString() == "CompareMessages");
            var historyTrim = historyMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "TrimHistoryToLatestMessages");
            Assert.True(historySort.SpanStart < historyTrim.SpanStart);
            Assert.Contains(historyMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "McapReplayChunkRecordReader.ReadNext");

            var chunkRecordReader = P48SesParseSingle(
                "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/McapReplayChunkRecordReader.cs");
            Assert.Single(chunkRecordReader.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                     && l.Token.ValueText == "MCAP opcode 0x00 is invalid inside chunk.");

            var recordDecoder = P48SesParseSingle(
                "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Reader/McapRecordDecoder.cs");
            Assert.Contains(recordDecoder.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "RequireExactSegmentEnd"
                       && inv.ArgumentList.Arguments.Count == 3
                       && inv.ArgumentList.Arguments[0].Expression.ToString() == "off"
                       && inv.ArgumentList.Arguments[1].Expression.ToString() == "mapEnd");
        }

        /// <summary>
        /// Verifies WsSendQueue monotonic timeout, FoxgloveCertificateDistributor cancellation/shutdown
        /// and HttpRequestSyntax line limits, FoxgloveTlsOptions key flags, WsFrameCodec stackalloc
        /// headers, and core asset/service/parameter registry contracts.
        /// </summary>
        [Fact]
        public void TransportSecurityAndCoreRegistryContractsHold()
        {
            var sendQueue = P48SesParseSingle("Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/WsSendQueue.cs");
            Assert.Contains(sendQueue.Usings, u => u.Name.ToString() == "System.Diagnostics");
            var waitUntilEmpty = P48SesFindMethod(new[] { sendQueue }, "WaitUntilEmpty");
            Assert.True(
                waitUntilEmpty.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Count(inv => inv.Expression.ToString() == "Stopwatch.GetTimestamp") >= 2);
            Assert.Contains(waitUntilEmpty.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "Stopwatch.Frequency");
            Assert.DoesNotContain(waitUntilEmpty.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "DateTime.UtcNow" || m.ToString() == "DateTime.Now");

            var certDist = P48SesParseSingle("Packages/dev.unity2foxglove.sdk/Runtime/Transport/Security/FoxgloveCertificateDistributor.cs");
            var certConstFields = certDist.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Where(f => f.Modifiers.Any(SyntaxKind.ConstKeyword))
                .SelectMany(f => f.Declaration.Variables)
                .ToDictionary(v => v.Identifier.ValueText, v => v.Initializer?.Value.ToString(), StringComparer.Ordinal);
            Assert.Equal("4096", certConstFields["MaxRequestLineBytes"]);
            Assert.Equal("1024 * 1024", certConstFields["MaxCertificateFileBytes"]);
            var handleClient = P48SesFindMethod(new[] { certDist }, "HandleClient");
            Assert.Contains(handleClient.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "ct.ThrowIfCancellationRequested");
            Assert.Contains(handleClient.DescendantNodes().OfType<CatchClauseSyntax>(),
                c => c.Declaration?.Type.ToString() == "OperationCanceledException");
            Assert.Contains(certDist.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "ReadFileWithinLimit");
            var writeFilePathOverload = certDist.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "WriteFile"
                             && m.ParameterList.Parameters.Count == 3
                             && m.ParameterList.Parameters[1].Type?.ToString() == "string");
            Assert.Contains(writeFilePathOverload.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "ReadFileWithinLimit");
            foreach (var reader in new[] { handleClient, P48SesFindMethod(new[] { certDist }, "DrainHeaders") })
            {
                var readLineCall = reader.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Single(inv => inv.Expression.ToString() == "HttpRequestSyntax.ReadLine");
                Assert.Equal(2, readLineCall.ArgumentList.Arguments.Count);
                Assert.Equal("MaxRequestLineBytes", readLineCall.ArgumentList.Arguments[1].Expression.ToString());
            }
            Assert.Contains(certDist.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && f.Declaration.Type.ToString() == "Task"
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_acceptLoopTask"));
            var start = P48SesFindMethod(new[] { certDist }, "Start");
            Assert.Contains(start.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_acceptLoopTask"
                     && a.Right is InvocationExpressionSyntax inv
                     && inv.Expression.ToString() == "Task.Run");
            var startReadLimitCalls = start.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(inv => inv.Expression.ToString() == "ReadFileWithinLimit"
                              && inv.ArgumentList.Arguments.Count == 2
                              && inv.ArgumentList.Arguments[1].Expression.ToString() == "MaxCertificateFileBytes")
                .ToList();
            Assert.Contains(startReadLimitCalls, inv => inv.ArgumentList.Arguments[0].Expression.ToString() == "_rootCaPath");
            Assert.Contains(startReadLimitCalls, inv => inv.ArgumentList.Arguments[0].Expression.ToString() == "_rootCaPemPath");
            Assert.DoesNotContain(start.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "File.ReadAllBytes");
            var stop = P48SesFindMethod(new[] { certDist }, "Stop");
            Assert.Contains(stop.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "StopNoLock");
            var stopNoLock = P48SesFindMethod(new[] { certDist }, "StopNoLock");
            Assert.Contains(stopNoLock.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "WaitForShutdownTask"
                       && inv.ArgumentList.Arguments.Count >= 1
                       && inv.ArgumentList.Arguments[0].Expression.ToString() == "_acceptLoopTask");
            Assert.Contains(stopNoLock.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_clientHandlersIdle.Wait");

            var handshake = P48SesParseSingle("Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/WsHandshakeHandler.cs");
            var httpSyntax = handshake.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "HttpRequestSyntax");
            var readLine = httpSyntax.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "ReadLine");
            Assert.True(readLine.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(inv => inv.Expression.ToString() == "stream.ReadByte") >= 2);
            Assert.Contains(readLine.DescendantNodes().OfType<ForStatementSyntax>(),
                fs => fs.Condition is BinaryExpressionSyntax cond
                      && cond.IsKind(SyntaxKind.LessThanExpression)
                      && cond.Left.ToString() == "count"
                      && cond.Right.ToString() == "maxBytes");
            Assert.Contains(readLine.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.LessThanExpression)
                     && b.Left.ToString() == "count + 1"
                     && b.Right.ToString() == "maxBytes");
            Assert.Contains(readLine.DescendantNodes().OfType<ThrowStatementSyntax>(),
                th => th.Expression is ObjectCreationExpressionSyntax oc && oc.Type.ToString() == "InvalidDataException");

            P48SesVerifyHttpLineAndCertificateSizeBehavior();

            var tlsOptions = P48SesParseSingle("Packages/dev.unity2foxglove.sdk/Runtime/Transport/Security/FoxgloveTlsOptions.cs");
            Assert.Contains(tlsOptions.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "X509KeyStorageFlags.DefaultKeySet");
            Assert.DoesNotContain(tlsOptions.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "X509KeyStorageFlags.Exportable");

            var frameCodec = P48SesParseSingle("Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/WsFrameCodec.cs");
            var readFrame3 = frameCodec.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "ReadFrame" && m.ParameterList.Parameters.Count == 3);
            var readFrameStackAllocs = readFrame3.DescendantNodes().OfType<StackAllocArrayCreationExpressionSyntax>()
                .Select(s => s.Type.ToString())
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("byte[2]", readFrameStackAllocs);
            Assert.DoesNotContain(readFrame3.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(),
                a => a.Type.ToString() == "byte[2]");

            var readFrameAfterHeader = P48SesFindMethod(new[] { frameCodec }, "ReadFrameAfterHeader");
            var afterHeaderStackAllocs = readFrameAfterHeader.DescendantNodes().OfType<StackAllocArrayCreationExpressionSyntax>()
                .Select(s => s.Type.ToString())
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("byte[2]", afterHeaderStackAllocs);
            Assert.Contains("byte[4]", afterHeaderStackAllocs);
            Assert.Contains("byte[8]", afterHeaderStackAllocs);
            var afterHeaderHeapAllocs = readFrameAfterHeader.DescendantNodes().OfType<ArrayCreationExpressionSyntax>()
                .Select(a => a.Type.ToString())
                .ToHashSet(StringComparer.Ordinal);
            Assert.DoesNotContain("byte[2]", afterHeaderHeapAllocs);
            Assert.DoesNotContain("byte[4]", afterHeaderHeapAllocs);
            Assert.DoesNotContain("byte[8]", afterHeaderHeapAllocs);

            var assetRegistry = P48SesParseSingle("Packages/dev.unity2foxglove.sdk/Runtime/Core/Assets/FoxgloveAssetRegistry.cs");
            Assert.Contains(assetRegistry.DescendantNodes().OfType<QualifiedNameSyntax>(),
                q => q.ToString() == "System.Security.SecurityException");
            Assert.Contains(assetRegistry.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "NormalizeUriPrefix");
            Assert.Contains(P48SesFindMethod(new[] { assetRegistry }, "RegisterRoot")
                    .DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "NormalizeUriPrefix");

            var serviceRegistry = P48SesParseSingle("Packages/dev.unity2foxglove.sdk/Runtime/Core/Services/FoxgloveServiceRegistry.cs");
            var sweepTimeouts = P48SesFindMethod(new[] { serviceRegistry }, "SweepTimeouts");
            Assert.Contains(sweepTimeouts.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "call.Fail");
            Assert.DoesNotContain(sweepTimeouts.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "RemovePendingCall" || inv.Expression.ToString() == "_pending.Remove");
            var drainCompletedTo = P48SesFindMethod(new[] { serviceRegistry }, "DrainCompletedTo");
            Assert.Contains(drainCompletedTo.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "RemovePendingCall");

            var paramSubs = P48SesParseSingle("Packages/dev.unity2foxglove.sdk/Runtime/Core/Registries/ParameterSubscriptionRegistry.cs");
            var unsubscribe = P48SesFindMethod(new[] { paramSubs }, "Unsubscribe");
            Assert.Contains(unsubscribe.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression)
                     && b.Left.ToString() == "subs"
                     && b.Right.IsKind(SyntaxKind.NullLiteralExpression));

            var registry = P48SesParseSingle("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Assert.Contains(registry.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Ci"
                       && inv.ArgumentList.Arguments.Count >= 3
                       && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax flagLit
                       && flagLit.Token.ValueText == "--phase163-4"
                       && inv.ArgumentList.Arguments[2].Expression.ToString() == "Phase163_4Validation.Validate");
        }

        private static void P48SesVerifyHttpLineAndCertificateSizeBehavior()
        {
            var exactMaxLine = new string('A', 4094);
            using (var exactStream = new MemoryStream(Encoding.ASCII.GetBytes(exactMaxLine + "\r\n")))
                Assert.Equal(exactMaxLine, HttpRequestSyntax.ReadLine(exactStream, 4096));

            using (var crAtCapStream = new MemoryStream(Encoding.ASCII.GetBytes(new string('A', 4095) + "\r\n")))
                Assert.Throws<InvalidDataException>(() => HttpRequestSyntax.ReadLine(crAtCapStream, 4096));

            using (var overlongStream = new MemoryStream(Encoding.ASCII.GetBytes(new string('A', 4097) + "\r\n")))
                Assert.Throws<InvalidDataException>(() => HttpRequestSyntax.ReadLine(overlongStream, 4096));

            var certPath = Path.GetTempFileName();
            var oversizedCertPath = Path.GetTempFileName();
            try
            {
                File.WriteAllText(certPath, "p48-cert-ok", Encoding.ASCII);
                File.WriteAllBytes(oversizedCertPath, new byte[(1024 * 1024) + 1]);

                using (var oversizedDist = new FoxgloveCertificateDistributor(oversizedCertPath))
                {
                    Assert.Throws<InvalidOperationException>(() => oversizedDist.Start("127.0.0.1", 0));
                    Assert.False(oversizedDist.IsRunning);
                }

                using var distributor = new FoxgloveCertificateDistributor(certPath, oversizedCertPath, clientIoTimeoutMs: 5000);
                distributor.Start("127.0.0.1", 0);
                var listenerField = typeof(FoxgloveCertificateDistributor).GetField("_listener", BindingFlags.Instance | BindingFlags.NonPublic);
                var listener = Assert.IsType<TcpListener>(listenerField?.GetValue(distributor));
                var endpoint = Assert.IsType<IPEndPoint>(listener.LocalEndpoint);

                var validResp = P48SesSendRawHttp(endpoint, "GET /rootCA.crt HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n");
                Assert.EndsWith("\r\n\r\np48-cert-ok", validResp, StringComparison.Ordinal);

                var exactBoundaryHeader = "X-Pad: " + new string('b', 4094 - 7);
                var boundaryResp = P48SesSendRawHttp(endpoint, "GET /rootCA.crt HTTP/1.1\r\nHost: localhost\r\n" + exactBoundaryHeader + "\r\nConnection: close\r\n\r\n");
                Assert.EndsWith("\r\n\r\np48-cert-ok", boundaryResp, StringComparison.Ordinal);

                var overlongRequestLine = "GET /rootCA.crt HTTP/1.1" + new string(' ', 4096) + "\r\nHost: localhost\r\n\r\n";
                var overlongReqResp = P48SesSendRawHttp(endpoint, overlongRequestLine);
                Assert.DoesNotContain("p48-cert-ok", overlongReqResp, StringComparison.Ordinal);
                Assert.DoesNotContain("HTTP/1.1 200", overlongReqResp, StringComparison.Ordinal);

                var overlongHeader = "X-Pad: " + new string('c', 4090);
                var overlongHdrResp = P48SesSendRawHttp(endpoint, "GET /rootCA.crt HTTP/1.1\r\nHost: localhost\r\n" + overlongHeader + "\r\n\r\n");
                Assert.DoesNotContain("p48-cert-ok", overlongHdrResp, StringComparison.Ordinal);
                Assert.DoesNotContain("HTTP/1.1 200", overlongHdrResp, StringComparison.Ordinal);

                var oversizedPemResp = P48SesSendRawHttp(endpoint, "GET /rootCA.pem HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n");
                Assert.DoesNotContain("HTTP/1.1 200", oversizedPemResp, StringComparison.Ordinal);
            }
            finally
            {
                if (File.Exists(certPath)) File.Delete(certPath);
                if (File.Exists(oversizedCertPath)) File.Delete(oversizedCertPath);
            }
        }

        private static string P48SesSendRawHttp(IPEndPoint endpoint, string rawRequest)
        {
            using var client = new TcpClient();
            client.Connect(endpoint.Address, endpoint.Port);
            using var stream = client.GetStream();
            stream.ReadTimeout = 5000;
            stream.WriteTimeout = 5000;
            var payload = Encoding.ASCII.GetBytes(rawRequest);
            try
            {
                stream.Write(payload, 0, payload.Length);
            }
            catch (IOException ex) when (ex.InnerException is SocketException sockEx
                                         && (sockEx.SocketErrorCode == SocketError.ConnectionReset
                                             || sockEx.SocketErrorCode == SocketError.ConnectionAborted
                                             || sockEx.SocketErrorCode == SocketError.Shutdown))
            {
                return string.Empty;
            }
            using var response = new MemoryStream();
            var buffer = new byte[1024];
            try
            {
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                    response.Write(buffer, 0, read);
            }
            catch (IOException ex) when (ex.InnerException is SocketException sockEx
                                         && sockEx.SocketErrorCode == SocketError.TimedOut)
            {
                throw new TimeoutException("Timed out reading HTTP response from FoxgloveCertificateDistributor.", ex);
            }
            catch (IOException ex) when (ex.InnerException is SocketException sockEx
                                         && (sockEx.SocketErrorCode == SocketError.ConnectionReset
                                             || sockEx.SocketErrorCode == SocketError.ConnectionAborted
                                             || sockEx.SocketErrorCode == SocketError.Shutdown))
            {
                // Server closed/reset the connection while rejecting an invalid or overlong request.
            }
            return Encoding.UTF8.GetString(response.ToArray());
        }

        private static MethodDeclarationSyntax P48SesFindMethod(
            IEnumerable<CompilationUnitSyntax> roots,
            string name,
            int? paramCount = null)
        {
            var matches = roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => m.Identifier.ValueText == name
                            && (!paramCount.HasValue || m.ParameterList.Parameters.Count == paramCount.Value))
                .ToList();
            Assert.True(matches.Count == 1, $"Expected 1 method {name}(params={paramCount}), found {matches.Count}");
            return matches[0];
        }

        private static CompilationUnitSyntax P48SesParseSingle(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(P48SesResolveFile(relativePath))).GetCompilationUnitRoot();

        private static List<CompilationUnitSyntax> P48SesParseMany(params string[] relativePaths)
            => relativePaths.Select(p => P48SesParseSingle(p)).ToList();

        private static string P48SesResolveFile(string relativePath)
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
    }
}
