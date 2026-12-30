// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST and TypeScript token-stream structural contracts covering replay cursor endpoint/extension caching, MCAP DataLoader and R2FU scan caching, session protocol routing, and publish rate policy.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class CursorDataLoaderAndRateStructuralContractTests
    {
        [Fact]
        public void Phase164_38CursorEndpointPoolingCorsAndExtensionTokenContracts()
        {
            var endpointRoot = ParseCursorWaveCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            var endpointClass = Assert.Single(endpointRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "UnityReplayCursorEndpoint");
            var endpointFields = endpointClass.Members.OfType<FieldDeclarationSyntax>().ToArray();
            AssertExactFieldModifiers(endpointFields, "DuplicateCursorResponseBytes", "byte[]", isPrivate: true, isStatic: true, isReadOnly: true);
            AssertExactFieldModifiers(endpointFields, "AcceptedCursorResponseBytes", "byte[]", isPrivate: true, isStatic: true, isReadOnly: true);

            var readBody = Assert.Single(endpointClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ReadBody");
            Assert.Contains(readBody.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "maxBodyBytes" && v.Initializer?.Value.ToString() == "generation.Options.MaxBodyBytes");
            var rentedBuffer = Assert.Single(
                readBody.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Initializer?.Value is InvocationExpressionSyntax inv
                     && inv.Expression.ToString() == "ArrayPool<byte>.Shared.Rent"
                     && inv.ArgumentList.Arguments.Count == 1
                     && inv.ArgumentList.Arguments[0].ToString() == "maxBodyBytes + 1");
            Assert.Contains(readBody.DescendantNodes().OfType<FinallyClauseSyntax>(),
                fin => fin.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(i => i.Expression.ToString() == "ArrayPool<byte>.Shared.Return"
                              && i.ArgumentList.Arguments.Count >= 1
                              && i.ArgumentList.Arguments.Count <= 2
                              && (i.ArgumentList.Arguments[0].NameColon == null
                                  || i.ArgumentList.Arguments[0].NameColon.Name.Identifier.ValueText == "array")
                              && i.ArgumentList.Arguments[0].Expression is IdentifierNameSyntax argId
                              && argId.Identifier.ValueText == rentedBuffer.Identifier.ValueText));

            var handleMethod = Assert.Single(endpointClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Handle");
            Assert.Contains(handleMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TryWrite"
                     && i.ArgumentList.Arguments.Count == 4
                     && i.ArgumentList.Arguments[1].ToString() == "409"
                     && i.ArgumentList.Arguments[2].ToString() == "DuplicateCursorResponseBytes");
            Assert.Contains(handleMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TryWrite"
                     && i.ArgumentList.Arguments.Count == 4
                     && i.ArgumentList.Arguments[1].ToString() == "202"
                     && i.ArgumentList.Arguments[2].ToString() == "AcceptedCursorResponseBytes");

            var corsMethod = Assert.Single(endpointClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "IsCorsOriginAllowed");
            Assert.Contains(corsMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TryGetOriginBounds" && i.ArgumentList.Arguments.Count == 3);
            Assert.Contains(corsMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "string.Compare"
                     && i.ArgumentList.Arguments.Count == 6
                     && i.ArgumentList.Arguments[5].ToString() == "StringComparison.OrdinalIgnoreCase");

            var boundsMethod = Assert.Single(endpointClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryGetOriginBounds");
            var whileLoops = boundsMethod.DescendantNodes().OfType<WhileStatementSyntax>().ToArray();
            Assert.Contains(whileLoops, w => w.Condition.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(i => i.Expression.ToString() == "char.IsWhiteSpace"));
            Assert.Contains(whileLoops, w => w.Condition.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(b => b.IsKind(SyntaxKind.EqualsExpression) && b.Right is LiteralExpressionSyntax lit && lit.Token.ValueText == "/"));

            var helpersTokens = TokenizeTypeScriptFile("Tools/foxglove-extensions/unity-cursor-bridge/src/helpers.ts");
            Assert.True(ContainsTokenSequence(helpersTokens, "const", "NO_TOKEN_HEADERS", ":"), "helpers.ts must define NO_TOKEN_HEADERS.");
            var sendCursorTokens = ExtractTsFunctionTokens(helpersTokens, "sendCursor");
            Assert.True(ContainsTokenSequence(sendCursorTokens, ":", "NO_TOKEN_HEADERS"), "sendCursor must reuse NO_TOKEN_HEADERS.");
            var followTokens = ExtractTsFunctionTokens(helpersTokens, "buildFollowPayload");
            Assert.True(ContainsTokenSequence(followTokens, "startTime", ","), "buildFollowPayload must return startTime shorthand.");
            Assert.True(ContainsTokenSequence(followTokens, "endTime", ","), "buildFollowPayload must return endTime shorthand.");
            Assert.False(ContainsTokenSequence(followTokens, "...", "startTime"), "buildFollowPayload must not spread startTime.");
            Assert.False(ContainsTokenSequence(followTokens, "...", "endTime"), "buildFollowPayload must not spread endTime.");

            var panelTokens = TokenizeTypeScriptFile("Tools/foxglove-extensions/unity-cursor-bridge/src/panel.ts");
            Assert.True(ContainsTokenSequence(panelTokens, "let", "minIntervalMs", "=", "1000", "/", "state", ".", "maxHz"), "panel.ts must hoist let minIntervalMs.");
            var maxHzCallbackTokens = ExtractTsListenerCallbackTokens(panelTokens, "panel", ".", "maxHzInput", ".", "addEventListener");
            Assert.True(ContainsTokenSequence(maxHzCallbackTokens, "minIntervalMs", "=", "1000", "/", "state", ".", "maxHz"), "maxHzInput listener must recompute minIntervalMs.");
        }

        [Fact]
        public void Phase164_51DataLoaderAndR2fuSelectionCacheContracts()
        {
            var loaderRoot = ParseCursorWaveCSharp("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs");
            var loaderClass = Assert.Single(loaderRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "McapDataLoader");
            var initialize = Assert.Single(loaderClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Initialize");
            Assert.Contains(initialize.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "BuildChannelAndQueryMaps" && i.ArgumentList.Arguments.Count == 4);

            var builder = Assert.Single(loaderClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "BuildChannelAndQueryMaps");
            var builderLoop = Assert.Single(builder.DescendantNodes().OfType<ForStatementSyntax>());
            Assert.Contains(builderLoop.DescendantNodes().OfType<AssignmentExpressionSyntax>(), a => a.Left.ToString() == "channelMap[channel.Id]" && a.Right.ToString() == "channel");
            Assert.Contains(builderLoop.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "knownChannelIds.Add" && i.ArgumentList.Arguments[0].ToString() == "channel.Id");
            Assert.Contains(builderLoop.DescendantNodes().OfType<AssignmentExpressionSyntax>(), a => a.Left.ToString() == "topicChannelMap[topic]" && a.Right.ToString() == "ids");

            var backfill = Assert.Single(loaderClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "GetBackfill");
            Assert.Contains(backfill.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "EndTimeNs" && a.Right.ToString() == "query?.TimeNs ?? ulong.MaxValue");

            foreach (var spec in new[] { ("CopyUShorts", "List<ushort>"), ("CopyStrings", "List<string>") })
            {
                var copyMethod = Assert.Single(loaderClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == spec.Item1);
                var ternary = Assert.IsType<ConditionalExpressionSyntax>(copyMethod.ExpressionBody?.Expression);
                var orCond = Assert.IsType<BinaryExpressionSyntax>(ternary.Condition);
                Assert.True(orCond.IsKind(SyntaxKind.LogicalOrExpression), spec.Item1 + " must guard both null and empty filters.");
                Assert.True(orCond.Left is BinaryExpressionSyntax leftNull && leftNull.IsKind(SyntaxKind.EqualsExpression) && leftNull.Left.ToString() == "source" && leftNull.Right.IsKind(SyntaxKind.NullLiteralExpression), spec.Item1 + " must check source == null.");
                Assert.True(orCond.Right is BinaryExpressionSyntax rightEmpty && rightEmpty.IsKind(SyntaxKind.EqualsExpression) && rightEmpty.Left.ToString() == "source.Count" && rightEmpty.Right.ToString() == "0", spec.Item1 + " must check source.Count == 0.");
                Assert.True(ternary.WhenTrue.IsKind(SyntaxKind.NullLiteralExpression), spec.Item1 + " must return null for empty filters.");
                var cloneCreate = Assert.IsType<ObjectCreationExpressionSyntax>(ternary.WhenFalse);
                Assert.Equal(spec.Item2, cloneCreate.Type.ToString());
                var cloneArg = Assert.Single(cloneCreate.ArgumentList.Arguments);
                Assert.Equal("source", cloneArg.Expression.ToString());
            }

            var decodedIterator = Assert.Single(loaderClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "CreateDecodedIterator");
            Assert.Contains(decodedIterator.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "GetDecodeRegistry" && i.ArgumentList.Arguments[0].ToString() == "options");
            var tryDecode = Assert.Single(loaderClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryDecodeMessage");
            Assert.Contains(tryDecode.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "GetDecodeRegistry" && i.ArgumentList.Arguments[0].ToString() == "options");

            var r2fuRoot = ParseCursorWaveCSharp("Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeSelection.cs");
            var r2fuFields = r2fuRoot.DescendantNodes().OfType<FieldDeclarationSyntax>().ToArray();
            AssertExactFieldModifiers(r2fuFields, "_cachedCandidatesProjectDirectory", "string", isPrivate: true, isStatic: true, isReadOnly: false);
            AssertExactFieldModifiers(r2fuFields, "_cachedCandidates", "IReadOnlyList<Ros2ForUnityRuntimeDescriptor>", isPrivate: true, isStatic: true, isReadOnly: false);
            AssertExactFieldModifiers(r2fuFields, "_cachedManifestRuntimePackages", "IReadOnlyList<string>", isPrivate: true, isStatic: true, isReadOnly: false);
            AssertExactFieldModifiers(r2fuFields, "ZenohPayloadDiagnostics", "Dictionary<string, string>", isPrivate: true, isStatic: true, isReadOnly: true);

            var discoveryRoot = ParseCursorWaveCSharp("Packages/ros2/dev.terun.ros2.native/Editor/Decomposed/Ros2ForUnityRuntimeSelection/Discovery.cs");
            var readManifest = Assert.Single(discoveryRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "ReadManifestRuntimePackages" && m.Modifiers.Any(SyntaxKind.PublicKeyword) && m.Modifiers.Any(SyntaxKind.StaticKeyword));
            Assert.Contains(readManifest.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "manifestInfo"
                     && v.Initializer?.Value is ObjectCreationExpressionSyntax fi
                     && fi.Type.ToString() == "FileInfo"
                     && fi.ArgumentList?.Arguments[0].ToString() == "manifestPath");
            Assert.Contains(readManifest.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression) && b.Left.ToString() == "_cachedManifestWriteTimeUtc" && b.Right.ToString() == "manifestInfo.LastWriteTimeUtc");
            Assert.Contains(readManifest.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression) && b.Left.ToString() == "_cachedManifestLength" && b.Right.ToString() == "manifestInfo.Length");
            Assert.Contains(readManifest.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ReadManifestDependencies"
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].Expression is InvocationExpressionSyntax readAll
                     && readAll.Expression.ToString() == "File.ReadAllText"
                     && readAll.ArgumentList.Arguments.Count == 1
                     && readAll.ArgumentList.Arguments[0].Expression.ToString() == "manifestPath"
                     && i.ArgumentList.Arguments[1].Expression.ToString() == "manifestPath");

            var zenohDiag = Assert.Single(discoveryRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "GetZenohPayloadDiagnostic");
            Assert.Contains(zenohDiag.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "ZenohPayloadDiagnostics.TryGetValue");
            Assert.Contains(zenohDiag.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "diagnostic"
                     && v.Initializer?.Value is InvocationExpressionSyntax compute
                     && compute.Expression.ToString() == "ComputeZenohPayloadDiagnostic"
                     && compute.ArgumentList.Arguments.Count == 1
                     && compute.ArgumentList.Arguments[0].Expression.ToString() == "packageDirectory");
            Assert.Contains(zenohDiag.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "ZenohPayloadDiagnostics[cacheKey]" && a.Right.ToString() == "diagnostic");
            var invalidateCache = Assert.Single(discoveryRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "InvalidateStatusCache" && m.Modifiers.Any(SyntaxKind.PublicKeyword) && m.Modifiers.Any(SyntaxKind.StaticKeyword));
            Assert.Contains(invalidateCache.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "ZenohPayloadDiagnostics.Clear");
        }

        [Fact]
        public void Phase163_3SessionProtocolRoutingPlaybackSyncAndAssetContainmentContracts()
        {
            var sessionRoot = ParseCursorWaveCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession.cs");
            var sessionFields = sessionRoot.DescendantNodes().OfType<FieldDeclarationSyntax>().ToArray();
            AssertExactFieldModifiers(sessionFields, "_paramSubScratchLock", "object", isPrivate: true, isStatic: false, isReadOnly: true);

            var paramsRoot = ParseCursorWaveCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession.Parameters.cs");
            var getParamSubs = Assert.Single(paramsRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "GetParamSubscribersForChanged");
            var scratchLock = Assert.Single(getParamSubs.DescendantNodes().OfType<LockStatementSyntax>(), l => l.Expression.ToString() == "_paramSubScratchLock");
            Assert.Contains(scratchLock.Statement.DescendantNodes().OfType<FinallyClauseSyntax>(),
                fin => fin.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(i => i.Expression.ToString() == "_paramSubScratch.Clear"));
            Assert.Contains(getParamSubs.DescendantNodes().OfType<ReturnStatementSyntax>(), r => r.Expression?.ToString() == "matchingClients");

            var playbackRoot = ParseCursorWaveCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/SessionPlaybackHandler.cs");
            var traceGuards = playbackRoot.DescendantNodes().OfType<IfStatementSyntax>()
                .Where(ifs => ifs.Condition.ToString() == "FoxgloveReplayTrace.Enabled")
                .ToArray();
            Assert.Contains(traceGuards, ifs => ifs.Statement.DescendantNodes().OfType<InterpolatedStringExpressionSyntax>()
                .Any(s => s.Contents.FirstOrDefault()?.ToString().StartsWith("client=", StringComparison.Ordinal) == true));

            var contextRoot = ParseCursorWaveCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/IRuntimeContext.cs");
            Assert.Contains(contextRoot.DescendantTrivia(),
                t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) && t.ToFullString().Contains("queried from transport threads", StringComparison.Ordinal));

            var runtimeReplayRoot = ParseCursorWaveCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/FoxgloveRuntime.RecordingAndReplay.cs");
            Assert.Contains(runtimeReplayRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "PlaybackEnabled" && p.Modifiers.Any(SyntaxKind.PublicKeyword) && p.ExpressionBody?.Expression.ToString() == "_tickCoordinator.IsPlaybackEnabled(_playbackClock)");
            Assert.Contains(runtimeReplayRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "GetPlaybackStartNs" && m.Modifiers.Any(SyntaxKind.PublicKeyword) && m.ExpressionBody?.Expression.ToString() == "_tickCoordinator.GetPlaybackStartNs(_playbackClock)");
            Assert.Contains(runtimeReplayRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "GetPlaybackEndNs" && m.Modifiers.Any(SyntaxKind.PublicKeyword) && m.ExpressionBody?.Expression.ToString() == "_tickCoordinator.GetPlaybackEndNs(_playbackClock)");

            var coordinatorRoot = ParseCursorWaveCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/TickCoordinator.cs");
            foreach (var methodName in new[] { "IsPlaybackEnabled", "GetPlaybackStartNs", "GetPlaybackEndNs" })
            {
                var method = Assert.Single(coordinatorRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == methodName && m.Modifiers.Any(SyntaxKind.PublicKeyword));
                Assert.Contains(method.DescendantNodes().OfType<LockStatementSyntax>(), l => l.Expression.ToString() == "_playbackControlLock");
            }

            var eventsRoot = ParseCursorWaveCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/Decomposed/FoxgloveSession/FoxgloveSession.TransportEvents.cs");
            Assert.Contains(eventsRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "BinaryEncoding.TryDecodeClientMessageData");
            var connRoot = ParseCursorWaveCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/FoxgloveSession.Connection.cs");
            var handleBin = Assert.Single(connRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "HandleClientBinaryPublish");
            Assert.Equal("_clientPublish.RouteBinary(clientId, channelId, payload)", handleBin.ExpressionBody?.Expression.ToString());
            var pubHandlerRoot = ParseCursorWaveCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Session/SessionClientPublishHandler.cs");
            var routeBin = Assert.Single(pubHandlerRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "RouteBinary");
            Assert.True(routeBin.Modifiers.Any(SyntaxKind.PublicKeyword));
            Assert.Equal("void", routeBin.ReturnType.ToString());
            Assert.Equal(3, routeBin.ParameterList.Parameters.Count);

            var assetRoot = ParseCursorWaveCSharp("Packages/backends/dev.terun.foxglove/Runtime/Core/Assets/FoxgloveAssetRegistry.cs");
            var tryResolve = Assert.Single(assetRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryResolve" && m.ParameterList.Parameters.Count == 5);
            Assert.Contains(tryResolve.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "resolved"
                     && v.Initializer?.Value is InvocationExpressionSyntax inv
                     && inv.Expression.ToString() == "Path.GetFullPath"
                     && inv.ArgumentList.Arguments[0].ToString() == "Path.Combine(bestRoot.LocalRoot, relative)");
            Assert.Contains(tryResolve.DescendantNodes().OfType<IfStatementSyntax>(),
                ifs => ifs.Condition is BinaryExpressionSyntax b
                       && b.IsKind(SyntaxKind.LogicalAndExpression)
                       && b.Left is PrefixUnaryExpressionSyntax neg
                       && neg.IsKind(SyntaxKind.LogicalNotExpression)
                       && neg.Operand.ToString() == "resolved.StartsWith(rootPrefix, comparison)");
            Assert.Contains(tryResolve.DescendantNodes().OfType<InterpolatedStringExpressionSyntax>(),
                s => s.Contents.FirstOrDefault()?.ToString().StartsWith("Path traversal denied", StringComparison.Ordinal) == true);

            var statusRoot = ParseCursorWaveCSharp("Packages/backends/dev.terun.foxglove/Runtime/Protocol/Messages/StatusMessages.cs");
            var statusClass = Assert.Single(statusRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "StatusMessage");
            var shouldSerialize = Assert.Single(statusClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ShouldSerializeId");
            Assert.True(shouldSerialize.Modifiers.Any(SyntaxKind.PublicKeyword));
            Assert.Equal("bool", shouldSerialize.ReturnType.ToString());
            Assert.Equal("Id != null && Id.Length > 0", shouldSerialize.ExpressionBody?.Expression.ToString());
        }

        [Fact]
        public void Phase71DefaultPublishRatePolicyAndInspectorContracts()
        {
            var managerRoot = ParseCursorWaveCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.cs");
            var managerFields = managerRoot.DescendantNodes().OfType<FieldDeclarationSyntax>().ToArray();
            var defaultRateField = AssertExactFieldModifiers(managerFields, "_defaultPublishRateHz", "float", isPrivate: true, isStatic: false, isReadOnly: false);
            Assert.Equal("10f", defaultRateField.Initializer?.Value.ToString());
            Assert.Contains(managerRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "DefaultPublishRateHz" && p.Modifiers.Any(SyntaxKind.PublicKeyword) && p.ExpressionBody?.Expression.ToString() == "_defaultPublishRateHz");

            var managerEdRoot = ParseCursorWaveCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.PublishData.cs");
            var drawPublishData = Assert.Single(managerEdRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "DrawPublishDataSection");
            Assert.Contains(drawPublishData.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                lit => lit.IsKind(SyntaxKind.StringLiteralExpression) && lit.Token.ValueText == "_defaultPublishRateHz");

            var rateRoot = ParseCursorWaveCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherRate.cs");
            var rateEnum = Assert.Single(rateRoot.DescendantNodes().OfType<EnumDeclarationSyntax>(), e => e.Identifier.ValueText == "PublisherRateSource");
            Assert.True(rateEnum.Modifiers.Any(SyntaxKind.PublicKeyword));
            var enumNames = rateEnum.Members.Select(m => m.Identifier.ValueText).ToArray();
            Assert.Contains("UseManagerDefault", enumNames);
            Assert.Contains("OverrideLocal", enumNames);
            var policyClass = Assert.Single(rateRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "PublisherRatePolicy");
            Assert.True(policyClass.Modifiers.Any(SyntaxKind.PublicKeyword) && policyClass.Modifiers.Any(SyntaxKind.StaticKeyword));
            Assert.Contains(policyClass.Members.OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "Resolve" && m.Modifiers.Any(SyntaxKind.PublicKeyword) && m.Modifiers.Any(SyntaxKind.StaticKeyword) && m.ReturnType.ToString() == "float");

            var pubBaseRoot = ParseCursorWaveCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            var pubConfigurationRoot = ParseCursorWaveCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.Configuration.cs");
            var pubRateField = Assert.Single(pubBaseRoot.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_publishRateSource"));
            Assert.Equal("PublisherRateSource.UseManagerDefault", Assert.Single(pubRateField.Declaration.Variables).Initializer?.Value.ToString());
            var resetMethod = Assert.Single(pubBaseRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Reset");
            Assert.Contains(resetMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_publishRateSource" && a.Right.ToString() == "PublisherRateSource.UseManagerDefault");
            Assert.Contains(pubConfigurationRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "PublishRateSource" && p.Modifiers.Any(SyntaxKind.PublicKeyword) && p.ExpressionBody?.Expression.ToString() == "_publishRateSource");
            Assert.Contains(pubConfigurationRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "LocalPublishRateHz" && p.Modifiers.Any(SyntaxKind.PublicKeyword) && p.ExpressionBody?.Expression.ToString() == "_publishRateHz");
            Assert.Contains(pubConfigurationRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "EffectivePublishRateHz" && p.Modifiers.Any(SyntaxKind.PublicKeyword) && p.ExpressionBody?.Expression.ToString() == "ResolvePublishRateHz()");
            var resolveRate = Assert.Single(pubConfigurationRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ResolvePublishRateHz");
            Assert.Contains(resolveRate.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "PublisherRatePolicy.Resolve");
            Assert.Contains(resolveRate.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "FindAnyObjectByType<FoxgloveManager>");
            var shouldPublish = Assert.Single(pubBaseRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ShouldPublishNow");
            Assert.Contains(shouldPublish.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "ResolveCachedPublishRateHz");
            Assert.Contains(shouldPublish.DescendantNodes().OfType<ArgumentSyntax>(),
                a => a.NameColon?.Name.Identifier.ValueText == "nonPositivePublishesEveryFrame" && a.Expression.IsKind(SyntaxKind.TrueLiteralExpression));

            var pubEdRoot = ParseCursorWaveCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxglovePublisherBaseEditor.cs");
            var skipProp = Assert.Single(pubEdRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "ShouldSkipDefaultProperty");
            var skippedNames = skipProp.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression)).Select(l => l.Token.ValueText).ToArray();
            Assert.Contains("_publishRateSource", skippedNames);
            Assert.Contains("_publishRateHz", skippedNames);
            var edLabels = pubEdRoot.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression)).Select(l => l.Token.ValueText).ToArray();
            Assert.Contains("Publish Rate", edLabels);
            Assert.Contains("Publish Rate Source", edLabels);
            Assert.Contains("Publish Rate Hz", edLabels);
            Assert.Contains("Effective Publish Rate Hz", edLabels);

            var attrRoot = ParseCursorWaveCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Attributes/TerunAttribute.cs");
            var hzProp = Assert.Single(attrRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>(), p => p.Identifier.ValueText == "Hz");
            Assert.True(hzProp.Modifiers.Any(SyntaxKind.PublicKeyword));
            Assert.Equal("float", hzProp.Type.ToString());
            Assert.Equal("-1f", hzProp.Initializer?.Value.ToString());

            var hubPubRoot = ParseCursorWaveCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/Decomposed/FoxgloveLogHub/PublishingAndEncoding.cs");
            var tryScheduled = Assert.Single(hubPubRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryPublishScheduled");
            Assert.Contains(tryScheduled.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == "info.HasExplicitHz");
            Assert.Contains(tryScheduled.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == "info.Hz");
            Assert.Contains(tryScheduled.DescendantNodes().OfType<IdentifierNameSyntax>(), id => id.Identifier.ValueText == "ActiveTerunDefaultPublishRateHz");
            Assert.Contains(tryScheduled.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression is MemberAccessExpressionSyntax ma
                     && ma.Expression.ToString() == "FixedRatePublishScheduler"
                     && ma.Name.Identifier.ValueText == "ShouldPublish"
                     && i.ArgumentList.Arguments.Any(a => a.NameColon?.Name.Identifier.ValueText == "nonPositivePublishesEveryFrame" && a.Expression.IsKind(SyntaxKind.FalseLiteralExpression)));
            Assert.Contains(tryScheduled.DescendantNodes().OfType<ArgumentSyntax>(),
                a => a.NameColon?.Name.Identifier.ValueText == "explicitTrigger" && a.Expression.IsKind(SyntaxKind.FalseLiteralExpression));
        }

        private static CompilationUnitSyntax ParseCursorWaveCSharp(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected file: " + relativePath);
            var options = new CSharpParseOptions(preprocessorSymbols: new[]
            {
                "UNITY_5_3_OR_NEWER",
                "UNITY_EDITOR",
                "UNITY_EDITOR_WIN",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY"
            });
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static VariableDeclaratorSyntax AssertExactFieldModifiers(
            FieldDeclarationSyntax[] fields,
            string fieldName,
            string expectedType,
            bool isPrivate,
            bool isStatic,
            bool isReadOnly)
        {
            var field = Assert.Single(fields, f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == fieldName));
            Assert.Equal(isPrivate, field.Modifiers.Any(SyntaxKind.PrivateKeyword));
            Assert.Equal(isStatic, field.Modifiers.Any(SyntaxKind.StaticKeyword));
            Assert.Equal(isReadOnly, field.Modifiers.Any(SyntaxKind.ReadOnlyKeyword));
            Assert.Equal(expectedType, field.Declaration.Type.ToString());
            return Assert.Single(field.Declaration.Variables, v => v.Identifier.ValueText == fieldName);
        }

        private readonly struct TsToken
        {
            public TsToken(string value) => Value = value;
            public string Value { get; }
        }

        private static TsToken[] TokenizeTypeScriptFile(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected file: " + relativePath);
            var src = File.ReadAllText(fullPath);
            var tokens = new List<TsToken>();
            for (var i = 0; i < src.Length;)
            {
                var ch = src[i];
                if (char.IsWhiteSpace(ch)) { i++; continue; }
                if (ch == '/' && i + 1 < src.Length && src[i + 1] == '/') { while (i < src.Length && src[i] != '\n') i++; continue; }
                if (ch == '/' && i + 1 < src.Length && src[i + 1] == '*') { i += 2; while (i + 1 < src.Length && !(src[i] == '*' && src[i + 1] == '/')) i++; i += 2; continue; }
                if (ch == '/' && IsRegexStart(tokens))
                {
                    var start = i++;
                    var inClass = false;
                    while (i < src.Length)
                    {
                        var rc = src[i++];
                        if (rc == '\\' && i < src.Length) { i++; continue; }
                        if (rc == '[') inClass = true;
                        else if (rc == ']') inClass = false;
                        else if (rc == '/' && !inClass) break;
                    }
                    while (i < src.Length && char.IsLetter(src[i])) i++;
                    tokens.Add(new TsToken(src.Substring(start, i - start)));
                    continue;
                }
                if (ch == '"' || ch == '\'' || ch == '`')
                {
                    var quote = ch;
                    var start = i++;
                    while (i < src.Length)
                    {
                        if (src[i] == '\\') { i += 2; continue; }
                        if (src[i++] == quote) break;
                    }
                    tokens.Add(new TsToken(src.Substring(start, i - start)));
                    continue;
                }
                if (char.IsLetterOrDigit(ch) || ch == '_' || ch == '$')
                {
                    var start = i++;
                    while (i < src.Length && (char.IsLetterOrDigit(src[i]) || src[i] == '_' || src[i] == '$')) i++;
                    tokens.Add(new TsToken(src.Substring(start, i - start)));
                    continue;
                }
                if (src.AsSpan(i).StartsWith("...".AsSpan(), StringComparison.Ordinal))
                {
                    tokens.Add(new TsToken("..."));
                    i += 3;
                    continue;
                }
                tokens.Add(new TsToken(ch.ToString()));
                i++;
            }
            return tokens.ToArray();
        }

        private static bool IsRegexStart(List<TsToken> tokens)
        {
            if (tokens.Count == 0) return true;
            var prev = tokens[tokens.Count - 1].Value;
            return prev is "(" or "," or "=" or ":" or "[" or "{" or ";" or "!" or "&" or "|" or "?" or "return" or "case" or "throw";
        }

        private static TsToken[] ExtractTsFunctionTokens(TsToken[] tokens, string functionName)
        {
            var sigIdx = FindTokenSequence(tokens, "function", functionName, "(");
            Assert.True(sigIdx >= 0, "Missing TypeScript function: " + functionName);
            var parenIdx = sigIdx + 2;
            var parenDepth = 0;
            var afterParams = parenIdx;
            for (var i = parenIdx; i < tokens.Length; i++)
            {
                if (tokens[i].Value == "(") parenDepth++;
                else if (tokens[i].Value == ")" && --parenDepth == 0) { afterParams = i + 1; break; }
            }
            var braceIdx = -1;
            var typeBraceDepth = 0;
            for (var i = afterParams; i < tokens.Length; i++)
            {
                if (tokens[i].Value == "{")
                {
                    var prev = tokens[i - 1].Value;
                    if (typeBraceDepth == 0 && prev != ":" && prev != "&" && prev != "|" && prev != "<" && prev != "," && prev != "=")
                    {
                        braceIdx = i;
                        break;
                    }
                    typeBraceDepth++;
                }
                else if (tokens[i].Value == "}" && typeBraceDepth > 0)
                {
                    typeBraceDepth--;
                }
            }
            Assert.True(braceIdx >= 0, "Missing opening brace for TypeScript function: " + functionName);
            var depth = 0;
            for (var i = braceIdx; i < tokens.Length; i++)
            {
                if (tokens[i].Value == "{") depth++;
                else if (tokens[i].Value == "}" && --depth == 0)
                    return tokens.Skip(braceIdx).Take(i - braceIdx + 1).ToArray();
            }
            throw new InvalidOperationException("Unterminated TypeScript function: " + functionName);
        }

        private static TsToken[] ExtractTsListenerCallbackTokens(TsToken[] tokens, params string[] listenerPrefix)
        {
            var start = FindTokenSequence(tokens, listenerPrefix);
            Assert.True(start >= 0, "Missing TypeScript listener: " + string.Join("", listenerPrefix));
            var openParen = start + listenerPrefix.Length;
            Assert.True(openParen < tokens.Length && tokens[openParen].Value == "(", "Missing listener call parenthesis.");
            var parenDepth = 0;
            var closeParen = -1;
            for (var i = openParen; i < tokens.Length; i++)
            {
                if (tokens[i].Value == "(") parenDepth++;
                else if (tokens[i].Value == ")" && --parenDepth == 0) { closeParen = i; break; }
            }
            Assert.True(closeParen > openParen, "Unterminated TypeScript listener call.");
            var callTokens = tokens.Skip(openParen).Take(closeParen - openParen + 1).ToArray();
            var arrowIdx = FindTokenSequence(callTokens, "=", ">");
            Assert.True(arrowIdx >= 0 && arrowIdx + 2 < callTokens.Length && callTokens[arrowIdx + 2].Value == "{", "Missing TypeScript listener arrow callback body.");
            var braceIdx = arrowIdx + 2;
            var braceDepth = 0;
            for (var i = braceIdx; i < callTokens.Length; i++)
            {
                if (callTokens[i].Value == "{") braceDepth++;
                else if (callTokens[i].Value == "}" && --braceDepth == 0)
                    return callTokens.Skip(braceIdx).Take(i - braceIdx + 1).ToArray();
            }
            throw new InvalidOperationException("Unterminated TypeScript listener callback body.");
        }

        private static bool ContainsTokenSequence(TsToken[] tokens, params string[] pattern)
            => FindTokenSequence(tokens, pattern) >= 0;

        private static int FindTokenSequence(TsToken[] tokens, params string[] pattern)
        {
            for (var i = 0; i <= tokens.Length - pattern.Length; i++)
            {
                var matched = true;
                for (var j = 0; j < pattern.Length; j++)
                {
                    if (!string.Equals(tokens[i + j].Value, pattern[j], StringComparison.Ordinal))
                    {
                        matched = false;
                        break;
                    }
                }
                if (matched) return i;
            }
            return -1;
        }
    }
}
