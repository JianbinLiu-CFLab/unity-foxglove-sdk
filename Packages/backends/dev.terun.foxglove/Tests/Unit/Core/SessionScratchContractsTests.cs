// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Tests;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    [Trait("Domain", "Core")]
    public sealed class SessionScratchContractsTests
    {
        private const string CoreRoot = "Packages/backends/dev.terun.foxglove";

        [Fact]
        public void FoxgloveSessionReplayAndMcapEngineContractsHold()
        {
            var sessionTrees = ParseMany(
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession/FoxgloveSession.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession.Parameters.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession/FoxgloveSession.Lifecycle.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession/FoxgloveSession.Channels.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession/FoxgloveSession.Publishing.cs");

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

            var publish = FindMethod(sessionTrees, "Publish", 3);
            var publishReplay = FindMethod(sessionTrees, "PublishReplay");
            var sendAfterAdmission = FindMethod(sessionTrees, "SendSubscribersAfterLifecycleAdmission");
            var copySubs = FindMethod(sessionTrees, "CopySubscribersForPublish");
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

            var serializeAdv = FindMethod(sessionTrees, "SerializeSingleAdvertise");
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

            var serializeUnadv = FindMethod(sessionTrees, "SerializeSingleUnadvertise");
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

            var dispose = FindMethod(sessionTrees, "Dispose", 0);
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

            var broadcast = FindMethod(sessionTrees, "BroadcastParameterValues");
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

            var publishJson = FindMethod(sessionTrees, "PublishJson", 3);
            Assert.Contains(publishJson.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "s_jsonPublishStream");
            Assert.Contains(publishJson.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "stream.SetLength"
                       && inv.ArgumentList.Arguments.Count == 1
                       && inv.ArgumentList.Arguments[0].Expression.ToString() == "0");

            var cursorReq = ParseSingle("Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/ReplayCursorRequest.cs");
            var cursorState = cursorReq.DescendantNodes().OfType<StructDeclarationSyntax>()
                .Single(s => s.Identifier.ValueText == "ReplayCursorState");
            Assert.Contains(cursorState.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "PlaybackStatusPlaying");
            Assert.Contains(cursorState.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "PlaybackStatusEnded");

            var cursorEndpoint = ParseSingle("Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            var jsonEscape = FindMethod(new[] { cursorEndpoint }, "JsonEscape");
            Assert.Contains(jsonEscape.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "JsonConvert.ToString");
            var corsAllowed = FindMethod(new[] { cursorEndpoint }, "IsCorsOriginAllowed");
            Assert.Contains(corsAllowed.DescendantNodes().OfType<IfStatementSyntax>(),
                iff => iff.Condition is PrefixUnaryExpressionSyntax p
                       && p.IsKind(SyntaxKind.LogicalNotExpression)
                       && p.Operand is InvocationExpressionSyntax inv
                       && inv.Expression.ToString() == "TryGetOriginBounds");

            var extCursor = ParseSingle("Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/ExternalReplayCursorController.cs");
            Assert.Contains(extCursor.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Volatile.Read"
                       && inv.ArgumentList.Arguments.Count == 1
                       && inv.ArgumentList.Arguments[0].Expression.ToString() == "_enabled");

            var sidecarWriter = ParseSingle("Packages/backends/dev.terun.foxglove/Runtime/Core/Recording/SchemaEvidenceSidecarWriter.cs");
            var publishSidecar = FindMethod(new[] { sidecarWriter }, "PublishStagedSidecar");
            Assert.Contains(publishSidecar.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "backupDirectory");
            Assert.Contains(publishSidecar.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                     && l.Token.ValueText.IndexOf("Preserved existing sidecar backup", StringComparison.Ordinal) >= 0);

            var orchestrator = ParseSingle("Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/ReplayOrchestrator.cs");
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

            var chunkRecordReader = ParseSingle(
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Replay/McapReplayChunkRecordReader.cs");
            Assert.Single(chunkRecordReader.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                     && l.Token.ValueText == "MCAP opcode 0x00 is invalid inside chunk.");

            var recordDecoder = ParseSingle(
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Reader/McapRecordDecoder.cs");
            Assert.Contains(recordDecoder.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "RequireExactSegmentEnd"
                       && inv.ArgumentList.Arguments.Count == 3
                       && inv.ArgumentList.Arguments[0].Expression.ToString() == "off"
                       && inv.ArgumentList.Arguments[1].Expression.ToString() == "mapEnd");
        }

        [Fact]
        public void SessionConnectionAndEnvelopeContractsHold()
        {
            var providersRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.TerunTransportProviders.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(providersRoots, "_ros2BridgeNamespace");

            var connRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Core/Session/FoxgloveSession.Connection.cs");
            foreach (var root in connRoots)
            {
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>(),
                    ca => string.Equals(ca.Expression.ToString(), "_runtime", StringComparison.Ordinal)
                          && ca.WhenNotNull is InvocationExpressionSyntax inv
                          && inv.Expression is MemberBindingExpressionSyntax mb
                          && string.Equals(mb.Name.Identifier.ValueText, "RequestReplaySubscriberBackfill", StringComparison.Ordinal));
                Assert.DoesNotContain(
                    root.DescendantNodes().OfType<InterpolatedStringExpressionSyntax>(),
                    i => i.ToString().IndexOf("subscribe error: {ex.Message}", StringComparison.Ordinal) >= 0
                         || i.ToString().IndexOf("unsubscribe error: {ex.Message}", StringComparison.Ordinal) >= 0);
            }

            var timeBroadcasterRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Core/Session/SessionTimeBroadcaster.cs");
            var reserveMethods = timeBroadcasterRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "TryReserveBroadcast"))
                .ToArray();
            Assert.NotEmpty(reserveMethods);
            foreach (var m in reserveMethods)
            {
                Assert.DoesNotContain(
                    m.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                         && string.Equals(a.Left.ToString(), "_lastBroadcastTicks", StringComparison.Ordinal)
                         && string.Equals(a.Right.ToString(), "nowTicks", StringComparison.Ordinal));
            }

            var sessionRoots = ParseWithPartialsAcrossProfiles(CoreRoot + "/Runtime/Core/Session/FoxgloveSession/FoxgloveSession.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(sessionRoots, "BroadcastSessionSnapshot");

            var envelopeRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                CoreRoot + "/Runtime/Utilities/FoxgloveDebugOverlayEnvelope.cs");
            var tryCreateValue = envelopeRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "TryCreateValue"))
                .ToArray();
            Assert.NotEmpty(tryCreateValue);
            RoslynNegativeContractAssert.AssertNoObjectCreation(
                tryCreateValue,
                "Dictionary",
                creation => creation.Type is GenericNameSyntax g
                            && g.TypeArgumentList.Arguments.Count == 2
                            && string.Equals(g.TypeArgumentList.Arguments[0].ToString(), "string", StringComparison.Ordinal)
                            && string.Equals(g.TypeArgumentList.Arguments[1].ToString(), "object", StringComparison.Ordinal));
        }

        private static MethodDeclarationSyntax FindMethod(IEnumerable<CompilationUnitSyntax> roots, string name, int? paramCount = null)
        {
            var matches = roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => m.Identifier.ValueText == name
                            && (!paramCount.HasValue || m.ParameterList.Parameters.Count == paramCount.Value))
                .ToList();
            Assert.True(matches.Count == 1, $"Expected 1 method {name}(params={paramCount}), found {matches.Count}");
            return matches[0];
        }

        private static CompilationUnitSyntax ParseSingle(string relativePath)
        {
            var full = Path.Combine(TestRepoRootLocator.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            return CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetCompilationUnitRoot();
        }

        private static List<CompilationUnitSyntax> ParseMany(params string[] relativePaths)
            => relativePaths.Select(ParseSingle).ToList();

        private static IReadOnlyList<CompilationUnitSyntax> ParseWithPartialsAcrossProfiles(string primaryRelativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var primaryFull = RoslynNegativeContractAssert.ResolveRepositoryFile(primaryRelativePath);
            var files = new List<string> { primaryRelativePath };
            var dir = Path.GetDirectoryName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            if (!string.IsNullOrEmpty(dir))
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                        files.Add(rel);
                }

                var parentDir = string.Equals(Path.GetFileName(dir), stem, StringComparison.Ordinal)
                    ? Path.GetDirectoryName(dir)
                    : null;
                if (!string.IsNullOrEmpty(parentDir))
                {
                    foreach (var sibling in Directory.GetFiles(parentDir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                                 .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/');
                        if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                            files.Add(rel);
                    }
                }

                var decomposedDir = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposedDir))
                {
                    foreach (var part in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                                 .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(repoRoot, part).Replace('\\', '/');
                        if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                            files.Add(rel);
                    }
                }
            }

            var roots = new List<CompilationUnitSyntax>();
            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            return roots;
        }

    }
}
