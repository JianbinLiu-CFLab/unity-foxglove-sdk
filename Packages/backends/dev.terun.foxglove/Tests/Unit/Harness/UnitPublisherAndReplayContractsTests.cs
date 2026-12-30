// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class UnitPublisherAndReplayContractsTests
    {
        private static readonly string UprRepoRoot = UprFindRepoRoot();

        [Fact]
        public void PointCloudPublisherPartialsAndOutputModeContractsHold()
        {
            var coreRoot = UprParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            var coreCls = coreRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "FoxglovePointCloudPublisher");
            Assert.True(UprHasExactMods(coreCls, SyntaxKind.PublicKeyword, SyntaxKind.PartialKeyword));
            Assert.True(coreCls.DescendantNodes().OfType<PropertyDeclarationSyntax>().Any(p =>
                p.Identifier.ValueText == "SchemaNameOverride"
                && UprHasExactMods(p, SyntaxKind.ProtectedKeyword, SyntaxKind.VirtualKeyword)
                && p.Type.ToString() == "string"
                && p.ExpressionBody?.Expression.ToString() == "ActiveProfile.SchemaName"));
            Assert.True(coreCls.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f =>
                f.Declaration.Type.ToString() == "int"
                && f.Modifiers.Any(m => m.IsKind(SyntaxKind.ConstKeyword))
                && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "MaxCompletedDracoEncodeResults"
                    && v.Initializer?.Value.ToString() == "1")));
            Assert.Contains("latest completed Draco frame only", UprGatherComments(coreRoot), StringComparison.Ordinal);

            var expectedPartialMethods = new[]
            {
                ("FoxglovePointCloudPublisher.Draco.cs", "TryQueueVirtualLidarDracoFrame"),
                ("FoxglovePointCloudPublisher.PackedPointCloud.cs", "TryQueueVirtualLidarPackedPointCloudFrame"),
                ("FoxglovePointCloudPublisher.MotionCompensation.cs", "ResolveMotionCompensationSettings"),
                ("FoxglovePointCloudPublisher.Raw.cs", "PublishRawFrame"),
                ("FoxglovePointCloudPublisher.Diagnostics.cs", "LogPointCloudDiagnosticMessage")
            };
            foreach (var (file, methodName) in expectedPartialMethods)
            {
                var pRoot = UprParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/" + file);
                Assert.True(pRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Any(m => m.Identifier.ValueText == methodName), file + ":" + methodName);
            }

            var modeRoot = UprParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/PointCloudOutputMode.cs");
            Assert.True(modeRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>().Any(p =>
                p.Identifier.ValueText == "SchemaName"
                && UprHasExactMods(p, SyntaxKind.PublicKeyword)
                && p.Type.ToString() == "string"
                && p.AccessorList != null
                && p.AccessorList.Accessors.Count == 1
                && p.AccessorList.Accessors[0].IsKind(SyntaxKind.GetAccessorDeclaration)));
            var modeMemberRefs = modeRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Select(ma => ma.ToString()).ToArray();
            Assert.Contains("PointCloudOutputModeDefaults.DracoSchema", modeMemberRefs);
            Assert.Contains("PointCloudOutputModeDefaults.PackedPointCloudSchema", modeMemberRefs);
            Assert.Contains("PointCloudOutputModeDefaults.RawSchema", modeMemberRefs);
        }

        [Fact]
        public void PublisherBaseManagerResolutionAndSuppressionContractsHold()
        {
            var baseRoot = UprParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            var logTimeProp = baseRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Single(p => p.Identifier.ValueText == "CurrentLogTimeNs");
            Assert.True(logTimeProp.DescendantNodes().OfType<IfStatementSyntax>()
                .Any(ifs => ifs.Condition.ToString() == "_manager == null"));

            var ensureManager = UprSingleMethod(baseRoot, "EnsureManagerAvailable");
            var ensureIds = ensureManager.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Select(id => id.Identifier.ValueText).ToArray();
            Assert.Contains("_managerWasResolved", ensureIds);
            Assert.Contains("_nextManagerResolveTime", ensureIds);
            Assert.True(ensureManager.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "ResolveManager" && inv.ArgumentList.Arguments.Count == 0));

            foreach (var shouldName in new[] { "ShouldPublishNow", "ShouldPublishNowFixed" })
            {
                var method = UprSingleMethod(baseRoot, shouldName);
                Assert.True(method.DescendantNodes().OfType<IfStatementSyntax>()
                    .Any(ifs => ifs.Condition.ToString() == "!_publishOnEnable || IsReplaySuppressed"), shouldName);
            }

            var summaryProp = baseRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Single(p => p.Identifier.ValueText == "SupportedEncodingSummary");
            Assert.True(summaryProp.DescendantNodes().OfType<ReturnStatementSyntax>().Any(r =>
                r.Expression?.ToString() == "_supportedEncodingSummaryCache ??= BuildSupportedEncodingSummary()"));
            Assert.True(baseRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "InvalidateSupportedEncodingSummaryCache"
                && inv.ArgumentList.Arguments.Count == 0));
            Assert.Contains("cache the value locally before", UprGatherComments(baseRoot), StringComparison.Ordinal);

            foreach (var (guardedName, paramCount) in new[]
            {
                ("ShouldPreparePublishPayload", 2),
                ("ShouldPrepareOrdinaryTransportPayload", 0),
                ("Publish", 3),
                ("PublishProto", 3),
                ("PublishMsgPack", 3),
                ("PublishOrdinaryTransport", 3)
            })
            {
                var method = baseRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Single(m => m.Identifier.ValueText == guardedName && m.ParameterList.Parameters.Count == paramCount);
                Assert.True(method.DescendantNodes().OfType<IdentifierNameSyntax>()
                    .Any(id => id.Identifier.ValueText == "IsReplaySuppressed"), guardedName);
            }

            foreach (var pubRel in new[]
            {
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxglovePublisher.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/ProtobufPublisher.cs",
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveSceneCubePublisher.cs"
            })
            {
                var pubRoot = UprParse(pubRel);
                var update = UprSingleMethod(pubRoot, "Update");
                Assert.True(update.DescendantNodes().OfType<IfStatementSyntax>().Any(ifs =>
                    ifs.Condition.ToString() == "!EnsureManagerAvailable()"
                    && ifs.Statement is ReturnStatementSyntax r && r.Expression == null), pubRel);
            }
        }

        [Fact]
        public void ReplayEndpointAdapterRedactTestsAndEditorSafetyContractsHold()
        {
            var endpointRoot = UprParse("Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            var genCls = endpointRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "WorkerGeneration");
            Assert.True(UprHasExactMods(genCls, SyntaxKind.PrivateKeyword, SyntaxKind.SealedKeyword));
            var listenLoop = UprSingleMethod(endpointRoot, "ListenLoop");
            Assert.True(listenLoop.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "generation.Listener.GetContext"
                && inv.ArgumentList.Arguments.Count == 0));
            var handle = UprSingleMethod(endpointRoot, "Handle");
            var handleMembers = handle.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Select(ma => ma.ToString()).ToArray();
            Assert.Contains("generation.Options", handleMembers);
            Assert.Contains("generation.Queue", handleMembers);
            Assert.Contains("generation.StateProvider", handleMembers);
            Assert.True(endpointRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "ManagedWebSocketOptions.FixedTimeEqualsUtf8"));

            var adapterRoot = UprParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Replay/FoxgloveReplayObjectAdapter.cs");
            var parseProto = UprSingleMethod(adapterRoot, "ParseProtobuf");
            Assert.Equal("ReplayProtobufParser.Parse(typeName, payload)", parseProto.ExpressionBody?.Expression.ToString());

            var parserRoot = UprParse("Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/ReplayProtobufParser.cs");
            Assert.True(parserRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.Left.ToString() == "ParseFromArguments" && a.Right.ToString() == "new object[1]"));
            Assert.True(parserRoot.DescendantNodes().OfType<ReturnStatementSyntax>().Any(r =>
                r.Expression?.ToString() == "binding.Parse(payload)"));

            var wsOptsRoot = UprParse("Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/ManagedWebSocketOptions.cs");
            var regexField = wsOptsRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "TokenRedactRegex"));
            Assert.True(UprHasExactMods(regexField, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword, SyntaxKind.ReadOnlyKeyword));
            Assert.Equal("Regex", regexField.Declaration.Type.ToString());
            var redact = UprSingleMethod(wsOptsRoot, "RedactUrl");
            Assert.True(redact.DescendantNodes().OfType<ReturnStatementSyntax>().Any(r =>
                r.Expression?.ToString() == "TokenRedactRegex.Replace(url, \"$1REDACTED\")"));

            var queueRoot = UprParse("Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Replay/McapReplayPendingQueue.cs");
            Assert.True(queueRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>().Any(p =>
                p.Identifier.ValueText == "DebugHeadIndex"
                && UprHasExactMods(p, SyntaxKind.InternalKeyword)
                && p.Type.ToString() == "int"
                && p.ExpressionBody?.Expression.ToString() == "_headIndex"));

            var replayHelperTestRoot = UprParse("Packages/backends/dev.terun.foxglove/Tests/Unit/Replay/McapReplayHelperExtractionTests.cs");
            Assert.True(replayHelperTestRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Any(ma => ma.ToString() == "queue.DebugHeadIndex"));

            var directMsgTestRoot = UprParse("Packages/backends/dev.terun.foxglove/Tests/Unit/Mcap/McapDirectMessageRecordsTests.cs");
            Assert.True(directMsgTestRoot.DescendantNodes().OfType<LocalDeclarationStatementSyntax>().Any(ld =>
                ld.UsingKeyword.IsKind(SyntaxKind.UsingKeyword)
                && ld.Declaration.Variables.Any(v => v.Identifier.ValueText == "reader"
                    && v.Initializer?.Value.ToString() == "new McapReader(ms)")));
            Assert.True(directMsgTestRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "Assert.Equal"
                && inv.ArgumentList.Arguments.Count == 2
                && inv.ArgumentList.Arguments[0].ToString() == "20UL"
                && inv.ArgumentList.Arguments[1].ToString() == "summary.Statistics.MessageCount"));

            var defineInstallerRoot = UprParse(
                "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeDefineInstaller.cs",
                "UNITY_EDITOR");
            var reconcile = UprSingleMethod(defineInstallerRoot, "ReconcileCompileSymbolForEditor");
            Assert.True(reconcile.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "ReconcileCompileSymbolSafely"
                && inv.ArgumentList.Arguments.Count == 0));

            var helperRoot = UprParse(
                "Packages/backends/dev.terun.foxglove/Editor/Publishers/Decomposed/OpenH264OfficialBinaryInstaller/Helper.cs");
            var quoteBatch = UprSingleMethod(helperRoot, "QuoteBatchPath");
            Assert.True(quoteBatch.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression is MemberAccessExpressionSyntax ma
                && ma.Name.Identifier.ValueText == "Replace"
                && inv.ArgumentList.Arguments.Count == 2
                && inv.ArgumentList.Arguments[0].ToString() == "\"%\""
                && inv.ArgumentList.Arguments[1].ToString() == "\"%%\""));

            var pathsRoot = UprParse("Packages/backends/dev.terun.foxglove/Editor/SchemaEvidence/Unity2FoxgloveSchemaEvidencePaths.cs");
            foreach (var pathMethodName in new[] { "IsSameOrChildPath", "PathsEqual" })
            {
                var pathMethod = UprSingleMethod(pathsRoot, pathMethodName);
                Assert.True(pathMethod.DescendantNodes().OfType<IdentifierNameSyntax>()
                    .Any(id => id.Identifier.ValueText == "PathComparison"), pathMethodName);
            }
        }

        private static MethodDeclarationSyntax UprSingleMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static bool UprHasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
        {
            var actual = member.Modifiers.Select(m => m.Kind()).OrderBy(k => k).ToArray();
            var wanted = expected.OrderBy(k => k).ToArray();
            return actual.SequenceEqual(wanted);
        }

        private static string UprGatherComments(SyntaxNode node)
            => string.Join("\n", node.DescendantTrivia(descendIntoTrivia: true)
                .Where(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineCommentTrivia))
                .Select(t => t.ToString()));

        private static SyntaxNode UprParse(string relativePath, params string[] symbols)
        {
            var full = Path.Combine(UprRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            var options = symbols.Length > 0
                ? CSharpParseOptions.Default.WithPreprocessorSymbols(symbols)
                : CSharpParseOptions.Default;
            return CSharpSyntaxTree.ParseText(File.ReadAllText(full), options).GetRoot();
        }

        private static string UprFindRepoRoot()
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
    }
}
