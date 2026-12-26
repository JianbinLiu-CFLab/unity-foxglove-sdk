// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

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
    [Trait("Domain", "Harness")]
    public sealed class McapReplayRemoteAndDecodeRegistryContractsTests
    {
        private static readonly string P44MrRepoRoot = P44MrFindRepoRoot();

        [Fact]
        public void McapWriterReaderDataLoaderAndAmendmentContractsHold()
        {
            var httpServer = P44MrParse("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Remote/RemoteMcapHttpServer.cs");
            Assert.Contains(
                httpServer.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && m.ReturnType.ToString() == "void"
                    && m.Identifier.ValueText == "DisposeStopSource"
                    && m.ParameterList.Parameters.Count == 0);
            Assert.Contains(
                httpServer.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith(".ContinueWith", StringComparison.Ordinal)
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "_ => DisposeStopSource()"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "TaskScheduler.Default");

            var decodeReg = P44MrParse("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/DataLoader/McapDecodeRegistry.cs");
            Assert.Contains(
                decodeReg.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Type.ToString() == "Lazy<List<IMcapMessageDecoderFactory>>"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "BuiltInFactories"
                        && v.Initializer?.Value.ToString() == "CreateBuiltInFactoriesLazy()"));
            Assert.Contains(
                decodeReg.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "GetBuiltInFactories" && m.ParameterList.Parameters.Count == 0);
            Assert.Contains(
                decodeReg.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith(".AddRange", StringComparison.Ordinal)
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "GetBuiltInFactories()");

            var replayEngine = P44MrParse("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/McapReplayEngine.cs");
            var replayTrivia = string.Concat(replayEngine.DescendantTrivia().Select(t => t.ToFullString()));
            Assert.Contains("Instances are not thread-safe", replayTrivia, StringComparison.Ordinal);
            Assert.Contains("pathological files with very large same-timestamp groups", replayTrivia, StringComparison.Ordinal);

            var writerTrees = P44MrParseWithPartials("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Writer/McapWriter.cs");
            var writerMethods = writerTrees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => m.Modifiers.Any(SyntaxKind.PublicKeyword))
                .Select(m => m.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var required in new[]
            {
                "WriteHeader", "WriteSchema", "WriteChannel", "WriteMessage", "WriteChunk",
                "WriteMessageIndex", "WriteChunkIndex", "WriteAttachment", "WriteMetadata",
                "WriteStatistics", "WriteSummaryOffset", "WriteDataEnd", "WriteFooter"
            })
            {
                Assert.Contains(required, writerMethods);
            }

            var readerTrees = P44MrParseWithPartials("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Reader/McapReader.cs");
            Assert.Contains(
                readerTrees.SelectMany(t => t.DescendantNodes().OfType<FieldDeclarationSyntax>()),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "DefaultRecordSizeLimit"));
            Assert.Contains(
                readerTrees.SelectMany(t => t.DescendantNodes().OfType<LiteralExpressionSyntax>()),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                    && l.Token.ValueText.Contains("MCAP opcode 0x00 is invalid", StringComparison.Ordinal));

            var dataLoader = P44MrParse("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs");
            var dlMethods = dataLoader.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Select(m => m.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("CreateDecodedIterator", dlMethods);
            Assert.Contains("TryDecodeMessage", dlMethods);

            var amend = P44MrParse("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Recording/McapAmendmentWriter.cs");
            Assert.Contains(
                amend.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "DataEndOffset");
            Assert.Contains(
                amend.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "File.Replace");
            Assert.Contains(
                amend.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith(".Flush", StringComparison.Ordinal)
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.TrueLiteralExpression));
            Assert.Contains(
                amend.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith(".WriteDataEnd", StringComparison.Ordinal));

            var phase50 = P44MrParse("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase50Validation.cs");
            Assert.Contains(
                phase50.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "BuildChunkRecordHeader"
                    && i.ArgumentList.Arguments.Count >= 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "McapWriter.OpcodeSchema");

            var phase55 = P44MrParse("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase55Validation.cs");
            var p55Strings = string.Concat(
                phase55.DescendantNodes().OfType<LiteralExpressionSyntax>()
                    .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression)).Select(l => l.Token.ValueText))
                + string.Concat(phase55.DescendantNodes().OfType<InterpolatedStringTextSyntax>().Select(t => t.TextToken.ValueText));
            Assert.Contains("latest 100-message window", p55Strings, StringComparison.Ordinal);
            Assert.Contains(
                phase55.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "ReplayController"
                    && o.ArgumentList != null
                    && o.ArgumentList.Arguments.Count >= 1
                    && o.ArgumentList.Arguments[0].Expression.ToString() == "new NoopLogger()");
            Assert.Contains(
                phase55.DescendantNodes().OfType<CatchClauseSyntax>(),
                c => c.Declaration != null
                    && c.Declaration.Type.ToString() == "Exception"
                    && c.Declaration.Identifier.ValueText == "cleanupException");
            Assert.Contains("cleanup failed", p55Strings, StringComparison.Ordinal);

            var csproj = XDocument.Load(P44MrPath("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            var compiled = csproj.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .ToHashSet(StringComparer.Ordinal);
            foreach (var expected in new[]
            {
                "Phase163_11Validation.cs",
                "Phase117Validation.cs",
                "Phase120Validation.cs",
                "Phase163_47Validation.cs"
            })
            {
                Assert.Contains(expected, compiled);
            }

            var registryTree = P44MrParse("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Assert.Contains(
                registryTree.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Ci"
                    && i.ArgumentList.Arguments.Any(a => a.Expression is LiteralExpressionSyntax l
                        && l.IsKind(SyntaxKind.StringLiteralExpression)
                        && l.Token.ValueText == "--phase163-47")
                    && i.ArgumentList.Arguments.Any(a => a.Expression.ToString() == "Phase163_47Validation.Validate"));
        }

        [Fact]
        public void ReplayCursorAdapterSessionAndSchemaRegistryContractsHold()
        {
            var cursor = P44MrParse("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            var handle = cursor.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "Handle" && m.ParameterList.Parameters.Count == 2);
            var optionsCall = handle.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.ArgumentList.Arguments.Any(a => a.ToString().Contains("HttpMethod", StringComparison.Ordinal))
                    && i.ArgumentList.Arguments.Any(a => a.Expression is LiteralExpressionSyntax l
                        && l.IsKind(SyntaxKind.StringLiteralExpression)
                        && l.Token.ValueText == "OPTIONS"));
            var authCall = handle.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "IsAuthorized"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "context.Request"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "options");
            Assert.True(optionsCall.SpanStart < authCall.SpanStart);

            var replayCtrl = P44MrParse("Packages/dev.unity2foxglove.sdk/Runtime/Core/Replay/ReplayController.cs");
            var fireForTests = replayCtrl.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "FireForTests" && m.ParameterList.Parameters.Count == 3);
            Assert.True(fireForTests.Modifiers.Any(SyntaxKind.InternalKeyword));
            Assert.Equal("void", fireForTests.ReturnType.ToString());
            Assert.Equal("ulong", fireForTests.ParameterList.Parameters[2].Type?.ToString());
            Assert.Contains(
                replayCtrl.DescendantNodes().OfType<ArgumentSyntax>(),
                a => a.NameColon?.Name.Identifier.ValueText == "replaySessionId"
                    && a.Expression.ToString() == "replaySessionId");

            var replayEngine = P44MrParse("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/McapReplayEngine.cs");
            Assert.Contains(
                replayEngine.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Modifiers.Any(SyntaxKind.ReadOnlyKeyword)
                    && f.Declaration.Type.ToString() == "Dictionary<ushort, SnapshotCandidate>"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_snapshotLatestByChannel"
                        && v.Initializer?.Value is ImplicitObjectCreationExpressionSyntax));
            var replayTrees = P44MrParseWithPartials("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/McapReplayEngine.cs");
            var snapMethod = replayTrees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Single(m => m.Identifier.ValueText == "Snapshot" && m.ParameterList.Parameters.Count == 2);
            Assert.Contains(
                snapMethod.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "latestByChannel" && v.Initializer?.Value.ToString() == "_snapshotLatestByChannel");
            Assert.Contains(
                snapMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "latestByChannel.Clear");

            var adapterTrees = P44MrParseWithPartials(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs");
            var adapterMethods = adapterTrees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>()).ToList();
            Assert.Contains(adapterMethods, m => m.Identifier.ValueText == "OnEnable" && m.Modifiers.Any(SyntaxKind.PrivateKeyword) && m.ParameterList.Parameters.Count == 0);
            var onDisable = adapterMethods.Single(m => m.Identifier.ValueText == "OnDisable" && m.Modifiers.Any(SyntaxKind.PrivateKeyword) && m.ParameterList.Parameters.Count == 0);
            Assert.Contains(
                onDisable.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "UnsubscribeReplay");
            var unsub = adapterMethods.Single(m => m.Identifier.ValueText == "UnsubscribeReplay");
            Assert.Contains(
                unsub.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                    && a.Left.ToString().EndsWith("OnReplayMessageContext", StringComparison.Ordinal));
            var resolveBehavior = adapterMethods.Single(m => m.Identifier.ValueText == "ResolveBehavior");
            var nonPoseCheck = resolveBehavior.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .First(b => b.ToString() == "behavior == ReplayChannelBehavior.NonPose");
            var returnBehavior = resolveBehavior.DescendantNodes().OfType<ReturnStatementSyntax>()
                .First(r => r.SpanStart > nonPoseCheck.SpanStart && r.Expression?.ToString() == "behavior");
            var classifyCall = resolveBehavior.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "ReplayChannelBehaviorClassifier.ClassifyJsonObject");
            Assert.True(nonPoseCheck.SpanStart < returnBehavior.SpanStart && returnBehavior.SpanStart < classifyCall.SpanStart);

            var schemaReg = P44MrParse("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Registry/ISchemaRegistry.cs");
            Assert.Contains(
                schemaReg.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Modifiers.Any(SyntaxKind.ReadOnlyKeyword)
                    && f.Declaration.Type.ToString() == "object"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_gate"));
            Assert.Contains(
                schemaReg.DescendantNodes().OfType<LockStatementSyntax>(),
                l => l.Expression.ToString() == "_gate");

            var schemaDefs = P44MrParse("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Registry/FoxgloveSchemaDefinitions.cs");
            var defsTrivia = string.Concat(schemaDefs.DescendantTrivia().Select(t => t.ToFullString()));
            Assert.Contains("RawImage is intentionally omitted", defsTrivia, StringComparison.Ordinal);
            Assert.Contains("protobuf-only", defsTrivia, StringComparison.Ordinal);

            var rawImg = P44MrParse("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Camera/SensorRawImageFrame.cs");
            Assert.Contains(
                rawImg.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "string.Equals"
                    && i.ArgumentList.Arguments.Count == 3
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "encoding"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "\"rgb8\""
                    && i.ArgumentList.Arguments[2].Expression.ToString() == "StringComparison.Ordinal");

            var subReg = P44MrParse("Packages/dev.unity2foxglove.sdk/Runtime/Core/Registries/SubscriptionRegistry.cs");
            Assert.Contains(
                subReg.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryAddSubscriptionLocked");

            var clientPub = P44MrParse("Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/SessionClientPublishHandler.cs");
            var removeClient = clientPub.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "RemoveClient");
            Assert.Contains(
                removeClient.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "_clientChannelRemovalScratch");

            var graphHandler = P44MrParse("Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/SessionGraphHandler.cs");
            var broadcastUpdate = graphHandler.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "BroadcastUpdate");
            Assert.Contains(
                broadcastUpdate.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_graph.CopySubscribersTo"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "_subscriberScratch");

            var sessionTrees = P44MrParseWithPartials("Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/FoxgloveSession.cs");
            var publishJson = sessionTrees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Single(m => m.Identifier.ValueText == "PublishJson" && m.ParameterList.Parameters.Count == 3);
            Assert.Contains(
                publishJson.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "JsonSerializerCache.Value.Serialize"
                    && i.ArgumentList.Arguments.Count == 2
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "jsonWriter"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "message");

            var csproj = XDocument.Load(P44MrPath("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            var compiled = csproj.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("Phase140_12Validation.cs", compiled);
            Assert.Contains("Phase164_46Validation.cs", compiled);
        }

        private static string P44MrPath(string relativePath)
            => Path.Combine(P44MrRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static CompilationUnitSyntax P44MrParse(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(P44MrPath(relativePath))).GetCompilationUnitRoot();

        private static List<CompilationUnitSyntax> P44MrParseWithPartials(string relativePath)
        {
            var full = P44MrPath(relativePath);
            var list = new List<CompilationUnitSyntax>
            {
                CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetCompilationUnitRoot()
            };
            var dir = Path.GetDirectoryName(full);
            var stem = Path.GetFileNameWithoutExtension(full);
            var decomposed = dir == null ? null : Path.Combine(dir, "Decomposed", stem);
            if (decomposed != null && Directory.Exists(decomposed))
            {
                foreach (var part in Directory.GetFiles(decomposed, "*.cs", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
                {
                    list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(part)).GetCompilationUnitRoot());
                }
            }
            return list;
        }

        private static string P44MrFindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }
}
