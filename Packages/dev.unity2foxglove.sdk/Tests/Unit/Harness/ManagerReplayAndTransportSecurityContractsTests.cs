// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class ManagerReplayAndTransportSecurityContractsTests
    {
        private static readonly string P42MrRepoRoot = P42MrFindRepoRoot();

        [Fact]
        public void RecordingReplaySchemaAndManagerStartupContractsHold()
        {
            var recording = P42MrParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Recording/RecordingController.cs");
            Assert.Contains(
                recording.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "recorder.WriteMetadata"
                    && i.ArgumentList.Arguments.Count >= 1
                    && i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                    && lit.Token.ValueText == "foxglove.parameters.snapshot");
            Assert.Contains(
                recording.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TryWriteFoxRunSchemaMetadata"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "recorder");
            var writeSchema = P42MrSingleMethod(recording, "TryWriteFoxRunSchemaMetadata");
            Assert.Contains(
                writeSchema.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "recorder.WriteMetadata"
                    && i.ArgumentList.Arguments.Count >= 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "FoxRunSchemaMcapMetadata.MetadataName");

            var validator = P42MrParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/ReplayFileValidator.cs");
            var validateMethod = P42MrSingleMethod(validator, "ValidateReplayFileForLoad");
            Assert.True(P42MrHasExactMods(validateMethod, SyntaxKind.InternalKeyword, SyntaxKind.StaticKeyword));
            Assert.Equal("void", validateMethod.ReturnType.ToString());
            var readMagic = P42MrSingleMethod(validator, "ReadExactReplayMagic");
            Assert.True(P42MrHasExactMods(readMagic, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword));
            Assert.Equal("void", readMagic.ReturnType.ToString());
            Assert.DoesNotContain(
                validateMethod.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText.Contains("FoxRun", StringComparison.Ordinal));
            Assert.DoesNotContain(
                validateMethod.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                lit => lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && lit.Token.ValueText.Contains("FoxRun", StringComparison.OrdinalIgnoreCase));

            var replayEngine = P42MrParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/McapReplayEngine.cs");
            Assert.Contains(
                replayEngine.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_reader.ReadMetadataAt"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "index.Offset");

            var csproj = XDocument.Load(P42MrPath(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            Assert.Contains(
                csproj.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => string.Equals((string)e.Attribute("Include"), "Phase114Validation.cs", StringComparison.Ordinal));

            var managerServer = P42MrParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var startServer = P42MrSingleMethod(managerServer, "StartServer");
            var validateCfg = P42MrFirstCall(startServer, "ValidateTransportConfiguration");
            var ensureRt = P42MrFirstCall(startServer, "EnsureRuntimeCreated");
            var registerAssets = P42MrFirstCall(startServer, "RegisterAssetRoots");
            Assert.True(validateCfg.SpanStart < ensureRt.SpanStart);
            Assert.True(ensureRt.SpanStart < registerAssets.SpanStart);

            var setupReplayIf = startServer.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(ifStmt => ifStmt.Condition is PrefixUnaryExpressionSyntax prefix
                    && prefix.IsKind(SyntaxKind.LogicalNotExpression)
                    && prefix.Operand is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "SetupReplay");
            Assert.Contains(setupReplayIf.Statement.DescendantNodes().OfType<ReturnStatementSyntax>(), _ => true);

            var manager = P42MrParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs");
            var ensureRuntimeCreated = P42MrSingleMethod(manager, "EnsureRuntimeCreated");
            Assert.True(P42MrHasExactMods(ensureRuntimeCreated, SyntaxKind.PrivateKeyword));
            Assert.Equal("void", ensureRuntimeCreated.ReturnType.ToString());
            Assert.Contains(
                ensureRuntimeCreated.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "Core.FoxgloveRuntime"
                    && o.ArgumentList != null
                    && o.ArgumentList.Arguments.Count >= 1
                    && o.ArgumentList.Arguments[0].Expression.ToString() == "transport");

            var setup = P42MrParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Setup.cs");
            var setupReplay = P42MrSingleMethod(setup, "SetupReplay");
            Assert.True(P42MrHasExactMods(setupReplay, SyntaxKind.PrivateKeyword));
            Assert.Equal("bool", setupReplay.ReturnType.ToString());
            var mismatchIf = setupReplay.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(ifStmt => ifStmt.Condition.ToString() == "_runtime.ReplayStartBlockedBySchemaMismatch");
            Assert.DoesNotContain(
                mismatchIf.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "RestoreLivePublishers");
            Assert.Contains(
                mismatchIf.Statement.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression?.ToString() == "false");
            Assert.Contains(
                mismatchIf.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Debug.LogError"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                    && lit.Token.ValueText.StartsWith("[Foxglove] Replay startup aborted", StringComparison.Ordinal));
        }

        [Fact]
        public void ReplayPendingQueueCursorEndpointAndTransportSecurityContractsHold()
        {
            var engine = P42MrParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/McapReplayEngine.cs");
            var history = P42MrParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/Decomposed/McapReplayEngine/HistoryCandidate.cs");
            var sortFile = P42MrParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/Decomposed/McapReplayEngine/SortPending.cs");
            var pendingQueue = P42MrParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/McapReplayPendingQueue.cs");

            Assert.Contains(
                engine.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => P42MrHasExactMods(f, SyntaxKind.PrivateKeyword, SyntaxKind.ReadOnlyKeyword)
                    && f.Declaration.Type.ToString() == "McapReplayPendingQueue"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_pending"
                        && v.Initializer?.Value is ImplicitObjectCreationExpressionSyntax));
            var addPending = P42MrSingleMethod(history, "AddPending");
            Assert.Contains(
                addPending.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_pending.Add"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "message");
            var sortPending = P42MrSingleMethod(sortFile, "SortPending");
            Assert.Contains(
                sortPending.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_pending.Sort"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "CompareMessages");
            var seek = P42MrSingleMethod(history, "Seek");
            Assert.Contains(
                seek.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_pending.Clear");
            var isSortedTrueCount = pendingQueue.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Count(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_isSorted"
                    && a.Right.IsKind(SyntaxKind.TrueLiteralExpression));
            Assert.True(isSortedTrueCount >= 3);

            var cursor = P42MrParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            Assert.Contains(
                cursor.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => P42MrHasExactMods(f, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword, SyntaxKind.ReadOnlyKeyword)
                    && f.Declaration.Type.ToString() == "byte[]"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "AcceptedCursorResponseBytes"));
            var handle = P42MrSingleMethod(cursor, "Handle");
            Assert.Contains(
                handle.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TryWrite"
                    && i.ArgumentList.Arguments.Count == 4
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "context"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "202"
                    && i.ArgumentList.Arguments[2].Expression.ToString() == "AcceptedCursorResponseBytes"
                    && i.ArgumentList.Arguments[3].Expression.ToString() == "cors");

            var readBody = P42MrSingleMethod(cursor, "ReadBody");
            Assert.Contains(
                readBody.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "maxBodyBytes"
                    && v.Initializer?.Value.ToString() == "generation.Options.MaxBodyBytes");
            Assert.Contains(
                readBody.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ArrayPool<byte>.Shared.Rent"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "maxBodyBytes + 1");
            Assert.Contains(
                readBody.DescendantNodes().OfType<FinallyClauseSyntax>(),
                fin => fin.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(i => i.Expression.ToString() == "ArrayPool<byte>.Shared.Return"
                        && i.ArgumentList.Arguments.Count == 1
                        && i.ArgumentList.Arguments[0].Expression.ToString() == "buffer"));
            Assert.DoesNotContain(
                readBody.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(),
                a => a.Type.ElementType.ToString() == "char");

            var csproj = XDocument.Load(P42MrPath(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            Assert.Contains(
                csproj.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => string.Equals((string)e.Attribute("Include"), "Phase164_11Validation.cs", StringComparison.Ordinal));

            var cert = P42MrParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Transport/Security/FoxgloveCertificateDistributor.cs");
            Assert.Contains(
                cert.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TransportHostResolver.ResolveBindAddress"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "host");
            Assert.Contains(
                cert.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(m => m.IsKind(SyntaxKind.ConstKeyword))
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "MaxRequestHeaders"
                        && v.Initializer?.Value.ToString() == "100"));
            Assert.Contains(
                cert.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.GreaterThanExpression)
                    && b.Left.ToString() == "headerCount"
                    && b.Right.ToString() == "MaxRequestHeaders");
            Assert.Contains(
                cert.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_rootCaSha256Fingerprint"));
            Assert.Contains(
                cert.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Interlocked.CompareExchange"
                    && i.ArgumentList.Arguments.Count >= 1
                    && i.ArgumentList.Arguments[0].ToString() == "ref _rootCaSha256Fingerprint");

            var wss = P42MrParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/ManagedWssBackend.cs");
            Assert.Contains(
                wss.DescendantNodes().OfType<ArgumentSyntax>(),
                a => a.NameColon?.Name.Identifier.ValueText == "enabledSslProtocols"
                    && a.Expression.ToString() == "SslProtocols.None");

            var conn = P42MrParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/WsConnection.cs");
            Assert.Contains(
                conn.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.SubtractExpression)
                    && b.Left.ToString() == "nowMs"
                    && b.Right.ToString() == "_connectedAtMs");
            Assert.Contains(
                conn.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.DivideExpression)
                    && b.Left.ToString() == "Stopwatch.GetTimestamp()"
                    && b.Right.ToString() == "StopwatchTicksPerMillisecond");
            var sendTextEncoded = P42MrSingleMethod(conn, "SendTextEncoded");
            Assert.True(P42MrHasExactMods(sendTextEncoded, SyntaxKind.InternalKeyword));
            Assert.Equal("EnqueueResult", sendTextEncoded.ReturnType.ToString());
            Assert.Equal(2, sendTextEncoded.ParameterList.Parameters.Count);
            Assert.Equal("byte[]", sendTextEncoded.ParameterList.Parameters[0].Type?.ToString());
            Assert.Equal("FramePriority", sendTextEncoded.ParameterList.Parameters[1].Type?.ToString());
            Assert.DoesNotContain(
                conn.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "WriteFrame");

            var playback = P42MrParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Transport/Clock/PlaybackClock.cs");
            var playbackClass = playback.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "PlaybackClock");
            Assert.Contains(
                "not internally synchronized",
                playbackClass.GetLeadingTrivia().ToFullString(),
                StringComparison.Ordinal);

            var setup = P42MrParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Setup.cs");
            var fallbackWarning = P42MrSingleMethod(setup, "CreateReplayFallbackWarning");
            Assert.Contains(
                fallbackWarning.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>(),
                c => c.Expression.ToString() == "_runtime"
                    && c.WhenNotNull is MemberBindingExpressionSyntax mb
                    && mb.Name.Identifier.ValueText == "ReplayStartFailureMessage");
            Assert.Contains(
                fallbackWarning.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "StatusTextBuilder.CreateReplayFallbackWarning");
            var setupReplay = P42MrSingleMethod(setup, "SetupReplay");
            var replayDisabledIf = setupReplay.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(ifStmt => ifStmt.Condition.ToString() == "!_runtime.ReplayEnabled");
            var schemaMismatchIf = replayDisabledIf.Statement.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(ifStmt => ifStmt.Condition.ToString() == "_runtime.ReplayStartBlockedBySchemaMismatch");
            Assert.Contains(
                schemaMismatchIf.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Debug.LogError"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                    && lit.Token.ValueText.StartsWith("[Foxglove] Replay startup aborted", StringComparison.Ordinal));
            Assert.Contains(
                schemaMismatchIf.Statement.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression?.ToString() == "false");
            var warnFallbackCall = replayDisabledIf.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(i => i.Expression.ToString() == "Debug.LogWarning"
                    && i.ArgumentList.Arguments.ToString().Contains("CreateReplayFallbackWarning", StringComparison.Ordinal));
            var restoreInFallback = Assert.Single(
                replayDisabledIf.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Where(i => i.Expression.ToString() == "RestoreLivePublishers"));
            Assert.True(warnFallbackCall.SpanStart < restoreInFallback.SpanStart);

            var manager = P42MrParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs");
            Assert.Contains(
                manager.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Type.ToString() == "bool"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_replayCursorEndpointLoggedUnavailable"));
            var cursorServer = P42MrParse(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Server.ReplayCursor.cs");
            foreach (var name in new[] { "StartReplayCursorEndpointIfNeeded", "StopReplayCursorEndpoint" })
            {
                var method = P42MrSingleMethod(cursorServer, name);
                Assert.Contains(
                    method.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                        && a.Left.ToString() == "_replayCursorEndpointLoggedUnavailable"
                        && a.Right.IsKind(SyntaxKind.FalseLiteralExpression));
            }
        }

        private static bool P42MrHasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
        {
            var actual = member.Modifiers.Select(m => m.Kind()).OrderBy(k => k).ToArray();
            return actual.SequenceEqual(expected.OrderBy(k => k));
        }

        private static MethodDeclarationSyntax P42MrSingleMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static InvocationExpressionSyntax P42MrFirstCall(SyntaxNode root, string target)
            => root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(i => i.Expression.ToString() == target)
                .OrderBy(i => i.SpanStart)
                .First();

        private static string P42MrPath(string relativePath)
            => Path.Combine(P42MrRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static SyntaxNode P42MrParse(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(P42MrPath(relativePath))).GetRoot();

        private static string P42MrFindRepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }

            throw new DirectoryNotFoundException("Repository root not found.");
        }
    }
}
