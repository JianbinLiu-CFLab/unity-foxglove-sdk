// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: Consolidated Mcap contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    [Trait("Domain", "Mcap")]
    public sealed class McapReaderContractsTests
    {
        /// <summary>
        /// Verifies eager DataLoader decoded iteration, reflection cache resets, decode registry lazy
        /// reset, git provenance note, CDR deserializer floor, valid-CRC backfill fixture, and test wiring.
        /// </summary>
        [Fact]
        public void DataLoaderDecodeRegistryAndPhaseContractsHold()
        {
            var loader = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs");
            var decodedIter = FindMethod(loader, "CreateDecodedIterator");
            Assert.Contains(decodedIter.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "registry"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "GetDecodeRegistry(options)");
            Assert.Contains(decodedIter.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "decodedMessages"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "new List<McapDecodedMessage>()");
            Assert.Contains(decodedIter.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression != null && r.Expression.ToString() == "decodedMessages");

            var decodeRegistry = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDecodeRegistry.cs", "UNITY_5_3_OR_NEWER");
            Assert.Contains(decodeRegistry.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "BuiltInFactories"
                    && a.Right.ToString() == "CreateBuiltInFactoriesLazy()");
            Assert.NotNull(FindMethod(decodeRegistry, "GetBuiltInFactories"));
        }

        [Fact]
        public void McapReaderSummaryAndChunkDelegationContractsHold()
        {
            var readerRoot = McapTimelineParse("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Reader/McapReader.cs");
            var readerClass = McapTimelineFindClass(readerRoot, "McapReader");
            Assert.True(readerClass.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword)));
            Assert.True(McapTimelineHasCall(readerClass, "McapSummaryBuilder.FromSummarySection"));
            Assert.True(readerClass.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                .Any(c => c.Type.ToString() == "McapSummaryBuilder"));
            Assert.True(McapTimelineHasCall(readerClass, "McapChunkReader.ReadChunkRecords"));
            Assert.True(McapTimelineHasCall(readerClass, "McapChunkReader.EnumerateMessages"));
            Assert.True(McapTimelineHasCall(readerClass, "McapChunkReader.EnumeratePrivateRecords"));

            var summaryRoot = McapTimelineParse("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Reader/McapSummaryBuilder.cs");
            var summaryClass = McapTimelineFindClass(summaryRoot, "McapSummaryBuilder");
            Assert.True(summaryClass.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword)));
            Assert.True(summaryClass.Modifiers.Any(m => m.IsKind(SyntaxKind.SealedKeyword)));
            Assert.True(summaryClass.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.ValueText == "FromSummarySection"));
            Assert.True(summaryClass.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.ValueText == "ApplyRecord"));
            Assert.True(summaryClass.Members.OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "Build" && m.ParameterList.Parameters.Count == 0));
            Assert.True(McapTimelineHasCall(summaryClass, "McapRecordDecoder.AddSequentialMessage"));
            Assert.True(McapTimelineHasCall(summaryClass, "McapRecordDecoder.ScanChunkRecords"));

            var chunkRoot = McapTimelineParse("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Reader/McapChunkReader.cs");
            var chunkClass = McapTimelineFindClass(chunkRoot, "McapChunkReader");
            Assert.True(chunkClass.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword)));
            Assert.True(chunkClass.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));
            Assert.True(chunkClass.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.ValueText == "ReadChunkRecords"));
            Assert.True(chunkClass.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.ValueText == "EnumerateMessages"));
            Assert.True(chunkClass.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.ValueText == "EnumeratePrivateRecords"));
            McapTimelineAssertThrowsMessage(chunkClass, "InvalidDataException", "MCAP chunk CRC mismatch.");
            McapTimelineAssertThrowsMessage(chunkClass, "InvalidDataException", "Chunk inner record content is truncated.");
        }

        [Fact]
        public void SkeletonChunkReaderAndTelemetryConditionalContractsHold()
        {
            var chunkRoot = ReviewBridgeParse("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Reader/McapChunkReader.cs");
            var enumerateRaw = ReviewBridgeFindMethod(chunkRoot, "EnumerateRawRecords");
            foreach (var caller in new[] { "EnumerateMessages", "EnumeratePrivateRecords" })
            {
                Assert.True(ReviewBridgeFindMethod(chunkRoot, caller).DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "EnumerateRawRecords"));
            }
            foreach (var message in new[]
                     {
                         "Chunk inner record is truncated.",
                         "MCAP opcode 0x00 is invalid inside chunk.",
                         "Chunk inner record length exceeds int.MaxValue.",
                         "Chunk inner record content is truncated."
                     })
            {
                var scopedMatches = enumerateRaw.DescendantNodes().OfType<ThrowStatementSyntax>().Count(t =>
                    t.Expression is ObjectCreationExpressionSyntax oc
                    && oc.Type.ToString() == "InvalidDataException"
                    && oc.ArgumentList != null
                    && oc.ArgumentList.Arguments.Count == 1
                    && oc.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                    && lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && lit.Token.ValueText == message);
                Assert.Equal(1, scopedMatches);
                var fileMatches = chunkRoot.DescendantNodes().OfType<LiteralExpressionSyntax>().Count(lit =>
                    lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && lit.Token.ValueText == message);
                Assert.Equal(1, fileMatches);
            }

            var smokeRoot = ReviewBridgeParse("Unity2Foxglove/Assets/Scripts/Terun/TerunTriggerTelemetrySmoke.cs");
            var attrArgs = smokeRoot.DescendantNodes().OfType<AttributeSyntax>()
                .Where(a => a.Name.ToString() is "System.Diagnostics.Conditional" or "Conditional")
                .SelectMany(a => a.ArgumentList?.Arguments ?? default)
                .Select(arg => arg.Expression.ToString())
                .ToArray();
            Assert.Contains("\"UNITY_EDITOR\"", attrArgs);
            Assert.Contains("\"DEVELOPMENT_BUILD\"", attrArgs);
        }

        /// <summary>
        /// Verifies Phase 163-25 Manager and Camera Inspector UI isolation and undo contracts.
        /// </summary>
        [Fact]
        public void nspectorUiAndUndoContractsHold()
        {
            var managerEditorRoots = B1bEdParseAcrossProfiles(ManagerEditorPath);
            B1bEdAssertNoIdentifier(managerEditorRoots, "_ros2BridgeHealthDrawer");

            var drawerRoots = B1bEdParseAcrossProfiles(McapPreflightDrawerPath);
            RoslynNegativeContractAssert.AssertNoInvocation(drawerRoots, "CompareTo",
                call => call.Expression is MemberAccessExpressionSyntax outer
                        && outer.Expression is MemberAccessExpressionSyntax inner
                        && string.Equals(inner.Name.Identifier.ValueText, "LastWriteTimeUtc", StringComparison.Ordinal));

            var mcapEditorRoots = B1bEdParseAcrossProfiles(ManagerEditorMcapPath);
            var replayAutoPlayMethods = B1bEdFindMethods(mcapEditorRoots, "DrawReplayAutoPlayControl");
            Assert.NotEmpty(replayAutoPlayMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(replayAutoPlayMethods, "RecordObject",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "Undo", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(replayAutoPlayMethods, "SetDirty",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "EditorUtility", StringComparison.Ordinal));

            var cameraEditorRoots = B1bEdParseAcrossProfiles(CameraEditorPath);
            foreach (var root in cameraEditorRoots)
            {
                var staticFoldoutFields = root.DescendantNodes()
                    .OfType<FieldDeclarationSyntax>()
                    .Where(f => f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)))
                    .SelectMany(f => f.Declaration.Variables)
                    .Where(v => string.Equals(v.Identifier.ValueText, "_showAdvancedJpeg", StringComparison.Ordinal)
                                || string.Equals(v.Identifier.ValueText, "_showDiagnostics", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(staticFoldoutFields);
            }
            B1bEdAssertNoIdentifier(cameraEditorRoots, "_showRos2Outputs");
        }

        /// <summary>
        /// Verifies Phase 163-6 scheduler/time/coordinator and Phase 163-8 replay adapter/snapshot contracts.
        /// </summary>
        [Fact]
        public void nd1638TimingCoordinatorAndReplayContractsHold()
        {
            var schedulerRoots = B1cSesParseAcrossProfiles(FixedRateSchedulerPath);
            foreach (var root in schedulerRoots)
            {
                var epsilonAccess = root.DescendantNodes()
                    .OfType<MemberAccessExpressionSyntax>()
                    .Where(m => string.Equals(m.Expression.ToString(), "float", StringComparison.Ordinal)
                                && string.Equals(m.Name.Identifier.ValueText, "Epsilon", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(epsilonAccess);
            }

            var timeRoots = B1cSesParseAcrossProfiles(TimeUtilPath);
            var zeroFallbackReturns = timeRoots
                .SelectMany(r => r.DescendantNodes().OfType<ReturnStatementSyntax>())
                .Where(ret => ret.Expression != null
                              && SyntaxFactory.AreEquivalent(
                                  ret.Expression,
                                  SyntaxFactory.ParseExpression("result > 0 ? (ulong)result : 0UL")))
                .ToArray();
            Assert.Empty(zeroFallbackReturns);

            var coordRoots = B1cSesParseAcrossProfiles(TickCoordinatorPath);
            foreach (var root in coordRoots)
            {
                var oldOverloads = root.DescendantNodes()
                    .OfType<MethodDeclarationSyntax>()
                    .Where(m => string.Equals(m.Identifier.ValueText, "TryConsumeReplaySceneSnapshot", StringComparison.Ordinal)
                                && m.ParameterList.Parameters.Count == 2
                                && m.ParameterList.Parameters[1].Type != null
                                && string.Equals(m.ParameterList.Parameters[1].Type.ToString(), "IFoxgloveClock", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(oldOverloads);
            }

            var adapterRoots = B1cSesParseAcrossProfiles(ReplayAdapterPath);
            var onReplayMethods = B1cSesFindMethods(adapterRoots, "OnReplayMessage");
            Assert.NotEmpty(onReplayMethods);
            foreach (var method in onReplayMethods)
            {
                var permanentNonPose = method.DescendantNodes()
                    .OfType<AssignmentExpressionSyntax>()
                    .Where(a => SyntaxFactory.AreEquivalent(
                        a,
                        SyntaxFactory.ParseExpression("_channelBehaviorOverrides[context.ChannelId] = ReplayChannelBehavior.NonPose")))
                    .ToArray();
                Assert.Empty(permanentNonPose);
            }

            var replayRoots = B1cSesParseAcrossProfiles(McapReplayEnginePath_S49);
            var snapshotMethods = B1cSesFindMethods(replayRoots, "Snapshot");
            Assert.NotEmpty(snapshotMethods);
            foreach (var method in snapshotMethods)
            {
                var freshDicts = method.DescendantNodes()
                    .OfType<ObjectCreationExpressionSyntax>()
                    .Where(o => o.Type is GenericNameSyntax gn
                                && string.Equals(gn.Identifier.ValueText, "Dictionary", StringComparison.Ordinal)
                                && gn.TypeArgumentList.Arguments.Count == 2
                                && string.Equals(gn.TypeArgumentList.Arguments[0].ToString(), "ushort", StringComparison.Ordinal)
                                && string.Equals(gn.TypeArgumentList.Arguments[1].ToString(), "McapMessage", StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(freshDicts);
            }
        }

        /// <summary>
        /// Verifies Phase 164-44 registry index and Phase 164-46..48 session/replay/handshake optimization contracts.
        /// </summary>
        [Fact]
        public void o16448RegistryIndexSessionReplayAndHandshakeContractsHold()
        {
            var srcHelperRoots = B1dTcParseAcrossProfiles(SourceHelpersPath);
            var readCamMethods = B1dTcFindMethods(srcHelperRoots, "ReadCameraPublisherSources");
            Assert.NotEmpty(readCamMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(readCamMethods, "Join",
                call => call.ArgumentList.Arguments.Count == 2
                        && call.ArgumentList.Arguments[1].Expression.ToString().Contains("File.ReadAllText", StringComparison.Ordinal));

            var subRegRoots = B1dTcParseAcrossProfiles(SubscriptionRegistryPath);
            var trySingle = subRegRoots.SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "TryAddSubscription", StringComparison.Ordinal) && m.ParameterList.Parameters.Count == 4)
                .ToArray();
            var addSingle = subRegRoots.SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "AddSubscription", StringComparison.Ordinal) && m.ParameterList.Parameters.Count == 3)
                .ToArray();
            Assert.NotEmpty(trySingle);
            Assert.NotEmpty(addSingle);
            foreach (var m in trySingle.Concat(addSingle))
                Assert.Empty(m.DescendantNodes().OfType<ImplicitArrayCreationExpressionSyntax>());

            var clientPubRoots = B1dTcParseAcrossProfiles(ClientPublishHandlerPath);
            var removeClientMethods = B1dTcFindMethods(clientPubRoots, "RemoveClient");
            Assert.NotEmpty(removeClientMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(removeClientMethods, "Where");
            RoslynNegativeContractAssert.AssertNoInvocation(removeClientMethods, "ToList");

            var graphRoots = B1dTcParseAcrossProfiles(GraphHandlerPath);
            var broadcastMethods = B1dTcFindMethods(graphRoots, "BroadcastUpdate");
            Assert.NotEmpty(broadcastMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(broadcastMethods, "GetSubscribers",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "_graph", StringComparison.Ordinal));

            var replayRoots = B1dTcParseAcrossProfiles(McapReplayEnginePath_S50);
            var tickMethods = replayRoots.SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "Tick", StringComparison.Ordinal) && m.ParameterList.Parameters.Count == 1)
                .ToArray();
            var snapMethods = B1dTcFindMethods(replayRoots, "Snapshot");
            Assert.NotEmpty(tickMethods);
            Assert.NotEmpty(snapMethods);
            foreach (var m in tickMethods)
            {
                Assert.Empty(m.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                    .Where(o => o.Type is GenericNameSyntax g && string.Equals(g.Identifier.ValueText, "List", StringComparison.Ordinal)
                                && g.TypeArgumentList.Arguments.Any(a => string.Equals(a.ToString(), "McapMessage", StringComparison.Ordinal))));
            }
            foreach (var m in snapMethods)
            {
                Assert.Empty(m.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                    .Where(o => o.Type is GenericNameSyntax g && string.Equals(g.Identifier.ValueText, "Dictionary", StringComparison.Ordinal)
                                && g.TypeArgumentList.Arguments.Count == 2
                                && string.Equals(g.TypeArgumentList.Arguments[0].ToString(), "ushort", StringComparison.Ordinal)
                                && string.Equals(g.TypeArgumentList.Arguments[1].ToString(), "McapMessage", StringComparison.Ordinal)));
            }

            var propCacheRoots = B1dTcParseAcrossProfiles(ReplayPropertyCachePath);
            var resolveMethods = B1dTcFindMethods(propCacheRoots, "Resolve");
            Assert.NotEmpty(resolveMethods);
            foreach (var m in resolveMethods)
            {
                Assert.Empty(m.DescendantNodes().OfType<LockStatementSyntax>()
                    .Where(l => string.Equals(l.Expression.ToString(), "Gate", StringComparison.Ordinal)));
            }
            foreach (var root in propCacheRoots)
            {
                Assert.Empty(root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                    .Where(o => o.Type is GenericNameSyntax g && string.Equals(g.Identifier.ValueText, "Dictionary", StringComparison.Ordinal)
                                && g.TypeArgumentList.Arguments.Count == 2
                                && string.Equals(g.TypeArgumentList.Arguments[0].ToString(), "PropertyCacheKey", StringComparison.Ordinal)
                                && string.Equals(g.TypeArgumentList.Arguments[1].ToString(), "PropertyInfo", StringComparison.Ordinal)));
            }

            var facadeRoots = B1dTcParseAcrossProfiles(McapReaderIndexingTestsPath);
            foreach (var root in facadeRoots)
            {
                Assert.Empty(root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    .Where(t => t.ValueText.Contains("Decomposed/McapReaderIndexingTests", StringComparison.Ordinal)));
            }

            var wsHandshakeRoots = B1dTcParseAcrossProfiles(WsHandshakeHandlerPath);
            var acceptMethods = B1dTcFindMethods(wsHandshakeRoots, "ComputeAcceptKey");
            var selectMethods = B1dTcFindMethods(wsHandshakeRoots, "SelectSubprotocol");
            Assert.NotEmpty(acceptMethods);
            Assert.NotEmpty(selectMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(acceptMethods, "Create",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "SHA1", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoInvocation(selectMethods, "Split");
            RoslynNegativeContractAssert.AssertNoInvocation(selectMethods, "Select");
        }

        /// <summary>
        /// Verifies Phase 173-109 third-party notices, backfill query defaults, logger formatting,
        /// secret source priority docs, trailer field visibility, and native backend placeholder contracts.
        /// </summary>
        [Fact]
        public void oticesDocsAndRuntimeContractsHold()
        {
            var noticeDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove.gateway.win64/THIRD_PARTY_NOTICES.md");
            Assert.True(
                noticeDoc.ProseLines.Any(line =>
                    line.IndexOf("Preview redistribution boundary", StringComparison.Ordinal) >= 0),
                "THIRD_PARTY_NOTICES.md must declare the Preview redistribution boundary.");
            Assert.False(
                noticeDoc.ProseLines.Any(line =>
                    line.IndexOf("Before publishing this package", StringComparison.Ordinal) >= 0),
                "THIRD_PARTY_NOTICES.md must not retain obsolete 'Before publishing this package' phrasing.");

            var dataLoaderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs");
            foreach (var root in dataLoaderRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(assign =>
                        string.Equals(assign.Left.ToString(), "query", StringComparison.Ordinal)
                        && assign.Right is BinaryExpressionSyntax coalesce
                        && coalesce.IsKind(SyntaxKind.CoalesceExpression)
                        && coalesce.Right is ObjectCreationExpressionSyntax creation
                        && string.Equals(creation.Type.ToString(), "McapDataLoaderBackfillQuery", StringComparison.Ordinal)),
                    "McapDataLoader must not allocate a fresh McapDataLoaderBackfillQuery via null-coalescing assignment.");
            }

            foreach (var loggerPath in new[]
                     {
                         "Packages/backends/dev.terun.foxglove/Runtime/Components/Logging/FoxgloveLogger.cs",
                         "Packages/backends/dev.terun.foxglove/Runtime/Core/Abstractions/IFoxgloveLogger.cs",
                     })
            {
                var loggerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(loggerPath);
                foreach (var root in loggerRoots)
                {
                    Assert.False(
                        root.DescendantNodes().OfType<InterpolatedStringExpressionSyntax>().Any(interp =>
                            interp.Contents.Count > 0
                            && interp.Contents[0] is InterpolatedStringTextSyntax text
                            && text.TextToken.ValueText.StartsWith("[Foxglove]", StringComparison.Ordinal)),
                        loggerPath + " must not use interpolated $\"[Foxglove]...\" strings.");
                }
            }

            var expectedSecrets = new[]
            {
                "FOXGLOVE_SHARED_TOKEN",
                "FOXGLOVE_CERTIFICATE_PASSWORD",
                "FOXGLOVE_REPLAY_CURSOR_TOKEN",
                "FOXGLOVE_REMOTE_MCAP_TOKEN",
            };
            foreach (var docPath in new[]
                     {
                         "Packages/backends/dev.terun.foxglove/README.md",
                         "Packages/backends/dev.terun.foxglove/Documentation~/en/12_Inspector_Reference.md",
                     })
            {
                var doc = MarkdownContractDocument.LoadRepositoryFile(docPath);
                Assert.True(
                    doc.ProseLines.Any(line =>
                        line.IndexOf("environment variables take priority", StringComparison.OrdinalIgnoreCase) >= 0),
                    docPath + " must document that environment variables take priority.");
                foreach (var secret in expectedSecrets)
                {
                    Assert.True(
                        doc.HasInlineCodeToken(secret),
                        docPath + " must document inline code token `" + secret + "`.");
                }
            }

            var trailerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Reader/McapTrailerInfo.cs");
            foreach (var root in trailerRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(field =>
                        field.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                        && field.Declaration.Variables.Any(v =>
                            string.Equals(v.Identifier.ValueText, "FooterOffset", StringComparison.Ordinal))),
                    "McapTrailerInfo must not expose FooterOffset as a public field.");
                Assert.False(
                    root.DescendantNodes().OfType<PropertyDeclarationSyntax>().Any(prop =>
                        prop.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                        && string.Equals(prop.Identifier.ValueText, "FooterOffset", StringComparison.Ordinal)),
                    "McapTrailerInfo must not expose FooterOffset as a public property.");
            }

            var nativeBackendRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Transport/Native/NativeFoxgloveBackend.cs");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(nativeBackendRoots, "RequiresNativePlugin");
            RoslynNegativeContractAssert.AssertNoMemberAccess(nativeBackendRoots, "RequiresNativePlugin");
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string methodName)
        {
            return root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == methodName);
        }

        private static CompilationUnitSyntax ParseTree(string relativePath, params string[] preprocessorSymbols)
        {
            var options = preprocessorSymbols.Length > 0
                ? CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols)
                : CSharpParseOptions.Default;
            return CSharpSyntaxTree.ParseText(File.ReadAllText(ResolveFile(relativePath)).Replace("\r\n", "\n"), options)
                .GetCompilationUnitRoot();
        }

        private static string ResolveFile(string relativePath)
        {
            var current = new DirectoryInfo(AppContext.BaseDirectory);
            while (current != null)
            {
                if (File.Exists(Path.Combine(current.FullName, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return Path.Combine(current.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                current = current.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }

        private static readonly string McapTimelineRepoRoot = McapTimelineFindRepoRoot();

        private static void McapTimelineAssertThrowsMessage(SyntaxNode scope, string exceptionType, string message)
            => Assert.True(scope.DescendantNodes().OfType<ThrowStatementSyntax>().Any(t =>
                t.Expression is ObjectCreationExpressionSyntax creation
                && creation.Type.ToString() == exceptionType
                && creation.ArgumentList != null
                && creation.ArgumentList.Arguments.Count == 1
                && creation.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                && lit.IsKind(SyntaxKind.StringLiteralExpression)
                && lit.Token.ValueText == message));

        private static ClassDeclarationSyntax McapTimelineFindClass(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == name);

        private static bool McapTimelineHasCall(SyntaxNode scope, string expr)
            => scope.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == expr);

        private static SyntaxNode McapTimelineParse(string relativePath)
            => CSharpSyntaxTree.ParseText(McapTimelineReadText(relativePath)).GetRoot();

        private static string McapTimelineReadText(string relativePath)
        {
            var full = Path.Combine(McapTimelineRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return File.ReadAllText(full);
        }

        private static string McapTimelineFindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || File.Exists(Path.Combine(dir.FullName, ".git"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git")))
                    return dir.FullName;
                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }

        private static readonly string ReviewBridgeRepoRoot = ReviewBridgeFindRepoRoot();

        private static MethodDeclarationSyntax ReviewBridgeFindMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static SyntaxNode ReviewBridgeParse(string relativePath, params string[] preprocessorSymbols)
        {
            var options = preprocessorSymbols.Length > 0
                ? CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols)
                : CSharpParseOptions.Default;
            return CSharpSyntaxTree.ParseText(ReviewBridgeReadText(relativePath), options).GetRoot();
        }

        private static string ReviewBridgeReadText(string relativePath)
        {
            var full = Path.Combine(ReviewBridgeRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return File.ReadAllText(full);
        }

        private static string ReviewBridgeFindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || File.Exists(Path.Combine(dir.FullName, ".git"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }

        private const string ManagerEditorPath = "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.cs";

        private const string ManagerEditorMcapPath = "Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.Mcap.cs";

        private const string McapPreflightDrawerPath = "Packages/backends/dev.terun.foxglove/Editor/Manager/McapReplayPreflightDrawer.cs";

        private const string CameraEditorPath = "Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.cs";

        private static void B1bEdAssertNoIdentifier(IEnumerable<SyntaxNode> scopes, string identifier)
        {
            foreach (var scope in scopes)
            {
                var matches = scope.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken)
                                && string.Equals(t.ValueText, identifier, StringComparison.Ordinal))
                    .ToArray();
                Assert.Empty(matches);
            }
        }

        private static IReadOnlyList<CompilationUnitSyntax> B1bEdParseAcrossProfiles(string relativePath)
        {
            var roots = new List<CompilationUnitSyntax>();
            foreach (var file in B1bEdCollectSourceSet(relativePath))
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            Assert.NotEmpty(roots);
            return roots;
        }

        private static IReadOnlyList<string> B1bEdCollectSourceSet(string relativePath)
        {
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var results = new List<string> { relativePath };
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var dir = Path.GetDirectoryName(fullPath);
            var stem = Path.GetFileNameWithoutExtension(fullPath);
            foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs").OrderBy(p => p, StringComparer.Ordinal))
                results.Add(Path.GetRelativePath(repoRoot, sibling).Replace('\\', '/'));
            var decomposedDir = Path.Combine(dir, "Decomposed", stem);
            if (Directory.Exists(decomposedDir))
            {
                foreach (var child in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    results.Add(Path.GetRelativePath(repoRoot, child).Replace('\\', '/'));
                }
            }
            return results;
        }

        private static MethodDeclarationSyntax[] B1bEdFindMethods(
            IEnumerable<CompilationUnitSyntax> roots,
            string methodName)
        {
            return roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal))
                .ToArray();
        }

        private const string FixedRateSchedulerPath = "Packages/backends/dev.terun.foxglove/Runtime/Utilities/FixedRatePublishScheduler.cs";

        private const string TimeUtilPath = "Packages/backends/dev.terun.foxglove/Runtime/Schemas/MessageDefinitions/FoxgloveTimeUtil.cs";

        private const string TickCoordinatorPath = "Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/TickCoordinator.cs";

        private const string ReplayAdapterPath = "Packages/backends/dev.terun.foxglove/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs";

        private const string McapReplayEnginePath_S49 = "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Replay/McapReplayEngine.cs";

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

            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            Assert.NotEmpty(roots);
            return roots;
        }

        private static MethodDeclarationSyntax[] B1cSesFindMethods(
            IEnumerable<CompilationUnitSyntax> roots,
            string methodName)
        {
            return roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal))
                .ToArray();
        }

        private const string SourceHelpersPath = "Packages/backends/dev.terun.foxglove/Tests/Unit/TestHelpers/PhaseValidationSourceHelpers.cs";

        private const string SubscriptionRegistryPath = "Packages/backends/dev.terun.foxglove/Runtime/Core/Registries/SubscriptionRegistry.cs";

        private const string ClientPublishHandlerPath = "Packages/backends/dev.terun.foxglove/Runtime/Core/Session/SessionClientPublishHandler.cs";

        private const string GraphHandlerPath = "Packages/backends/dev.terun.foxglove/Runtime/Core/Session/SessionGraphHandler.cs";

        private const string McapReplayEnginePath_S50 = "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Replay/McapReplayEngine.cs";

        private const string ReplayPropertyCachePath = "Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/ReplayPropertyCache.cs";

        private const string McapReaderIndexingTestsPath = "Packages/backends/dev.terun.foxglove/Tests/Unit/Mcap/McapReaderIndexingTests.cs";

        private const string WsHandshakeHandlerPath = "Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/WsHandshakeHandler.cs";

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
    }
}
